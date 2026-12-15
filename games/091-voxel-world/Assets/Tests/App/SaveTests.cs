using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>保存：往復で同世界（題材固有）、破損・版違い・指紋違いの拒否。</summary>
    public sealed class SaveTests
    {
        private static VoxelRun EditedRun()
        {
            var run = new VoxelRun(new VoxelConfig(), 2026);
            for (var i = 0; i < 180 && !run.PlayerGrounded; i++)
            {
                run.Step(VoxelInput.None);
            }

            // 真下を掘って、別のブロックを置き、向きと選択も変える。
            run.Step(new VoxelInput(0, 0, false, false, false, false, false, false, 0, 0, -(65536 / 4), false));
            run.Step(new VoxelInput(0, 0, false, false, false, true, false, false, 0, 0, 0, false));
            run.Step(new VoxelInput(0, 0, false, false, false, false, false, false, (int)BlockKind.Stone, 1234, 0, false));
            for (var i = 0; i < 60; i++)
            {
                run.Step(new VoxelInput(0, 1, false, false, false, false, false, false, 0, 0, 0, false));
            }

            return run;
        }

        [Test]
        public void RoundTripReproducesSameWorld()
        {
            var config = new VoxelConfig();
            var run = EditedRun();
            var text = SaveCodec.Encode(run, config);
            Assert.That(SaveCodec.TryDecode(text, config, out var restored, out var error), Is.True, error);
            Assert.That(restored!.WorldHash(), Is.EqualTo(run.WorldHash()));
            Assert.That(restored.Seed, Is.EqualTo(run.Seed));
            Assert.That(restored.Tick, Is.EqualTo(run.Tick));
            Assert.That(restored.MinedCount, Is.EqualTo(run.MinedCount));
            Assert.That(restored.Selected, Is.EqualTo(run.Selected));
            Assert.That(restored.Yaw, Is.EqualTo(run.Yaw));
            Assert.That(restored.Pitch, Is.EqualTo(run.Pitch));
            run.PlayerPosition(out var x, out var y, out var z);
            restored.PlayerPosition(out var rx, out var ry, out var rz);
            Assert.That((rx, ry, rz), Is.EqualTo((x, y, z)));
            Assert.That(restored.Edits.Count, Is.EqualTo(run.Edits.Count));
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new VoxelConfig();
            var text = SaveCodec.Encode(EditedRun(), config);
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(text.Substring(0, length), config, out _, out _),
                    Is.False,
                    $"length={length}");
            }
        }

        [Test]
        public void SingleCharacterChangeIsRejected()
        {
            var config = new VoxelConfig();
            var text = SaveCodec.Encode(EditedRun(), config);
            for (var i = 0; i < text.Length; i += 7)
            {
                var chars = text.ToCharArray();
                chars[i] = chars[i] == '0' ? '1' : '0';
                Assert.That(
                    SaveCodec.TryDecode(new string(chars), config, out _, out _),
                    Is.False,
                    $"index={i}");
            }
        }

        [Test]
        public void DifferentConfigIsRejected()
        {
            var run = EditedRun();
            var text = SaveCodec.Encode(run, new VoxelConfig());
            var other = new VoxelConfig { WalkSpeed = 300 };
            Assert.That(SaveCodec.TryDecode(text, other, out _, out var error), Is.False);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void EmptyAndNullAreRejected()
        {
            var config = new VoxelConfig();
            Assert.That(SaveCodec.TryDecode(null, config, out _, out _), Is.False);
            Assert.That(SaveCodec.TryDecode(string.Empty, config, out _, out _), Is.False);
            Assert.That(SaveCodec.TryDecode("hello\n", config, out _, out _), Is.False);
        }

        /// <summary>保存の文の 1 行を書き換え、チェックサムを付け直す（壊れたデータではなく、意味の検査で拒否されるかを見るため）。</summary>
        private static string Resigned(string text, params (string Key, string Value)[] changes)
        {
            var lines = new List<string>(text.Split('\n'));
            lines.RemoveAll(line => line.Length == 0 || line.StartsWith("checksum=", System.StringComparison.Ordinal));
            foreach (var (key, value) in changes)
            {
                var index = lines.FindIndex(line => line.StartsWith(key + "=", System.StringComparison.Ordinal));
                Assert.That(index, Is.GreaterThanOrEqualTo(0), key);
                lines[index] = key + "=" + value;
            }

            return SaveText.SaveLines.Sign(string.Join("\n", lines) + "\n");
        }

        [Test]
        public void ResignedUnchangedTextStillLoads()
        {
            var config = new VoxelConfig();
            var text = SaveCodec.Encode(EditedRun(), config);
            Assert.That(Resigned(text), Is.EqualTo(text), "書き換えの補助は元の文を変えない");
            Assert.That(SaveCodec.TryDecode(Resigned(text), config, out _, out var error), Is.True, error);
        }

        /// <summary>チェックサムが正しくても、体が世界の外・ブロックの中にある自機の位置は拒否する。</summary>
        [TestCase("playerX", 0)]
        [TestCase("playerZ", 0)]
        [TestCase("playerX", 64 * 4096)]
        [TestCase("playerY", 0)]
        [TestCase("playerY", 32 * 4096)]
        [TestCase("playerY", (32 * 4096) - 7372)]
        public void ResignedPlayerOutsideWorldIsRejected(string key, int value)
        {
            var config = new VoxelConfig();
            var text = Resigned(SaveCodec.Encode(EditedRun(), config), (key, value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(SaveCodec.TryDecode(text, config, out var run, out var error), Is.False);
            Assert.That(run, Is.Null);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void ResignedPlayerInsideBlockIsRejected()
        {
            var config = new VoxelConfig();
            var source = EditedRun();
            source.PlayerPosition(out _, out var y, out _);
            // 地面の中（3 ブロック下）に埋める。世界は変えないので世界ハッシュは一致する。
            var text = Resigned(SaveCodec.Encode(source, config), ("playerY", (y - (3 * VoxelConfig.UnitsPerBlock)).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(SaveCodec.TryDecode(text, config, out _, out var error), Is.False);
            Assert.That(error, Does.Contain("重な"));
        }

        /// <summary>目標の記録が互いに矛盾する保存は、チェックサムが正しくても拒否する。</summary>
        [TestCase("mined", "0", "minedKinds", "100000")]
        [TestCase("placed", "0", "across", "1")]
        [TestCase("goalTick", "5", "goalTick", "5")]
        public void ResignedInconsistentGoalsAreRejected(string key1, string value1, string key2, string value2)
        {
            var config = new VoxelConfig();
            var text = Resigned(SaveCodec.Encode(EditedRun(), config), (key1, value1), (key2, value2));
            Assert.That(SaveCodec.TryDecode(text, config, out _, out var error), Is.False, $"{key1}={value1} {key2}={value2}");
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void ResignedAchievedGoalWithoutGoalTickIsRejected()
        {
            var config = new VoxelConfig();
            var text = Resigned(
                SaveCodec.Encode(EditedRun(), config),
                ("mined", "6"), ("minedKinds", "111111"), ("placed", "20"), ("across", "1"));
            Assert.That(SaveCodec.TryDecode(text, config, out _, out var error), Is.False);
            Assert.That(error, Does.Contain("達成"));
            var fixedText = Resigned(text, ("goalTick", "3"));
            Assert.That(SaveCodec.TryDecode(fixedText, config, out _, out error), Is.True, "達成 Tick もそろえれば読める：" + error);
        }

        [Test]
        public void FreshWorldRoundTripsWithNoEdits()
        {
            var config = new VoxelConfig();
            var run = new VoxelRun(config, 5);
            var text = SaveCodec.Encode(run, config);
            Assert.That(text, Does.Contain("edits=\n"));
            Assert.That(SaveCodec.TryDecode(text, config, out var restored, out var error), Is.True, error);
            Assert.That(restored!.WorldHash(), Is.EqualTo(run.WorldHash()));
        }
    }
}
