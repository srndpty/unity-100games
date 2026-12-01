using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>台帳：先入先出の原価・作り直し・乱択の通しの固定ハッシュ。</summary>
    public sealed class LedgerTests
    {
        [Test]
        public void CostOfSaleIsFirstInFirstOut()
        {
            // 1 日目と 2 日目で卸値が違う回復薬を、1 日目の分から売る
            var rules = Lab.Eager(c => c.StartFunds = 100_000);
            var s = new ShopRun(rules, 13);
            var day1 = s.Plan.Wholesale(1);
            s.Buy(1, 1);
            s.Shelve(1, 1);
            s.Open();
            while (s.Phase == Phase.Business)
            {
                s.NextCustomer();
                if (s.Deal != null) { s.Decline(); }
            }

            s.NextDay();
            var day2 = s.Plan.Wholesale(1);
            s.Buy(1, 2);
            s.Shelve(1, 2);
            s.Open();
            var d = Lab.NextDeal(s);
            s.Offer(d.Expect);
            Assert.That(s.Today.Cogs, Is.EqualTo(day1), "古いロットの原価");
            var t = s.Ledger.Totals(rules.StartFunds);
            Assert.That(t.Cogs, Is.EqualTo(day1));
            Assert.That(t.RemainingCost, Is.EqualTo(day2 * 2));
            Assert.That(s.Ledger.RemainingCost(1), Is.EqualTo(day2 * 2));
        }

        [Test]
        public void EntriesAreNumberedInOrderAndCarryTheirDay()
        {
            var s = Lab.RandomRun(ShopRules.Default, 4, 44);
            var entries = s.Ledger.Entries;
            for (int i = 0; i < entries.Count; i++) { Assert.That(entries[i].Seq, Is.EqualTo(i)); }
            Assert.That(entries.Select(e => e.Day), Is.Ordered);
        }

        [Test]
        public void RandomRunHashIsFixed()
        {
            // 整数だけの規則なので .NET と Mono で同じ値になる
            var s = Lab.RandomRun(ShopRules.Default, 2026, 64);
            TestContext.WriteLine($"0x{s.StateHash():X8} 利益 {s.Profit} 台帳 {s.Ledger.Count}");
            Assert.That(s.StateHash(), Is.EqualTo(Expected.RandomRunHash));
        }
    }

    /// <summary>固定値（規則の既定値を変えたら測り直す）。</summary>
    internal static class Expected
    {
        public const uint RandomRunHash = 0x030705A2;
    }
}
