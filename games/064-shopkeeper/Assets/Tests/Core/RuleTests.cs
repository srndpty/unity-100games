using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>段の遷移・朝の受付・交渉の式・夜と終わり。</summary>
    public sealed class RuleTests
    {
        [Test]
        public void PhasesRunMorningBusinessNightUntilFinished()
        {
            var s = new ShopRun(ShopRules.Default, 5);
            for (int day = 1; day <= s.Rules.Days; day++)
            {
                Assert.That(s.Day, Is.EqualTo(day));
                Assert.That(s.Phase, Is.EqualTo(Phase.Morning));
                Assert.That(s.Open().Accepted, Is.True);
                var visitors = s.Plan.Visitors.Count;
                for (int i = 0; i < visitors; i++)
                {
                    Assert.That(s.NextCustomer().Accepted, Is.True);
                    Assert.That(s.Deal, Is.Null, "棚が空なので見るだけ");
                }

                Assert.That(s.Phase, Is.EqualTo(Phase.Business));
                Assert.That(s.NextCustomer().Accepted, Is.True);
                Assert.That(s.Phase, Is.EqualTo(Phase.Night));
                Assert.That(s.Today.Visitors, Is.EqualTo(visitors));
                Assert.That(s.Today.Browsed, Is.EqualTo(visitors));
                Assert.That(s.NextDay().Accepted, Is.True);
            }

            Assert.That(s.Finished, Is.True);
            Assert.That(s.Day, Is.EqualTo(s.Rules.Days));
            Assert.That(s.Profit, Is.EqualTo(0));
        }

        [Test]
        public void EveryPhaseRejectsCommandsOfOtherPhasesWithoutChange()
        {
            var s = Lab.OpenWithHerbs();
            Check(s, Phase.Business, x => x.Buy(0, 1), x => x.Shelve(0, 1), x => x.Unshelve(0, 1), x => x.SetTag(0, 100), x => x.Open(), x => x.NextDay(), x => x.Accept(), x => x.Decline(), x => x.Offer(10));
            Lab.NextDeal(s);
            Check(s, Phase.Business, x => x.NextCustomer(), x => x.Buy(0, 1), x => x.Open(), x => x.NextDay());
            Assert.That(s.Decline().Accepted, Is.True);
            while (s.Phase == Phase.Business)
            {
                if (s.Deal != null) { s.Decline(); }
                else { s.NextCustomer(); }
            }

            Check(s, Phase.Night, x => x.Buy(0, 1), x => x.Open(), x => x.NextCustomer(), x => x.Offer(10), x => x.Accept(), x => x.SetTag(0, 100));
            var m = new ShopRun(ShopRules.Default, 1);
            Check(m, Phase.Morning, x => x.NextCustomer(), x => x.Offer(10), x => x.Accept(), x => x.Decline(), x => x.NextDay());

            // 終わった後の命令は全て拒否
            var f = new ShopRun(ShopRules.Create(new ShopConfig { Days = 1 }), 1);
            f.Open();
            while (f.Phase == Phase.Business) { f.NextCustomer(); }
            Assert.That(f.NextDay().Accepted, Is.True);
            Assert.That(f.Finished, Is.True);
            Check(f, Phase.Finished, x => x.Buy(0, 1), x => x.Open(), x => x.NextCustomer(), x => x.Offer(1), x => x.Accept(), x => x.Decline(), x => x.NextDay(), x => x.SetTag(0, 100));
        }

        private static void Check(ShopRun s, Phase phase, params System.Func<ShopRun, Outcome>[] commands)
        {
            Assert.That(s.Phase, Is.EqualTo(phase));
            foreach (var c in commands)
            {
                var hash = s.StateHash();
                var o = c(s);
                Assert.That(o.Accepted, Is.False, $"{phase} で受け付けた");
                Assert.That(s.StateHash(), Is.EqualTo(hash), $"{phase} の拒否（{o.Reason}）で状態が変わった");
                Assert.That(s.Events.Single().Kind, Is.EqualTo(EventKind.Rejected));
            }
        }

        [Test]
        public void ShelfHoldsAtMostEightKindsAndSixEach()
        {
            var s = new ShopRun(ShopRules.Create(new ShopConfig { StartFunds = 100_000 }), 2);
            for (int i = 0; i < ShopConfig.ItemCount; i++) { Assert.That(s.Buy(i, 2).Accepted, Is.True); }
            for (int i = 0; i < ShopConfig.ShelfKinds; i++) { Assert.That(s.Shelve(i, 1).Accepted, Is.True); }
            Assert.That(s.ShelfKinds, Is.EqualTo(ShopConfig.ShelfKinds));
            Assert.That(s.Shelve(8, 1).Reason, Is.EqualTo(Reject.ShelfFull), "9 種目は並べられない");
            Assert.That(s.Shelve(0, 1).Accepted, Is.True, "並んでいる種類は足せる");
            Assert.That(s.Unshelve(7, 1).Accepted, Is.True);
            Assert.That(s.Shelve(8, 1).Accepted, Is.True, "1 種下げれば並べられる");

            Assert.That(s.Buy(2, 6).Accepted, Is.True);
            Assert.That(s.Shelve(2, s.Rules.ShelfPerItem - 1).Accepted, Is.True);
            Assert.That(s.Shelve(2, 1).Reason, Is.EqualTo(Reject.ShelfItemFull));
            Assert.That(s.Unshelve(2, 7).Reason, Is.EqualTo(Reject.NotOnShelf));
            Lab.AssertLedgerMatches(s);
        }

        [Test]
        public void WarehouseCapacityAndSupplyLimitBuys()
        {
            var s = new ShopRun(ShopRules.Create(new ShopConfig { StartFunds = 100_000, WarehouseCapacity = 10 }), 2);
            Assert.That(s.Buy(0, 8).Accepted, Is.True);
            Assert.That(s.Buy(0, 1).Reason, Is.EqualTo(Reject.NoSupply), "問屋の 1 日の数を超える");
            Assert.That(s.Buy(1, 3).Reason, Is.EqualTo(Reject.WarehouseFull));
            Assert.That(s.Buy(1, 2).Accepted, Is.True);
            Assert.That(s.WarehouseTotal, Is.EqualTo(10));
            Assert.That(s.Shelve(0, 5).Accepted, Is.True);
            Assert.That(s.Buy(1, 4).Accepted, Is.True, "棚へ出した分は倉庫が空く");
        }

        [Test]
        public void SupplyRefillsEachMorning()
        {
            var s = new ShopRun(ShopRules.Create(new ShopConfig { StartFunds = 100_000 }), 2);
            Assert.That(s.Buy(9, 2).Accepted, Is.True);
            Assert.That(s.SupplyLeft[9], Is.EqualTo(0));
            s.Open();
            while (s.Phase == Phase.Business) { s.NextCustomer(); }
            s.NextDay();
            Assert.That(s.SupplyLeft[9], Is.EqualTo(2));
            Assert.That(s.Warehouse[9], Is.EqualTo(2), "在庫は翌日に持ち越す");
        }

        [TestCase(50, true)]
        [TestCase(200, true)]
        [TestCase(45, false)]
        [TestCase(205, false)]
        [TestCase(103, false)]
        public void TagsAreFiftyToTwoHundredInStepsOfFive(int percent, bool ok)
        {
            var s = new ShopRun(ShopRules.Default, 1);
            Assert.That(s.SetTag(3, percent).Accepted, Is.EqualTo(ok));
            Assert.That(s.Tags[3], Is.EqualTo(ok ? percent : 100));
        }

        [Test]
        public void TagPriceIsBaseTimesPercentFloored()
        {
            var s = new ShopRun(ShopRules.Default, 1);
            s.SetTag(2, 55); // パン 30 × 55% = 16.5
            Assert.That(s.TagPrice(2), Is.EqualTo(16));
        }

        [Test]
        public void CounterFollowsTheHaggleFormula()
        {
            var s = Lab.OpenWithHerbs(Lab.Eager(c => { foreach (var t in c.Types) { t.Patience = 5; } }));
            var d = Lab.NextDeal(s);
            while (d.Limit <= d.Expect)
            {
                s.Decline();
                d = Lab.NextDeal(s);
            }

            var haggle = s.Rules.Type(d.Type).Haggle;
            var p = d.Limit;

            Assert.That(s.Offer(p).Accepted, Is.True);
            Assert.That(d.State, Is.EqualTo(DealState.Countered));
            var expected = System.Math.Max(d.Expect, p - ((p - d.Expect) * haggle / 100));
            Assert.That(d.Counter, Is.EqualTo(expected));
            Assert.That(d.Counter, Is.InRange(d.Expect, d.Limit));
            Assert.That(d.Mood, Is.EqualTo(d.MaxMood), "上限ちょうどは機嫌を下げない");

            // 前より高い値は機嫌を下げる
            Assert.That(s.Offer(p + 1).Accepted, Is.True);
            Assert.That(d.Mood, Is.EqualTo(d.MaxMood - 2), "上限を超え、前より高い");

            // 言い返しを受け入れると、その額で売れる
            var counter = d.Counter;
            Assert.That(s.Accept().Accepted, Is.True);
            Assert.That(d.Price, Is.EqualTo(counter));
            Assert.That(s.Ledger.Entries[s.Ledger.Count - 1].UnitPrice, Is.EqualTo(counter));
        }

        [Test]
        public void OfferBelowExpectSellsAtTheOfferedPrice()
        {
            var s = Lab.OpenWithHerbs();
            var d = Lab.NextDeal(s);
            Assert.That(s.Offer(1).Accepted, Is.True);
            Assert.That(d.Price, Is.EqualTo(1));
            Assert.That(s.Today.Revenue, Is.EqualTo(1));
        }

        [Test]
        public void OfferPriceBoundsAreChecked()
        {
            var s = Lab.OpenWithHerbs();
            var d = Lab.NextDeal(s);
            var hash = s.StateHash();
            Assert.That(s.Offer(0).Reason, Is.EqualTo(Reject.BadPrice));
            Assert.That(s.Offer(s.Rules.Item(d.Item).MaxOffer + 1).Reason, Is.EqualTo(Reject.BadPrice));
            Assert.That(s.StateHash(), Is.EqualTo(hash));
            Assert.That(s.Offer(s.Rules.Item(d.Item).MaxOffer).Accepted, Is.True);
        }

        [Test]
        public void CustomersSkipItemsOverBudget()
        {
            // 子どもだけが来る店に指輪だけを並べると、誰も手に取らない
            var rules = Lab.Eager(c =>
            {
                for (int t = 0; t < c.Types.Length; t++) { c.Types[t].Weight = t == 0 ? 1 : 0; }
                c.StartFunds = 10_000;
            });
            var s = new ShopRun(rules, 4);
            s.Buy(9, 2);
            s.Shelve(9, 2);
            s.Open();
            while (s.Phase == Phase.Business)
            {
                s.NextCustomer();
                Assert.That(s.Deal, Is.Null);
            }

            Assert.That(s.Stats[0].Browsed, Is.EqualTo(s.Stats[0].Visitors));
        }

        [Test]
        public void ProfitIsFundsMinusStartAndStarsFollowThresholds()
        {
            var s = Lab.OpenWithHerbs();
            var d = Lab.NextDeal(s);
            s.Offer(d.Expect);
            var t = s.Ledger.Totals(s.Rules.StartFunds);
            Assert.That(s.Profit, Is.EqualTo(s.Funds - s.Rules.StartFunds));
            Assert.That(s.Profit, Is.EqualTo(t.Revenue - t.Purchases));
            Assert.That(s.Stars, Is.EqualTo(0));
            Assert.That(s.Succeeded, Is.False);
        }

        [Test]
        public void CloneIsIndependent()
        {
            var s = Lab.OpenWithHerbs();
            Lab.NextDeal(s);
            var c = s.Clone();
            Assert.That(c.StateHash(), Is.EqualTo(s.StateHash()));
            s.Decline();
            Assert.That(c.Deal, Is.Not.Null);
            Assert.That(c.StateHash(), Is.Not.EqualTo(s.StateHash()));
            Assert.That(c.Offer(c.Deal!.Expect).Accepted, Is.True);
            Assert.That(s.Ledger.Count, Is.Not.EqualTo(c.Ledger.Count));
            Lab.AssertLedgerMatches(s);
            Lab.AssertLedgerMatches(c);
        }

        [Test]
        public void HashSeesTagsDealAndLedger()
        {
            var a = new ShopRun(ShopRules.Default, 1);
            var b = new ShopRun(ShopRules.Default, 1);
            Assert.That(a.StateHash(), Is.EqualTo(b.StateHash()));
            b.SetTag(0, 105);
            Assert.That(a.StateHash(), Is.Not.EqualTo(b.StateHash()));
            Assert.That(new ShopRun(ShopRules.Default, 2).StateHash(), Is.Not.EqualTo(a.StateHash()), "シード");
            Assert.That(new ShopRun(Lab.Eager(), 1).StateHash(), Is.Not.EqualTo(a.StateHash()), "規則の指紋");
        }
    }
}
