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
            // 規則は整数と Tick だけなので、Mono と .NET で同じ最終盤面になる（013）。規則・既定値・計画を変えたら更新する
            Assert.That(Playability.Simulate(ColonyRules.Default, Plans.Plan.Straight, 3).Hash, Is.EqualTo(3777977588u));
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
