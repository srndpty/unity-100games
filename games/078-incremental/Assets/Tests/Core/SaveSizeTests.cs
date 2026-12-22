using System;
using System.IO;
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
            var config = IncrementalConfig.CreateDefault();
            config.MaxOwned = 10_000;
            var rules = IncrementalRules.From(config);
            var amount = DecimalMath.FormatExact(rules.MaxAmount);
            var time = SaveLines.Num(long.MaxValue);
            var longest = SaveLines.Sign(
                SaveLines.Header(IncrementalSaveCodec.Kind, IncrementalSaveCodec.Version, rules.Fingerprint)
                + SaveLines.Line("balance", amount)
                + SaveLines.Line("total_produced", amount)
                + SaveLines.Line("prod_rem", "59")
                + SaveLines.Line("online_ticks", time)
                + SaveLines.Line("offline_seconds", time)
                + SaveLines.Line("clicks", time)
                + SaveLines.Line("last_saved_utc", time)
                + SaveLines.Line("goal_reached", "1")
                + SaveLines.Line("owned", "10000,10000,10000,10000,10000")
                + SaveLines.Line("upgrades", "1111111111"));
            Assert.That(IncrementalSaveCodec.TryDecode(rules, longest, out var game, out var error), Is.True, error?.Message);
            Assert.That(IncrementalSaveCodec.Encode(game!), Is.EqualTo(longest));

            // 読める中で最も大きい書き方（CRLF・UTF-32・BOM）でも収まる
            var widest = longest.Replace("\n", "\r\n", StringComparison.Ordinal);
            Assert.That(IncrementalSaveCodec.TryDecode(rules, widest, out _, out _), Is.True);
            Assert.That((widest.Length * 4) + 4, Is.LessThanOrEqualTo(IncrementalSaveCodec.MaxFileBytes));

            var folder = Path.Combine(Path.GetTempPath(), "game078-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "incremental.sav");
                var store = new FileSaveStore(path, IncrementalSaveCodec.MaxFileBytes);
                Assert.That(store.TryWrite(longest, out var failure), Is.True, failure);
                Assert.That(store.TryRead(out var read, out _), Is.EqualTo(SaveReadStatus.Loaded));
                Assert.That(read, Is.EqualTo(longest));
                File.WriteAllText(path, widest, Encoding.UTF32);
                Assert.That(store.TryRead(out read, out _), Is.EqualTo(SaveReadStatus.Loaded));
                Assert.That(read, Is.EqualTo(widest));
                File.WriteAllBytes(path, new byte[IncrementalSaveCodec.MaxFileBytes + 1]);
                Assert.That(store.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Failed));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
