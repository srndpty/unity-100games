using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// チェックサムも世界のハッシュも正しいが、中身が規則に合わないセーブを拒否する。
    /// 壊れたデータではなく、意味の検査で拒否されるかを見るため、書き換えた後に署名し直す。
    /// </summary>
    public sealed class SaveValidationTests
    {
        private static readonly SandConfig _config = new();

        [Test]
        public void ResignedUnchangedTextStillLoads()
        {
            var (run, text) = BurningRun();
            Assert.That(Resigned(text), Is.EqualTo(text), "書き換えの補助は元の文を変えない");
            Assert.That(SaveCodec.TryDecode(Resigned(text), _config, out var loaded, out var reason), Is.True, reason);
            Assert.That(loaded!.Hash(), Is.EqualTo(run.Hash()));
        }

        [Test]
        public void RunLengthThatOverflowsIsRejectedWithoutException()
        {
            var (_, text) = BurningRun();
            var bad = Resigned(text, ("cells", "0:1;1:2147483647"));
            var ok = true;
            var reason = string.Empty;
            Assert.DoesNotThrow(() => ok = SaveCodec.TryDecode(bad, _config, out _, out reason));
            Assert.That(ok, Is.False);
            Assert.That(reason, Does.StartWith("セルの記録"));
        }

        [Test]
        public void FireWithoutLifeIsRejected()
        {
            var (run, text) = BurningRun();
            var life = run.World.CopyLife();
            Array.Clear(life, 0, life.Length);
            var bad = Resigned(text, ("lives", string.Empty), ("worldHash", WorldHash(run, life)));
            AssertRejected(bad, "火の寿命");
        }

        [Test]
        public void FireLifeAboveTheConfigIsRejected()
        {
            var (run, text) = BurningRun();
            var cells = run.World.CopyCells();
            var life = run.World.CopyLife();
            var index = Array.IndexOf(cells, (byte)Material.Fire);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            life[index] = (short)(_config.MaxFireLife + 1);
            var bad = Resigned(
                text, ("lives", Lives(cells, life)), ("worldHash", WorldHash(run, life)));
            AssertRejected(bad, "火の寿命");

            life[index] = (short)_config.MaxFireLife;
            var edge = Resigned(
                text, ("lives", Lives(cells, life)), ("worldHash", WorldHash(run, life)));
            Assert.That(SaveCodec.TryDecode(edge, _config, out _, out var reason), Is.True, "上限ちょうどは受ける：" + reason);
        }

        [Test]
        public void InitialWoodThatDoesNotMatchTheTerrainIsRejected()
        {
            var (run, text) = BurningRun();
            var bad = Resigned(text, ("initialWood", SaveLines.Num(run.InitialWood + 1)));
            AssertRejected(bad, "初めの木");
        }

        [Test]
        public void WoodGoalThatDoesNotMatchTheBurnedCountIsRejected()
        {
            var (_, text) = BurningRun();
            var bad = Resigned(text, ("goal", "010"));
            AssertRejected(bad, "木の目標");
        }

        private static (SandRun Run, string Text) BurningRun()
        {
            var run = new SandRun(_config, 2026);
            run.Paint(128, 100, 5, Material.Fire);
            run.Step();
            Assert.That(run.World.CountOf(Material.Fire), Is.GreaterThan(0));
            Assert.That(run.Goal.WoodBurned, Is.False);
            return (run, SaveCodec.Encode(run, _config));
        }

        private static void AssertRejected(string text, string reasonStart)
        {
            Assert.That(SaveCodec.TryDecode(text, _config, out var run, out var reason), Is.False);
            Assert.That(run, Is.Null);
            Assert.That(reason, Does.StartWith(reasonStart));
        }

        private static string WorldHash(SandRun run, short[] life)
        {
            var world = run.World;
            var restored = SandWorld.Restore(
                _config, world.Seed, world.Tick, world.CopyCells(), life, world.EditedCells, world.BurnedWood);
            return SaveLines.Hex(restored.Hash());
        }

        private static string Lives(byte[] cells, short[] life)
        {
            var parts = new List<string>();
            for (var i = 0; i < cells.Length; i++)
            {
                if (cells[i] == (byte)Material.Fire)
                {
                    parts.Add($"{i}:{life[i]}");
                }
            }

            return string.Join(";", parts);
        }

        /// <summary>保存の文の行を書き換え、チェックサムを付け直す。</summary>
        private static string Resigned(string text, params (string Key, string Value)[] changes)
        {
            var lines = new List<string>(text.Split('\n'));
            lines.RemoveAll(line => line.Length == 0 || line.StartsWith("checksum=", StringComparison.Ordinal));
            foreach (var (key, value) in changes)
            {
                var index = lines.FindIndex(line => line.StartsWith(key + "=", StringComparison.Ordinal));
                Assert.That(index, Is.GreaterThanOrEqualTo(0), key);
                lines[index] = key + "=" + value;
            }

            return SaveLines.Sign(string.Join("\n", lines) + "\n");
        }
    }
}
