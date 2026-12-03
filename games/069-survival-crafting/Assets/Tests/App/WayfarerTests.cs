using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役と遊べるかの検証。</summary>
    public class WayfarerTests
    {
        /// <summary>素直な操縦役の通しの最終ハッシュ（.NET と Mono で同じ。設定・規則・操縦役を変えたら測り直す）。</summary>
        private const uint StraightSeed1Hash = 0xDF7B2559u;

        [Test]
        public void StraightPilotSurvivesWithEveryCommandConfirmed()
        {
            var r = Playability.Play(new SurvivalConfig(), 1, WayfarerPolicy.Straight);
            Assert.That(r.Result, Is.EqualTo(RunResult.Won), r.ToString());
            Assert.That(r.Failures, Is.Empty);
            Assert.That(r.CommandsAccepted, Is.EqualTo(r.CommandsSent));
            Assert.That(r.FiresPlaced, Is.EqualTo(1));
            Assert.That(r.Feeds, Is.GreaterThan(0));
            Assert.That(r.Meals, Is.GreaterThan(0));
            Assert.That(r.Hash, Is.EqualTo(StraightSeed1Hash), $"0x{r.Hash:X8}");
        }

        [Test]
        public void NoFireAndIdleFallToDarkness()
        {
            var noFire = Playability.Play(new SurvivalConfig(), 2, WayfarerPolicy.NoFire);
            Assert.That(noFire.Result, Is.EqualTo(RunResult.Lost));
            Assert.That(noFire.Cause, Is.EqualTo(LossCause.Darkness));
            Assert.That(noFire.Gathers, Is.GreaterThan(5), "昼は同じように集めている");
            Assert.That(noFire.Failures, Is.Empty);
            var idle = Playability.Play(new SurvivalConfig(), 2, WayfarerPolicy.Idle);
            Assert.That(idle.Result, Is.EqualTo(RunResult.Lost));
            Assert.That(idle.CommandsSent, Is.EqualTo(0));
        }

        /// <summary>途中でやめた試合の後でも、同じシードの試合は同じ最終ハッシュ（操縦役が前の試合の判断を持ち越さない、023）。</summary>
        [Test]
        public void PilotForgetsTheAbandonedRun()
        {
            var config = new SurvivalConfig();
            var fresh = Playability.Play(config, 4, WayfarerPolicy.Straight);

            var flow = new SurvivalFlow(config, 99);
            var pilot = new Wayfarer(WayfarerPolicy.Straight);
            flow.StartWithSeed(4);
            for (var i = 0; i < 1500; i++)
            {
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            flow.StartWithSeed(4);
            while (!flow.Run!.Finished)
            {
                pilot.Drive(flow);
                flow.StepTicks(1);
            }

            Assert.That(flow.Run.StateHash(), Is.EqualTo(fresh.Hash));
        }

        [Test]
        public void DefaultConfigIsPlayable()
        {
            Assert.That(Playability.Check(new SurvivalConfig(), 5), Is.Empty);
        }

        [Test]
        public void ConfigWithUnreachableCampfireIsNotPlayable()
        {
            var config = new SurvivalConfig();
            config.Recipes[4].InputCounts[0] = 19; // 焚火に丸太 19：操縦役は 6 本しか集めない
            var errors = Playability.Check(config, 1);
            Assert.That(errors, Is.Not.Empty);
            Assert.That(errors[0], Does.StartWith("素直な操縦役が負けた"));
        }
    }
}
