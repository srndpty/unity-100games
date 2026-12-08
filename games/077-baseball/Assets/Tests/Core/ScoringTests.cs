using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：本塁到達時の得点計算。</summary>
    public sealed class ScoringTests
    {
        private static readonly int[] _allHome = { 0, 4, 4, 4 };

        [Test]
        public void BasesLoadedWalkForcesInOneRun()
        {
            var game = Loaded(out _);
            game.ResolvePlate(PlateResult.Walk);
            Assert.That(game.Runs(0), Is.EqualTo(1));
            Assert.That(game.RunsIn(0, 1), Is.EqualTo(1), "今のイニングに数える");
            Assert.That(game.Bases.Mask, Is.EqualTo(0b111));
            Assert.That(game.Bases[3].Id, Is.EqualTo(12), "二塁の走者が三塁へ");
            Assert.That(TestKit.Count(game.Events, GameEventKind.Scored), Is.EqualTo(1));
        }

        [Test]
        public void GrandSlamScoresFour()
        {
            var game = Loaded(out _);
            game.ResolvePlate(PlateResult.HomeRun);
            Assert.That(game.Runs(0), Is.EqualTo(4));
            Assert.That(game.Bases.Count, Is.Zero);
        }

        [Test]
        public void ForcedRunnerScoresOnAGroundOutBeforeTheThirdOut()
        {
            var game = Loaded(out _, outs: 1);
            game.ResolvePlate(PlateResult.GroundOut);
            Assert.That(game.Outs, Is.EqualTo(2));
            Assert.That(game.Runs(0), Is.EqualTo(1));
            Assert.That(game.Bases.Mask, Is.EqualTo(0b110), "打者はアウト、一塁は空く");
        }

        [Test]
        public void ThirdOutOnAGroundOutCancelsTheRun()
        {
            var game = Loaded(out _, outs: 2);
            game.ResolvePlate(PlateResult.GroundOut);
            Assert.That(game.Outs, Is.EqualTo(3));
            Assert.That(game.Runs(0), Is.Zero);
            Assert.That(TestKit.Count(game.Events, GameEventKind.Scored), Is.Zero);
            Assert.That(TestKit.Count(game.Events, GameEventKind.RunsCancelled), Is.EqualTo(1));
        }

        [Test]
        public void UnforcedRunnerHoldsOnAGroundOut()
        {
            var game = TestKit.Game(1);
            game.Situate(0, HalfInning.Top, 1, TestKit.Bases(0b100));
            game.ResolvePlate(PlateResult.GroundOut);
            Assert.That(game.Runs(0), Is.Zero);
            Assert.That(game.Bases.Mask, Is.EqualTo(0b100));
        }

        [Test]
        public void RunnersHoldOnAFlyOut()
        {
            var game = Loaded(out var before, outs: 0);
            game.ResolvePlate(PlateResult.FlyOut);
            Assert.That(game.Runs(0), Is.Zero);
            Assert.That(game.Bases, Is.EqualTo(before));
        }

        [Test]
        public void HitScoresEveryRunnerReachingHome()
        {
            var game = Loaded(out _);
            game.ResolvePlate(PlateResult.TwoBaseHit, _allHome);
            Assert.That(game.Runs(0), Is.EqualTo(3));
            Assert.That(game.Bases.Mask, Is.EqualTo(0b010), "打者は二塁");
        }

        [Test]
        public void WalkOffStopsAtTheWinningRun()
        {
            var game = TestKit.Game(1);
            game.Situate(2, HalfInning.Bottom, 1, TestKit.Bases(0b111), visitorRuns: 2, homeRuns: 2);
            game.ResolvePlate(PlateResult.OneBaseHit, _allHome);
            Assert.That(game.Runs(1), Is.EqualTo(3), "勝ち越しの 1 点で打ち切る");
            Assert.That(TestKit.Count(game.Events, GameEventKind.RunsCancelled), Is.EqualTo(1));
            InningTests.Finish(game, BallPhase.GameOver);
            Assert.That(game.Winner, Is.EqualTo(GameWinner.Home));
        }

        [Test]
        public void WalkOffHomeRunCountsEveryRun()
        {
            var game = TestKit.Game(1);
            game.Situate(2, HalfInning.Bottom, 0, TestKit.Bases(0b111), visitorRuns: 3, homeRuns: 2);
            game.ResolvePlate(PlateResult.HomeRun);
            Assert.That(game.Runs(1), Is.EqualTo(6));
            InningTests.Finish(game, BallPhase.GameOver);
            Assert.That(game.Winner, Is.EqualTo(GameWinner.Home));
        }

        [Test]
        public void ScoreboardEqualsTheScoredEventsOverWholeGames()
        {
            for (var seed = 1; seed <= 40; seed++)
            {
                var game = TestKit.Game(seed);
                var scored = new int[2];
                TestKit.PlayOut(game, seed, g =>
                {
                    foreach (var e in g.Events)
                    {
                        if (e.Kind == GameEventKind.Scored) { scored[e.Value]++; }
                    }
                });
                Assert.That(game.Runs(0), Is.EqualTo(scored[0]), $"シード {seed}");
                Assert.That(game.Runs(1), Is.EqualTo(scored[1]), $"シード {seed}");
            }
        }

        private static BallGame Loaded(out Bases bases, int outs = 0)
        {
            var game = TestKit.Game(1);
            bases = TestKit.Bases(0b111);
            game.Situate(1, HalfInning.Top, outs, bases);
            return game;
        }
    }
}
