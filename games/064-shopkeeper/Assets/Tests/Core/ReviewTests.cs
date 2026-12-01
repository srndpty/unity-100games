using System;
using System.Linq;
using NUnit.Framework;
using SaveText;

namespace Game.Core.Tests
{
    /// <summary>レビュー対応：予算での上限（P2-1）・上限を超える提示への言い返し（P2-2）・台帳の行数の上限（P2-3）・再生の売値（P2-4）。</summary>
    public sealed class ReviewTests
    {
        /// <summary>子どもだけが来て、ナイフ（基準 150）が流行の日の店。子どもの予算は 150、道具の好みは 800。</summary>
        private static ShopRun ChildAndKnife(int tagPercent, out int seed)
        {
            var rules = Lab.Eager(c =>
            {
                for (int t = 0; t < c.Types.Length; t++) { c.Types[t].Weight = t == 0 ? 1 : 0; }
                c.Types[0].ExpectMin = 85;
                c.Types[0].ExpectMax = 85;
                c.Types[0].ToleranceMin = 115;
                c.Types[0].ToleranceMax = 115;
            });
            for (seed = 1; seed < 500; seed++)
            {
                if (DayPlan.Create(rules, seed, 1).HotItem == 5) { break; }
            }

            var s = new ShopRun(rules, seed);
            Assert.That(s.Plan.HotItem, Is.EqualTo(5));
            Assert.That(s.SetTag(5, tagPercent).Accepted, Is.True);
            Assert.That(s.Buy(5, 3).Accepted, Is.True);
            Assert.That(s.Shelve(5, 3).Accepted, Is.True);
            Assert.That(s.Open().Accepted, Is.True);
            return s;
        }

        [Test]
        public void TagExactlyAtBudgetIsPickedButPriceStaysWithinBudget()
        {
            var s = ChildAndKnife(100, out _);
            var d = Lab.NextDeal(s);
            Assert.That(d.TagPrice, Is.EqualTo(150), "値札が予算ちょうどの品を手に取れる");
            Assert.That(d.Value, Is.EqualTo(180), "評価額は予算を超える（150 × 1.5 × 0.8）");
            Assert.That(d.Expect, Is.EqualTo(150), "期待は予算で切り詰める（153 → 150）");
            Assert.That(d.Limit, Is.EqualTo(150), "上限も予算で切り詰める（207 → 150）");

            // 予算を 1 超える提示は売れず、言い返しも予算を超えない
            Assert.That(s.Offer(151).Accepted, Is.True);
            Assert.That(d.State, Is.EqualTo(DealState.Countered));
            Assert.That(d.Counter, Is.LessThanOrEqualTo(150));
            Assert.That(s.Accept().Accepted, Is.True);
            Assert.That(d.Price, Is.LessThanOrEqualTo(150));
        }

        [Test]
        public void TagOverBudgetIsNotPicked()
        {
            var s = ChildAndKnife(105, out _);
            while (s.Phase == Phase.Business)
            {
                s.NextCustomer();
                Assert.That(s.Deal, Is.Null);
            }
        }

        [Test]
        public void EverySaleIsWithinTheBuyersBudget([Values(1, 2, 3, 4, 5, 6)] int seed)
        {
            var s = Lab.RandomRun(ShopRules.Default, seed, seed * 13);
            foreach (var e in s.Ledger.Entries.Where(x => x.Kind == EntryKind.Sale))
            {
                var v = DayPlan.Create(s.Rules, s.Seed, e.Day).Visitors[e.Visitor];
                Assert.That(e.UnitPrice, Is.LessThanOrEqualTo(s.Rules.Type(v.Type).Budget), e.ToString());
            }
        }

        [Test]
        public void OfferOverTheLimitOnlyGetsTheExpectBack()
        {
            var s = Lab.OpenWithHerbs(Lab.Eager(c => { foreach (var t in c.Types) { t.Patience = 5; } }));
            var d = Lab.NextDeal(s);
            while (d.Limit <= d.Expect + 1)
            {
                s.Decline();
                d = Lab.NextDeal(s);
            }

            Assert.That(s.Offer(s.Rules.Item(d.Item).MaxOffer).Accepted, Is.True);
            Assert.That(d.Counter, Is.EqualTo(d.Expect), "上限を超える値段には期待の額しか言わない");
            Assert.That(d.Mood, Is.EqualTo(d.MaxMood - 1));

            // 上限ちょうどなら、言い返しは期待より高い
            Assert.That(s.Offer(d.Limit).Accepted, Is.True);
            Assert.That(d.Counter, Is.EqualTo(s.CounterFor(d, d.Limit)));
            Assert.That(d.Counter, Is.GreaterThan(d.Expect).Or.EqualTo(d.Expect).And.LessThanOrEqualTo(d.Limit));
        }

