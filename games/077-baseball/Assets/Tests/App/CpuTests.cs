using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class CpuTests
    {
        [Test]
        public void PitchPlansAreValidAndVaried()
        {
            var flow = new FlowConfig();
            int zone = 0, kinds = 0;
            var seen = new bool[3];
            for (var seed = 1; seed <= 400; seed++)
            {
                var game = BallGame.Standard(new BallConfig(), seed);
                var plan = Cpu.Pitch(game, flow);
                Assert.That(plan.Course.IsValid, Is.True);
                Assert.That(plan.ReleaseTick, Is.GreaterThanOrEqualTo(1));
                var maxError = flow.CpuReleaseError * (BatterData.MaxAbility + 1 - game.Team(1).Control) / BatterData.MaxAbility;
                Assert.That(plan.ReleaseTick - game.Config.GaugeRiseTicks, Is.InRange(-maxError, maxError));
                if (plan.Course.IsZone) { zone++; }
                if (!seen[(int)plan.Kind]) { kinds++; }
                seen[(int)plan.Kind] = true;
                Assert.That(Cpu.Pitch(game, flow).Course, Is.EqualTo(plan.Course), "同じ球数なら同じ計画");
            }

            Assert.That(kinds, Is.EqualTo(3));
            Assert.That(zone, Is.InRange(400 * (flow.CpuStrikePercent - 10) / 100, 400 * (flow.CpuStrikePercent + 10) / 100));
        }

        [Test]
        public void SwingPlansAimNearTheArrivalAndTimeTheContact()
        {
            var flow = new FlowConfig();
            for (var seed = 1; seed <= 100; seed++)
            {
                var game = BallGame.Standard(new BallConfig(), seed);
                game.StartPitch(PitchKind.Straight, new Course(0, 0));
                game.Release();
                var plan = Cpu.Bat(game, flow);
                var arrival = game.Flight!.Value.Arrival;
                Assert.That(System.Math.Abs(plan.Aim.X - arrival.X), Is.LessThanOrEqualTo(flow.CpuAimError));
                Assert.That(System.Math.Abs(plan.Aim.Y - arrival.Y), Is.LessThanOrEqualTo(flow.CpuAimError));
                var timing = plan.SwingTick + game.Config.SwingDelay - game.Flight.Value.Ticks;
                Assert.That(timing, Is.InRange(-flow.CpuTimingError, flow.CpuTimingError));
            }
        }

        [Test]
        public void ZeroChanceBatterNeverSwingsAndTheCpuIsNeverRefused()
        {
            // CPU の命令が拒否されたら Flow は例外にする。振らない打者でも試合が終わる（四球と三振だけ）。
            var flow = new FlowConfig { CpuSwingPercent = 0, CpuChasePercent = 0 };
            var result = Playability.Play(new BallConfig(), flow, 11);
            Assert.That(result.Finished, Is.True, result.ToString());
            Assert.That(result.Clean, Is.True, result.ToString());
        }

        [Test]
        public void OutcomeIsToldFromTheHumanSide()
        {
            var game = BallGame.Standard(new BallConfig(), 1);
            game.Situate(2, HalfInning.Bottom, 2, Bases.Empty, visitorRuns: 3, homeRuns: 1);
            game.ResolvePlate(PlateResult.Strikeout);
            while (!game.IsFinished) { game.Step(); }
            Assert.That(game.Winner, Is.EqualTo(GameWinner.Visitors));
            Assert.That(Texts.Outcome(game), Is.EqualTo("勝ち！ 3 - 1"));
        }
    }
}
