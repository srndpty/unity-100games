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