        [Test]
        public void MorningEntriesAreCappedAndSaveStaysReadable()
        {
            var s = new ShopRun(ShopRules.Default, 3);
            Assert.That(s.Buy(0, 1).Accepted, Is.True);
            for (int i = 1; i < ShopConfig.MaxMorningEntries; i++)
            {
                var o = i % 2 == 1 ? s.Shelve(0, 1) : s.Unshelve(0, 1);
                Assert.That(o.Accepted, Is.True, $"{i} 件目");
            }

            Assert.That(s.MorningEntries, Is.EqualTo(ShopConfig.MaxMorningEntries));
            var hash = s.StateHash();
            Assert.That(s.Unshelve(0, 1).Reason, Is.EqualTo(Reject.TooManyEntries), "上限を超える往復は拒否");
            Assert.That(s.Buy(1, 1).Reason, Is.EqualTo(Reject.TooManyEntries));
            Assert.That(s.StateHash(), Is.EqualTo(hash));
            Assert.That(s.SetTag(0, 120).Accepted, Is.True, "値札は台帳に書かないので上限に関係ない");

            // 次の朝は数え直し、上限まで書いた台帳のセーブも読める
            s.Open();
            while (s.Phase == Phase.Business) { s.NextCustomer(); if (s.Deal != null) { s.Decline(); } }
            s.NextDay();
            Assert.That(s.MorningEntries, Is.EqualTo(0));
            Assert.That(s.Shelve(0, 1).Accepted || s.Unshelve(0, 1).Accepted, Is.True);
            Assert.That(s.Clone().MorningEntries, Is.EqualTo(s.MorningEntries), "複製も数を持つ");
        }

        [Test]
        public void LedgerBoundCoversEveryDayAtTheCap()
        {
            Assert.That(ShopSaveCodec.MaxEntries, Is.EqualTo(ShopConfig.MaxLedgerEntries));
            Assert.That((long)ShopConfig.MaxDays * (ShopConfig.MaxMorningEntries + ShopConfig.MaxCustomers), Is.LessThanOrEqualTo(ShopSaveCodec.MaxEntries));

            // 7 日とも朝の取引を上限まで書いた台帳を保存して読む（上限ちょうどに近い大きなセーブ）
            var s = new ShopRun(ShopRules.Default, 5);
            for (int day = 1; day < s.Rules.Days; day++)
            {
                if (s.Warehouse[0] + s.Shelf[0] == 0) { Assert.That(s.Buy(0, 1).Accepted, Is.True); }
                while (s.MorningEntries < ShopConfig.MaxMorningEntries)
                {
                    var o = s.Shelf[0] > 0 ? s.Unshelve(0, 1) : s.Shelve(0, 1);
                    Assert.That(o.Accepted, Is.True);
                }

                s.Open();
                while (s.Phase == Phase.Business) { s.NextCustomer(); if (s.Deal != null) { s.Decline(); } }
                s.NextDay();
            }

            Assert.That(s.Ledger.Count, Is.GreaterThanOrEqualTo(6 * ShopConfig.MaxMorningEntries));
            var text = ShopSaveCodec.Encode(s);
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, text, out var back, out var error), Is.True, error?.Message);
            Assert.That(back!.StateHash(), Is.EqualTo(s.StateHash()));
        }

        [Test]
        public void ReplayRejectsAPriceOverTheBuyersLimit()
        {
            // 1 日目に薬草を売り、2 日目の朝へ
            var s = Lab.OpenWithHerbs(ShopRules.Default, count: 3);
            var d = Lab.NextDeal(s);
            Assert.That(s.Offer(d.Expect).Accepted, Is.True);
            while (s.Phase == Phase.Business) { s.NextCustomer(); if (s.Deal != null) { s.Decline(); } }
            s.NextDay();
            var sale = s.Ledger.Entries.First(e => e.Kind == EntryKind.Sale);
            var limit = d.Limit;

            string Forge(int price, int fundsDelta)
            {
                var lines = ShopSaveCodec.Encode(s).Split('\n').Where(l => l.Length > 0 && !l.StartsWith("checksum=", StringComparison.Ordinal)).ToList();
                var key = "e" + sale.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture) + "=";
                var i = lines.FindIndex(l => l.StartsWith(key, StringComparison.Ordinal));
                var f = lines[i].Substring(key.Length).Split(',');
                f[4] = price.ToString(System.Globalization.CultureInfo.InvariantCulture);
                lines[i] = key + string.Join(",", f);
                var j = lines.FindIndex(l => l.StartsWith("funds=", StringComparison.Ordinal));
                lines[j] = "funds=" + (s.Funds + fundsDelta).ToString(System.Globalization.CultureInfo.InvariantCulture);
                return SaveLines.Sign(string.Join("\n", lines) + "\n");
            }

            // 売値と資金の要約を合わせて書き換えても、その客の上限を超える売値は再生で拒否する
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, Forge(limit + 1, limit + 1 - sale.UnitPrice), out _, out var e1), Is.False);
            TestContext.WriteLine(e1!.Message);
            Assert.That(e1.Message, Does.Contain("上限"));

            // 上限ちょうどの売値は（帳簿としては）成り立つので読む（実際の交渉の経過までは確かめない）
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, Forge(limit, limit - sale.UnitPrice), out _, out var e2), Is.True, e2?.Message);
        }

        [Test]
        public void ReplayRejectsABuyLineWithAVisitor()
        {
            var s = new ShopRun(ShopRules.Default, 2);
            s.Buy(0, 1);
            s.Open();
            while (s.Phase == Phase.Business) { s.NextCustomer(); if (s.Deal != null) { s.Decline(); } }
            s.NextDay();
            var text = ShopSaveCodec.Encode(s);
            var forged = SaveLines.Sign(text.Substring(0, text.IndexOf("checksum=", StringComparison.Ordinal)).Replace(",-1\ns1=", ",3\ns1=", StringComparison.Ordinal));
            Assert.That(forged, Does.Not.EqualTo(text));
            Assert.That(ShopSaveCodec.TryDecode(ShopRules.Default, forged, out _, out var error), Is.False);
            Assert.That(error!.Message, Does.Contain("客"));
        }
    }
}
