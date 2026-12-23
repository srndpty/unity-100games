using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using SaveText;

namespace Game.Core.Tests
{
    /// <summary>セーブの大きさの上限：検証を通る最大の設定で台帳を埋めたセーブが往復し、上限の式が台帳の行の最長と行数から成り立つ。</summary>
    public sealed class SaveSizeTests
    {
        /// <summary>移行前のコードが書いたセーブ（3 日目の朝）。</summary>
        private const string Golden =
            "kind=shop-064\nversion=1\nfingerprint=D393D8F4\nseed=11\nday=3\nfunds=1454\ntags=100,100,100,100,100,100,100,100,100,100\n"
            + "warehouse=0,0,0,0,0,0,0,0,0,0\nshelf=2,0,0,0,0,0,0,0,0,0\nentries=4\ne0=0,1,0,1,22,-1\ne1=1,1,0,1,0,-1\ne2=0,2,0,1,24,-1\ne3=1,2,0,1,0,-1\n"
            + "s1=1,7\ns2=2,9\nchecksum=7EDB19EF\n";

        /// <summary>日数・客・値段・在庫を最大にした設定。</summary>
        private static ShopConfig Largest()
        {
            var c = new ShopConfig
            {
                Days = ShopConfig.MaxDays,
                StartFunds = 9_999_999,
                CustomersMin = ShopConfig.MaxCustomers,
                CustomersMax = ShopConfig.MaxCustomers,
                WarehouseCapacity = 999,
                ShelfPerItem = 99,
                BrowseWeight = 0,
            };
            foreach (var item in c.Items) { (item.BasePrice, item.Supply) = (ShopConfig.MaxPrice / 3, 99); }
            foreach (var type in c.Types) { type.Budget = ShopConfig.MaxPrice; }
            return c;
        }

        /// <summary>毎朝の取引を上限まで行い、30 人のほぼ全員に売って、最後の日の朝まで進めた店。</summary>
        private static ShopRun Fullest()
        {
            var config = Largest();
            Assert.That(config.Validate(), Is.Empty);
            var s = new ShopRun(ShopRules.Create(config), int.MinValue);
            while (s.Day < ShopConfig.MaxDays)
            {
                const int item = ShopConfig.ItemCount - 1;
                if (s.Shelf[item] < 40) { Assert.That(s.Buy(item, 99 - s.Shelf[item]).Accepted, Is.True); }
                if (s.Warehouse[item] > 0) { Assert.That(s.Shelve(item, s.Warehouse[item]).Accepted, Is.True); }
                while (s.MorningEntries < ShopConfig.MaxMorningEntries)
                {
                    var o = s.Shelf[item] > 0 ? s.Unshelve(item, s.Shelf[item]) : s.Shelve(item, s.Warehouse[item]);
                    Assert.That(o.Accepted, Is.True, o.ToString());
                }

                Assert.That(s.Shelf[item], Is.GreaterThan(0), "棚に品を出して開店する");
                Assert.That(s.Open().Accepted, Is.True);
                while (s.Phase == Phase.Business)
                {
                    Assert.That(s.NextCustomer().Accepted, Is.True);
                    if (s.Deal != null) { Assert.That(s.Offer(s.Deal.Expect).Accepted, Is.True); }
                }

                Assert.That(s.NextDay().Accepted, Is.True);
            }

            return s;
        }

        [Test]
        public void FullestSaveRoundTripsWithinTheLimit()
        {
            var s = Fullest();
            var text = ShopSaveCodec.Encode(s);
            var lines = text.Split('\n').Select(l => l + "\n").ToList();
            var entries = lines.Where(l => l[0] == 'e' && char.IsDigit(l[1])).ToList();
            Assert.That(entries.Count, Is.GreaterThan((ShopConfig.MaxDays - 1) * (ShopConfig.MaxMorningEntries + ShopConfig.MaxCustomers - 5)), "毎日、朝は上限まで、客もほぼ全員に売る");
            Assert.That(entries.Max(l => l.Length), Is.LessThanOrEqualTo(ShopSaveCodec.LongestEntryChars));
            Assert.That(entries.Sum(l => l.Length), Is.LessThanOrEqualTo(ShopSaveCodec.LongestEntryChars * ShopSaveCodec.MaxEntries));

            // 読める中で最も大きい書き方（CRLF・UTF-32・BOM）でも収まる
            var widest = text.Replace("\n", "\r\n", StringComparison.Ordinal);
            Assert.That(ShopSaveCodec.TryDecode(s.Rules, widest, out var back, out var error), Is.True, error?.ToString());
            Assert.That(ShopSaveCodec.Encode(back!), Is.EqualTo(text));
            Assert.That(back!.StateHash(), Is.EqualTo(s.StateHash()));
            TestContext.WriteLine($"最長 {text.Length} 文字、最大の書き方 {(widest.Length * 4) + 4} バイト、上限 {ShopSaveCodec.MaxFileBytes} バイト");
            Assert.That((widest.Length * 4) + 4, Is.LessThanOrEqualTo(ShopSaveCodec.MaxFileBytes));
            InFolder(path =>
            {
                var store = new FileSaveStore(path, ShopSaveCodec.MaxFileBytes);
                Assert.That(store.TryWrite(text, out var failure), Is.True, failure);
                Assert.That((store.TryRead(out var read, out _), read == text), Is.EqualTo((SaveReadStatus.Loaded, true)));
                File.WriteAllText(path, widest, Encoding.UTF32);
                Assert.That((store.TryRead(out read, out _), read == widest), Is.EqualTo((SaveReadStatus.Loaded, true)));
            });
        }

