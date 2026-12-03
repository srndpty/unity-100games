using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役と遊べるかの検証。</summary>
    public sealed class RangerTests
    {
        [Test]
        public void DefaultConfigIsPlayable()
        {
            var errors = Playability.Check(new EcoConfig());
            Assert.That(errors, Is.Empty, string.Join(" / ", errors));
        }

        [Test]
        public void UnplayableConfigIsRejected()
        {
            // 肉食がすぐ飢える設定：操縦役でも共存させられない
            var config = new EcoConfig();
            config.Carnivore.Metabolism = 40;
            var errors = Playability.Check(config);
            Assert.That(errors, Is.Not.Empty);
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void RangerKeepsAllThreeAliveWithCleanInterventions(int seed)
        {
            var flow = Drive.Start(seed);
            var ranger = new Ranger();
            Drive.ToEnd(flow, ranger);
            Assert.That(ranger.Clean, Is.True, string.Join(" / ", ranger.Failures));
            Assert.That(ranger.Resumed, Is.True);
            Assert.That(ranger.Accepted, Is.Positive);
            Assert.That(flow.Eco!.Outcome, Is.EqualTo(Outcome.Won));
            Assert.That(flow.Executed, Is.EqualTo(ranger.Accepted), "送った介入は全て受理され、記録の数と一致する");
        }

        [Test]
        public void RangerResetsOnANewMatch()
        {
            var flow = Drive.Start(1);
            var ranger = new Ranger();
            for (var i = 0; i < 300; i++)
            {
                ranger.Act(flow);
                flow.FlushIntents();
                flow.StepTicks(1);
            }

            Assert.That(ranger.Accepted, Is.Positive);
            flow.StartNew(EcoSetup.Default(new EcoConfig(), 2));
            ranger.Act(flow);
            Assert.That(ranger.Accepted, Is.Zero);
            Assert.That(ranger.Resumed, Is.False);

            // 途中でやめた試合の後でも、同じシードなら同じ結果（023）
            Drive.ToEnd(flow, ranger);
            var fresh = Drive.Start(2);
            Drive.ToEnd(fresh, new Ranger());
            Assert.That(flow.Eco!.SeriesHash(), Is.EqualTo(fresh.Eco!.SeriesHash()));
        }

        [Test]
        public void PassiveRangerOnlyResumes()
        {
            var flow = Drive.Start(1);
            Drive.ToEnd(flow, new Ranger { Passive = true });
            Assert.That(flow.Executed, Is.Zero);
            Assert.That(flow.Eco!.Tick, Is.Positive);
        }

        [Test]
        public void SwingsNeedARiseAndAFall()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, 1));
            Assert.That(Playability.Swings(eco, Species.Herbivore), Is.False, "開始の 1 点だけでは波はない");
            while (!eco.IsFinished) { eco.Step(); }
            Assert.That(Playability.Swings(eco, Species.Herbivore), Is.True);
        }
    }
}
