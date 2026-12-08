using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：3 アウトで攻守交代。試合の終わり方（3 回表で後攻が勝っていれば裏なし・サヨナラ・引き分け）も。</summary>
    public sealed class InningTests
    {
        private static readonly PlateResult[] _outs = { PlateResult.Strikeout, PlateResult.GroundOut, PlateResult.FlyOut };

        [Test]
        public void ThirdOutOfEveryKindChangesSides([ValueSource(nameof(_outs))] PlateResult first, [ValueSource(nameof(_outs))] PlateResult second, [ValueSource(nameof(_outs))] PlateResult third)
        {
            var game = TestKit.Game(1);
            game.Situate(0, HalfInning.Top, 0, TestKit.Bases(0b011));
            var homeOrder = game.OrderOf(1);
            foreach (var result in new[] { first, second })
            {
                game.ResolvePlate(result);
                Finish(game, BallPhase.PitchSelect);
                Assert.That(game.Half, Is.EqualTo(HalfInning.Top), "2 アウトまでは替わらない");
            }

            Assert.That(game.Outs, Is.EqualTo(2));
            var visitorOrder = game.OrderOf(0);
            game.ResolvePlate(third);
            Assert.That(game.Outs, Is.EqualTo(3));
            Finish(game, BallPhase.Change);
            Assert.That(game.Half, Is.EqualTo(HalfInning.Top), "交代を見せている間はまだ表");
            Finish(game, BallPhase.PitchSelect);
            Assert.That(game.Half, Is.EqualTo(HalfInning.Bottom));
            Assert.That(game.Inning, Is.EqualTo(0));
            Assert.That(game.Outs, Is.Zero);
            Assert.That(game.Balls, Is.Zero);
            Assert.That(game.Strikes, Is.Zero);
            Assert.That(game.Bases.Count, Is.Zero);
            Assert.That(game.BattingTeam, Is.EqualTo(1));
            Assert.That(game.BatterOrder, Is.EqualTo(homeOrder), "打順は続きから");
            Assert.That(game.OrderOf(0), Is.EqualTo((visitorOrder + 1) % TeamData.Batters), "3 アウト目の打者の次から");
        }

        [Test]
        public void BottomEndsTheInning()
        {
            var game = TestKit.Game(2);
            game.Situate(1, HalfInning.Bottom, 2, Bases.Empty);
            game.ResolvePlate(PlateResult.Strikeout);
            Finish(game, BallPhase.PitchSelect);
            Assert.That(game.Inning, Is.EqualTo(2));
            Assert.That(game.Half, Is.EqualTo(HalfInning.Top));
        }

        [Test]
        public void HomeLeadingAfterTheLastTopSkipsTheBottom()
        {
            var game = TestKit.Game(3);
            game.Situate(2, HalfInning.Top, 2, Bases.Empty, visitorRuns: 1, homeRuns: 2);
            game.ResolvePlate(PlateResult.FlyOut);
            Finish(game, BallPhase.GameOver);
            Assert.That(game.Winner, Is.EqualTo(GameWinner.Home));
            Assert.That(game.Half, Is.EqualTo(HalfInning.Top));
        }

        [Test]
        public void VisitorsLeadingAfterTheLastTopPlayTheBottom()
        {
            var game = TestKit.Game(4);
            game.Situate(2, HalfInning.Top, 2, Bases.Empty, visitorRuns: 2, homeRuns: 1);
            game.ResolvePlate(PlateResult.FlyOut);
            Finish(game, BallPhase.PitchSelect);
            Assert.That(game.Half, Is.EqualTo(HalfInning.Bottom));
            Assert.That(game.IsFinished, Is.False);
        }

        [TestCase(1, 1, GameWinner.Draw)]
        [TestCase(2, 1, GameWinner.Visitors)]
        public void LastBottomEndsTheGame(int visitors, int home, GameWinner winner)
        {
            var game = TestKit.Game(5);
            game.Situate(2, HalfInning.Bottom, 2, Bases.Empty, visitorRuns: visitors, homeRuns: home);
            game.ResolvePlate(PlateResult.GroundOut);
            Finish(game, BallPhase.GameOver);
            Assert.That(game.Winner, Is.EqualTo(winner));
            Assert.That(game.Inning, Is.EqualTo(2), "延長しない");
        }

        [Test]
        public void EveryHalfInningEndsWithExactlyThreeOutsExceptAWalkOff()
        {
            var halves = 0;
            for (var seed = 1; seed <= 40; seed++)
            {
                var game = TestKit.Game(seed);
                var outsAtEnd = new List<int>();
                TestKit.PlayOut(game, seed, g =>
                {
                    Assert.That(g.Outs, Is.InRange(0, 3));
                    foreach (var e in g.Events)
                    {
                        if (e.Kind == GameEventKind.HalfEnded) { outsAtEnd.Add(g.Outs); }
                    }
                });
                foreach (var outs in outsAtEnd) { Assert.That(outs, Is.EqualTo(3)); }
                halves += outsAtEnd.Count;

                // 試合は 3 回で終わり、最後の半イニングは 3 アウトかサヨナラ（裏で後攻が勝ち越し）
                Assert.That(game.Inning, Is.EqualTo(2));
                Assert.That(game.Outs == 3 || (game.Half == HalfInning.Bottom && game.Winner == GameWinner.Home), Is.True, $"シード {seed}");
                var expected = game.Runs(0) > game.Runs(1) ? GameWinner.Visitors : game.Runs(1) > game.Runs(0) ? GameWinner.Home : GameWinner.Draw;
                Assert.That(game.Winner, Is.EqualTo(expected));
            }

            Assert.That(halves, Is.GreaterThan(40 * 4));
        }

        /// <summary>その状態に入るまで Tick を進める（待ちの上限は設定の和より十分大きい）。</summary>
        internal static void Finish(BallGame game, BallPhase phase)
        {
            for (var i = 0; i < 10_000; i++)
            {
                if (game.Phase == phase) { return; }
                game.Step();
            }

            throw new InvalidOperationException($"{phase} に着きません（今 {game.Phase}）。");
        }
    }
}