        /// <summary>式の部品：最も桁の多い台帳の行と、台帳の外の行の合計。</summary>
        [Test]
        public void LimitCoversTheWidestLines()
        {
            var entry = SaveLines.Line("e" + SaveLines.Num(ShopSaveCodec.MaxEntries - 1), $"3,{ShopConfig.MaxDays - 1},{ShopConfig.ItemCount - 1},99,{ShopConfig.MaxPrice},{ShopConfig.MaxCustomers - 1}");
            Assert.That(entry.Length, Is.EqualTo(ShopSaveCodec.LongestEntryChars));
            var other = SaveLines.Header(ShopSaveCodec.Kind, ShopSaveCodec.Version, uint.MaxValue)
                + SaveLines.Line("seed", SaveLines.Num(int.MinValue))
                + SaveLines.Line("day", SaveLines.Num(ShopConfig.MaxDays))
                + SaveLines.Line("funds", SaveLines.Num(ShopConfig.MaxMoney))
                + SaveLines.Line("tags", string.Join(",", Enumerable.Repeat("200", ShopConfig.ItemCount)))
                + SaveLines.Line("warehouse", string.Join(",", Enumerable.Repeat("999", ShopConfig.ItemCount)))
                + SaveLines.Line("shelf", string.Join(",", Enumerable.Repeat("99", ShopConfig.ItemCount)))
                + SaveLines.Line("entries", SaveLines.Num(ShopSaveCodec.MaxEntries));
            for (var d = 1; d < ShopConfig.MaxDays; d++) { other += SaveLines.Line("s" + SaveLines.Num(d), $"{ShopConfig.MaxCustomers},{ShopConfig.MaxCustomers}"); }
            other = SaveLines.Sign(other);
            var chars = other.Length + other.Count(c => c == '\n');
            TestContext.WriteLine($"台帳の外 {chars} 文字（CR を含む）");
            Assert.That(chars, Is.LessThanOrEqualTo(ShopSaveCodec.OtherChars));
        }

        [Test]
        public void FileAtTheLimitIsRead_OneByteMoreIsRefused()
        {
            InFolder(path =>
            {
                var store = new FileSaveStore(path, ShopSaveCodec.MaxFileBytes);
                File.WriteAllBytes(path, Enumerable.Repeat((byte)'a', ShopSaveCodec.MaxFileBytes).ToArray());
                Assert.That(store.TryRead(out var read, out _), Is.EqualTo(SaveReadStatus.Loaded));
                Assert.That(read.Length, Is.EqualTo(ShopSaveCodec.MaxFileBytes));
                File.WriteAllBytes(path, new byte[ShopSaveCodec.MaxFileBytes + 1]);
                Assert.That(store.TryRead(out _, out var failure), Is.EqualTo(SaveReadStatus.Failed));
                Assert.That(failure, Is.Not.Empty);
                Assert.That(store.TryWrite(new string('a', ShopSaveCodec.MaxFileBytes + 1), out _), Is.False);
            });
        }

        /// <summary>移行前のコードが書いたセーブを、移行前に読めた書き方（改行・BOM・文字コード）の全てで読み、同じ文字列に書き戻す。</summary>
        [Test]
        public void SavesOfTheOldCodeStillLoad([Values(false, true)] bool crlf)
        {
            var text = crlf ? Golden.Replace("\n", "\r\n", StringComparison.Ordinal) : Golden;
            InFolder(path =>
            {
                foreach (var encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32 })
                {
                    File.WriteAllText(path, text, encoding);
                    foreach (var store in new[] { new FileSaveStore(path), new FileSaveStore(path, ShopSaveCodec.MaxFileBytes) })
                    {
                        Assert.That(store.TryRead(out var read, out var failure), Is.EqualTo(SaveReadStatus.Loaded), failure);
                        Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, read, out var s, out var error), Is.True, $"{encoding.WebName}：{error}");
                        Assert.That((s!.Seed, s.Day, s.Funds), Is.EqualTo((11, 3, 1454L)));
                        Assert.That(ShopSaveCodec.Encode(s), Is.EqualTo(Golden));
                    }
                }
            });
        }

        private static void InFolder(Action<string> body)
        {
            var folder = Path.Combine(Path.GetTempPath(), "game064-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try { body(Path.Combine(folder, "save.txt")); }
            finally { Directory.Delete(folder, recursive: true); }
        }
    }
}
