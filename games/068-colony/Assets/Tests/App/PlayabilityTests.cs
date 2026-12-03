using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PlayabilityTests
    {
        [Test]
        public void DefaultConfigIsPlayable()
        {
            Assert.That(Playability.Check(new ColonyConfig()), Is.Empty);
        }

        [Test]
        public void NoFieldStarves()
        {
            var r = Playability.Simulate(ColonyRules.Default, Plans.Plan.NoField, 1);
            Assert.That(r.Outcome, Is.EqualTo(ColonyOutcome.Lost));
            Assert.That(r.FirstCollapse, Is.GreaterThan(0));
        }

        [Test]
        public void UnplayableConfigIsReported()
        {
            // 作物が実らなければ素直な計画でも飢える
            var config = new ColonyConfig { CropYield = 1, GrowTicks = 20_000 };
            Assume.That(config.Validate(), Is.Empty);
            Assert.That(Playability.Check(config), Has.Some.Contains("全員が生き延びない"));
        }

        [Test]
        public void MovedMapIsReportedAsRejectedPlan()
        {
            // 肥沃な土を別の場所に移すと、素直な計画の畑が置けない
            var config = new ColonyConfig();
            var rows = (string[])config.MapRows.Clone();
            for (var i = 0; i < rows.Length; i++) { rows[i] = rows[i].Replace(',', '.'); }
            rows[1] = rows[1].Remove(0, 1).Insert(0, ",");
            config.MapRows = rows;
            Assume.That(config.Validate(), Is.Empty);
            Assert.That(Playability.Check(config), Has.Some.Contains("素直な計画が置けない"));
        }

        [Test]
        public void FinalHashIsFixedOnMonoAndDotNet()
        {
            // 規則は整数と Tick だけなので、Mono と .NET で同じ最終盤面になる（013）。規則・既定値・計画を変えたら更新する。
            // 3777977588 → 2565760198：コードレビュー対応で、運搬・調理の効用に歩く全ての区間を数え（住民 3 の栽培と調理が同点で、
            // 近い畑仕事が毎回勝ち調理が 0 回になったので、既定の優先度を栽培 2・調理 1 に変えた）、割り込みを食べる計画と同じ条件にした
            Assert.That(Playability.Simulate(ColonyRules.Default, Plans.Plan.Straight, 3).Hash, Is.EqualTo(2565760198u));
        }

        [Test]
        public void BrokenFoodChainIsReported()
        {
            // 調理が終わらなければ、勝てても食料の連鎖（収穫 → 調理 → 食事）が働かない
            var config = new ColonyConfig { CookWork = 1_000_000 };
            Assume.That(config.Validate(), Is.Empty);
            Assert.That(Playability.Check(config), Has.Some.Contains("食料の連鎖"));
        }

        [Test]
        public void NegativePlansFailForTheirOwnReason()
        {
            var rules = ColonyRules.Default;
            var straight = Playability.Simulate(rules, Plans.Plan.Straight, 1);
            var noField = Playability.Simulate(rules, Plans.Plan.NoField, 1);
            var noStove = Playability.Simulate(rules, Plans.Plan.NoStove, 1);
            Assert.That(noField.Rejected, Is.EqualTo(0), "畑を省いた以外の指示は全て受理される");
            Assert.That(noField.Harvests, Is.EqualTo(0));
            Assert.That(noStove.Rejected, Is.EqualTo(0));
            Assert.That(noStove.Cooked, Is.EqualTo(0));
            Assert.That(straight.Cooked, Is.GreaterThan(0));
            Assert.That(noStove.StarvingInterrupts, Is.GreaterThan(straight.StarvingInterrupts), "調理台があると飢えて中断する回数が減る");
        }

        [Test]
        public void SimulationIsDeterministic()
        {
            var a = Playability.Simulate(ColonyRules.Default, Plans.Plan.Straight, 4);
            var b = Playability.Simulate(ColonyRules.Default, Plans.Plan.Straight, 4);
            Assert.That(a.Hash, Is.EqualTo(b.Hash));
            Assert.That(a.ToString(), Is.EqualTo(b.ToString()));
        }
    }
}
