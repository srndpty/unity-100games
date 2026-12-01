using System;
using System.Linq;
using NUnit.Framework;
using SaveText;

namespace Game.Core.Tests
{
    /// <summary>セーブ：朝の始めに書き、台帳の再生で照合して読む。切り位置・1 文字の改変・指紋違い・改ざんを拒否する。</summary>
    public sealed class SaveTests
    {
        /// <summary>乱択で <paramref name="day"/> 日目の朝まで進めた店（前の日までの売り買いがある）。</summary>
        private static ShopRun MorningOfDay(int day, int seed = 3)
        {
            if (day == 1) { return new ShopRun(ShopRules.Default, seed); }
            ShopRun? found = null;
            Lab.RandomRun(ShopRules.Default, seed, seed * 7, s =>
            {
                if (found == null && s.Day == day && s.Phase == Phase.Morning && s.Ledger.Entries.All(e => e.Day < day)) { found = s.Clone(); }
            });
            Assert.That(found, Is.Not.Null);
            return found!;
        }

        [Test]
        public void RoundTripRestoresTheSameState([Values(1, 2, 4, 7)] int day)
        {
            var s = MorningOfDay(day);
            s.SetTag(4, 135);
            var text = ShopSaveCodec.Encode(s);
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, text, out var back, out var error), Is.True, error?.Message);
            Assert.That(back!.StateHash(), Is.EqualTo(s.StateHash()));
            Assert.That(back.Tags[4], Is.EqualTo(135));
            Assert.That(ShopSaveCodec.Encode(back), Is.EqualTo(text));
            Lab.AssertLedgerMatches(back);
        }

        [Test]
        public void EncodeRefusesAfterTodaysTrade()
        {
            var s = new ShopRun(ShopRules.Default, 1);
            Assert.That(() => ShopSaveCodec.Encode(s), Throws.Nothing);
            s.Buy(0, 1);
            Assert.That(() => ShopSaveCodec.Encode(s), Throws.InvalidOperationException);
            s.Open();
            Assert.That(() => ShopSaveCodec.Encode(s), Throws.InvalidOperationException);
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var text = ShopSaveCodec.Encode(MorningOfDay(3));
            for (int cut = 0; cut < text.Length; cut++)
            {
                Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, text.Substring(0, cut), out _, out var error), Is.False, $"{cut} 文字で切ったデータを読んだ");
                Assert.That(error, Is.Not.Null);
            }
        }

        [Test]
        public void EverySingleCharacterChangeIsRejected()
        {
            var text = ShopSaveCodec.Encode(MorningOfDay(3));
            for (int i = 0; i < text.Length; i++)
            {
                var c = text[i] == '1' ? '2' : '1';
                var bad = text.Substring(0, i) + c + text.Substring(i + 1);
                Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, bad, out _, out _), Is.False, $"{i} 文字目を変えたデータを読んだ");
            }
        }

        [Test]
        public void DifferentRulesAreRejectedByFingerprint()
        {
            var text = ShopSaveCodec.Encode(MorningOfDay(2));
            var other = ShopRules.Create(new ShopConfig { BrowseWeight = 301 });
            Assert.That(ShopSaveCodec.TryDecode(other, text, out _, out var error), Is.False);
            Assert.That(error!.Kind, Is.EqualTo(SaveErrorKind.Fingerprint));
        }

        [TestCase("funds", "+1", TestName = "TamperedFunds")]
        [TestCase("e0", "price", TestName = "TamperedWholesale")]
        [TestCase("warehouse", "first", TestName = "TamperedWarehouse")]
        [TestCase("s1", "browsed", TestName = "TamperedVisitorStats")]
        public void ResignedTamperingIsCaughtByReplay(string key, string how)
        {
            var s = MorningOfDay(3);
            var text = ShopSaveCodec.Encode(s);
            var lines = text.Split('\n').Where(l => l.Length > 0 && !l.StartsWith("checksum=", StringComparison.Ordinal)).ToList();
            var i = lines.FindIndex(l => l.StartsWith(key + "=", StringComparison.Ordinal));
            Assert.That(i, Is.GreaterThanOrEqualTo(0), key);
            var value = lines[i].Substring(key.Length + 1);
            var parts = value.Split(',');
            switch (how)
            {
                case "+1": parts[0] = (long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                case "price": parts[4] = (int.Parse(parts[4], System.Globalization.CultureInfo.InvariantCulture) - 1).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                case "first": parts[0] = (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                default: parts[0] = (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
            }

            lines[i] = key + "=" + string.Join(",", parts);
            var forged = SaveLines.Sign(string.Join("\n", lines) + "\n");
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, forged, out _, out var error), Is.False, "チェックサムを付け直した改ざんを読んだ");
            TestContext.WriteLine(error!.Message);
            Assert.That(error.Kind, Is.EqualTo(SaveErrorKind.Invalid));
        }

        /// <summary>1 日目に薬草を並べて 1 個売り、2 日目の朝へ進めた店。</summary>
        private static ShopRun AfterOneSale()
        {
            var s = Lab.OpenWithHerbs(ShopRules.Default, count: 3);
            var d = Lab.NextDeal(s);
            Assert.That(s.Offer(d.Expect).Accepted, Is.True);
            while (s.Phase == Phase.Business)
            {
                s.NextCustomer();
                if (s.Deal != null) { s.Decline(); }
            }

            Assert.That(s.NextDay().Accepted, Is.True);
            return s;
        }

        [Test]
        public void RoundTripAfterASaleKeepsVisitorStats()
        {
            var s = AfterOneSale();
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, ShopSaveCodec.Encode(s), out var back, out var error), Is.True, error?.Message);
            Assert.That(back!.StateHash(), Is.EqualTo(s.StateHash()));
            Assert.That(back.Stats[0].Sold, Is.EqualTo(1));
            Assert.That(back.Stats[0].Visitors, Is.EqualTo(s.Stats[0].Visitors));
            Assert.That(back.Stats[0].Cogs, Is.EqualTo(s.Stats[0].Cogs));
        }

        [Test]
        public void SaleOfAnItemNotOnShelfIsRejectedByReplay()
        {
            var s = AfterOneSale();
            var sale = s.Ledger.Entries.First(e => e.Kind == EntryKind.Sale);
            var text = ShopSaveCodec.Encode(s);
            var key = "e" + sale.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture) + "=";
            var lines = text.Split('\n').Where(l => l.Length > 0 && !l.StartsWith("checksum=", StringComparison.Ordinal)).ToList();
            var i = lines.FindIndex(l => l.StartsWith(key, StringComparison.Ordinal));
            var f = lines[i].Substring(key.Length).Split(',');
            f[2] = ((int.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture) + 1) % ShopConfig.ItemCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
            lines[i] = key + string.Join(",", f);
            var forged = SaveLines.Sign(string.Join("\n", lines) + "\n");
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, forged, out _, out _), Is.False);
        }

        [Test]
        public void EmptyAndForeignDataAreRejected()
        {
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, null, out _, out var e1), Is.False);
            Assert.That(e1!.Kind, Is.EqualTo(SaveErrorKind.Empty));
            var foreign = SaveLines.Sign(SaveLines.Header("farm-061", 2, ShopRules.Default.Fingerprint));
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, foreign, out _, out var e2), Is.False);
            Assert.That(e2!.Kind, Is.EqualTo(SaveErrorKind.Invalid));
        }
    }
}
