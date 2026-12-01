using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>完了判定：7 日後の利益を計算／高値・安値の需要差が現れる。ほか日の計画と需要のモデル。</summary>
    public sealed class AcceptanceTests
    {
        [Test]
        public void ProfitAfterSevenDaysIsFixedAndMatchesTheLedger([Values(1, 2, 3)] int seed)
        {
            var s = Lab.RandomRun(ShopRules.Default, seed, seed + 100);
            Assert.That(s.Day, Is.EqualTo(7));
            var t = s.Ledger.Totals(s.Rules.StartFunds);
            Assert.That(s.Profit, Is.EqualTo(s.Funds - s.Rules.StartFunds));
            Assert.That(s.Profit, Is.EqualTo(t.Revenue - t.Purchases), "利益 ＝ 販売の合計 − 仕入れの合計");
            Assert.That(t.Cogs + t.RemainingCost, Is.EqualTo(t.Purchases), "売上原価 ＋ 残った在庫の原価 ＝ 仕入れ");
            Assert.That(s.Stats.Count, Is.EqualTo(7));

            // 終わった後は何も受け付けず、利益も変わらない
            var hash = s.StateHash();
            var profit = s.Profit;
            Assert.That(s.Buy(0, 1).Accepted, Is.False);
            Assert.That(s.Open().Accepted, Is.False);
            Assert.That(s.NextCustomer().Accepted, Is.False);
            Assert.That(s.NextDay().Accepted, Is.False);
            Assert.That(s.StateHash(), Is.EqualTo(hash));
            Assert.That(s.Profit, Is.EqualTo(profit));
        }

        [Test]
        public void CheapTagsSellMoreThanExpensiveTags()
        {
            // 同じ品（回復薬）を値札 80% と 150% で置き、20 シードで「手に取った数」と「売れた数」を比べる
            int Run(int tag, out int picked)
            {
                picked = 0;
                var sold = 0;
                for (int seed = 1; seed <= 20; seed++)
                {
                    var s = new ShopRun(ShopRules.Create(new ShopConfig { StartFunds = 100_000 }), seed);
                    s.Buy(1, 6);
                    s.Shelve(1, 6);
                    s.SetTag(1, tag);
                    s.Open();
                    while (s.Phase == Phase.Business)
                    {
                        s.NextCustomer();
                        if (s.Deal == null) { continue; }
                        picked++;

                        // 値札の額をそのまま出し、言い返されたら断る
                        s.Offer(s.Deal.TagPrice);
                        if (s.Deal != null) { s.Decline(); }
                        else if (s.LastDeal!.State == DealState.Sold) { sold++; }
                    }
                }

                return sold;
            }

            var cheapSold = Run(80, out var cheapPicked);
            var dearSold = Run(150, out var dearPicked);
            TestContext.WriteLine($"80%: 手に取った {cheapPicked}・売れた {cheapSold} ／ 150%: 手に取った {dearPicked}・売れた {dearSold}");
            Assert.That(cheapPicked, Is.GreaterThan(dearPicked), "高い値札は手に取られにくい");
            Assert.That(cheapSold, Is.GreaterThan(dearSold * 2), "高い値札は値札のままでは売れにくい");
        }

        [Test]
        public void HotItemsArePickedMoreThanColdItems()
        {
            int hotPicks = 0, coldPicks = 0;
            for (int seed = 1; seed <= 40; seed++)
            {
                var s = new ShopRun(ShopRules.Create(new ShopConfig { StartFunds = 100_000, BrowseWeight = 0 }), seed);
                var hot = s.Plan.HotItem;
                var cold = s.Plan.ColdItem;
                foreach (var i in new[] { hot, cold })
                {
                    s.Buy(i, 2);
                    s.Shelve(i, 2);
                }

                s.Open();
                while (s.Phase == Phase.Business)
                {
                    s.NextCustomer();
                    if (s.Deal == null) { continue; }
                    if (s.Deal.Item == hot) { hotPicks++; }
                    else { coldPicks++; }
                    s.Decline();
                }
            }

            TestContext.WriteLine($"流行 {hotPicks}・不人気 {coldPicks}");
            Assert.That(hotPicks, Is.GreaterThan(coldPicks * 3 / 2));
        }

        [Test]
        public void PriceFactorIsOneAtValueAndZeroAtDouble()
        {
            Assert.That(DemandModel.PriceFactor(100, 100), Is.EqualTo(1000));
            Assert.That(DemandModel.PriceFactor(200, 100), Is.EqualTo(0));
            Assert.That(DemandModel.PriceFactor(250, 100), Is.EqualTo(0));
            Assert.That(DemandModel.PriceFactor(60, 100), Is.EqualTo(1400));
            Assert.That(DemandModel.PriceFactor(10, 100), Is.EqualTo(1400));
            Assert.That(DemandModel.PriceFactor(150, 100), Is.EqualTo(500));
            Assert.That(DemandModel.PriceFactor(150, 100), Is.LessThan(DemandModel.PriceFactor(149, 100)));
        }

        [Test]
        public void PlansAreDeterministicAndVaryBySeedAndDay()
        {
            var r = ShopRules.Default;
            var a = DayPlan.Create(r, 5, 3);
            var b = DayPlan.Create(r, 5, 3);
            Assert.That(a.HotItem, Is.EqualTo(b.HotItem));
            Assert.That(a.Visitors.Select(v => (v.Type, v.ExpectPercent, v.TolerancePercent, v.ChoiceRoll)), Is.EqualTo(b.Visitors.Select(v => (v.Type, v.ExpectPercent, v.TolerancePercent, v.ChoiceRoll))));

            var hots = Enumerable.Range(1, 30).Select(seed => DayPlan.Create(r, seed, 1).HotItem).Distinct().Count();
            Assert.That(hots, Is.GreaterThan(5), "流行の品がシードで変わる");
            var days = Enumerable.Range(1, 7).Select(d => DayPlan.Create(r, 5, d).Visitors.Count).ToList();
            Assert.That(days.Distinct().Count(), Is.GreaterThan(1), "客の数が日で変わる");
        }

        [Test]
        public void PlanValuesStayInConfiguredRanges([Range(1, 30)] int seed)
        {
            var r = ShopRules.Default;
            for (int day = 1; day <= r.Days; day++)
            {
                var p = DayPlan.Create(r, seed, day);
                Assert.That(p.HotItem, Is.Not.EqualTo(p.ColdItem));
                Assert.That(p.Visitors.Count, Is.InRange(r.CustomersMin, r.CustomersMax));
                for (int i = 0; i < ShopConfig.ItemCount; i++)
                {
                    var b = r.Item(i).BasePrice;
                    Assert.That(p.Wholesale(i), Is.InRange(b * r.WholesaleMin / 100, b * r.WholesaleMax / 100));
                }

                foreach (var v in p.Visitors)
                {
                    var t = r.Type(v.Type);
                    Assert.That(v.ExpectPercent, Is.InRange(t.ExpectMin, t.ExpectMax));
                    Assert.That(v.TolerancePercent, Is.InRange(t.ToleranceMin, t.ToleranceMax));
                }
            }
        }

        [Test]
        public void TypesWithZeroWeightNeverCome()
        {
            var r = ShopRules.Create(new ShopConfig { Types = ShopConfig.DefaultTypes().Select((t, i) => { t.Weight = i == 2 ? 5 : 0; return t; }).ToArray() });
            var p = DayPlan.Create(r, 1, 1);
            Assert.That(p.Visitors.All(v => v.Type == 2), Is.True);
        }
    }
}
