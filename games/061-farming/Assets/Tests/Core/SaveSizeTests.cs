using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using SaveText;

namespace Game.Core.Tests
{
    public sealed class SaveSizeTests
    {
        /// <summary>検証を通る設定で最も長いセーブ（全ての数が最大の桁）が、上限付きの保存領域で往復する。</summary>
        [Test]
        public void LongestValidSaveFitsTheFileLimit()
        {
            var config = new FarmConfig
            {
                Days = FarmConfig.MaxDays,
                StartMoney = (int)FarmConfig.MaxMoney - 1,
                GoalMoney = (int)FarmConfig.MaxMoney,
                MaxEnergy = 9999,
                StepTicks = 120,
                TurnTicks = 120,
            };
            foreach (var crop in config.Crops)
            {
                crop.GrowDays = FarmConfig.MaxDays - 1;
                crop.RegrowDays = FarmConfig.MaxDays - 1;
            }

            Assert.That(config.Validate(), Is.Empty);
            var rules = FarmRules.Create(config);
            var full = SaveLines.Num(FarmConfig.MaxMoney);
            var stacks = string.Join(",", Enumerable.Repeat(SaveLines.Num(FarmConfig.MaxStack), FarmConfig.CropCount));
            var past = FarmConfig.MaxDays - 1;

            // 毎日の売上は上限まで。種代は毎日 1 桁も減らさず、最後の日は所持金にも 9 桁を残す
            var text = SaveLines.Header(FarmSaveCodec.Kind, FarmSaveCodec.Version, rules.Fingerprint)
                + SaveLines.Line("seed", SaveLines.Num(int.MinValue))
                + SaveLines.Line("day", SaveLines.Num(FarmConfig.MaxDays))
                + SaveLines.Line("money", SaveLines.Num(FarmConfig.MaxMoney - 100_000_000))
                + SaveLines.Line("energy", "9999")
                + SaveLines.Line("tick", SaveLines.Num(FarmSaveCodec.MaxTick))
                + SaveLines.Line("tool", "2")
                + SaveLines.Line("seedChoice", SaveLines.Num(FarmConfig.CropCount - 1))
                + SaveLines.Line("farmer", LongestFarmer())
                + SaveLines.Line("seeds", stacks)
                + SaveLines.Line("produce", stacks)
                + SaveLines.Line("bin", stacks)
                + SaveLines.Line("sales", string.Join(",", Enumerable.Repeat(full, past)) + ",0")
                + SaveLines.Line("seedCost", string.Join(",", Enumerable.Repeat("100000000", past + 1)));
            for (int y = 0; y < FarmMap.Height; y++)
            {
                for (int x = 0; x < FarmMap.Width; x++)
                {
                    if (FarmMap.At(x, y) == Ground.Field) { text += SaveLines.Line($"plot.{x}.{y}", $"1,1,{FarmConfig.CropCount - 1},{past},{past},{past}"); }
                }
            }

            var longest = SaveLines.Sign(text);
            Assert.That(FarmSaveCodec.TryDecode(rules, longest, out var state, out var error), Is.True, error?.ToString());
            Assert.That(FarmSaveCodec.Encode(state!), Is.EqualTo(longest));

            // 読める中で最も大きい書き方（CRLF・UTF-32・BOM）でも収まる
            var widest = longest.Replace("\n", "\r\n", StringComparison.Ordinal);
            Assert.That(FarmSaveCodec.TryDecode(rules, widest, out _, out _), Is.True);
            TestContext.WriteLine($"最長 {longest.Length} 文字、最大 {(widest.Length * 4) + 4} バイト");
            Assert.That((widest.Length * 4) + 4, Is.LessThanOrEqualTo(FarmSaveCodec.MaxFileBytes));

            var folder = Path.Combine(Path.GetTempPath(), "game061-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                var store = new FileSaveStore(path, FarmSaveCodec.MaxFileBytes);
                Assert.That(store.TryWrite(longest, out var failure), Is.True, failure);
                Assert.That(store.TryRead(out var read, out _), Is.EqualTo(SaveReadStatus.Loaded));
                Assert.That(read, Is.EqualTo(longest));
                File.WriteAllText(path, widest, Encoding.UTF32);
                Assert.That(store.TryRead(out read, out _), Is.EqualTo(SaveReadStatus.Loaded));
                Assert.That(read, Is.EqualTo(widest));
                File.WriteAllBytes(path, new byte[FarmSaveCodec.MaxFileBytes + 1]);
                Assert.That(store.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Failed));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>座標の桁が最も多い、隣り合う 2 つの歩けるマスの間を歩いている途中。</summary>
        private static string LongestFarmer()
        {
            var best = "";
            for (int y = 0; y < FarmMap.Height; y++)
            {
                for (int x = 1; x < FarmMap.Width; x++)
                {
                    if (!FarmMap.Walkable(x, y) || !FarmMap.Walkable(x - 1, y)) { continue; }
                    var line = $"{x},{y},{x - 1},{y},3,120,-1,1000,1,1";
                    if (line.Length > best.Length) { best = line; }
                }
            }

            return best;
        }
    }
}
