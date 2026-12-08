using System;
using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>試合の共通テスト：全ての状態での拒否、終わった後、再現性、カーソル、設定の検証、通しの不変条件。</summary>
    public sealed class GameTests
    {
        private static readonly uint[] _fixedHashes = { 206590296u, 1789149231u, 139634619u };

        [Test]
        public void RefusalsChangeNothingInEveryPhase()
        {
            var seen = new HashSet<BallPhase>();
            for (var seed = 1; seed <= 6 && seen.Count < 7; seed++)
            {
                var game = TestKit.Game(seed);
                TestKit.PlayOut(game, seed, g =>
                {
                    if (g.IsFinished || (!seen.Add(g.Phase) && g.PhaseTick % 7 != 3)) { return; }
                    AssertRefusalsChangeNothing(g);
                });
            }

            Assert.That(seen, Is.SupersetOf(new[] { BallPhase.PitchSelect, BallPhase.Windup, BallPhase.InFlight, BallPhase.PitchResult, BallPhase.InPlay, BallPhase.PlateResult, BallPhase.Change }));
        }

        [Test]
        public void FinishedGameRefusesEveryCommandAndClearsEvents()
        {
            var game = TestKit.Game(9);
            TestKit.PlayOut(game, 9);
            Assert.That(game.IsFinished, Is.True);
            Assert.That(game.Winner, Is.Not.EqualTo(GameWinner.None));
            var hash = game.Hash();
            Assert.That(game.StartPitch(PitchKind.Straight, new Course(0, 0)), Is.EqualTo(Refusal.Finished));
            Assert.That(game.Release(), Is.EqualTo(Refusal.Finished));
            Assert.That(game.Swing(), Is.EqualTo(Refusal.Finished));
            Assert.That(game.Steer(1, 0), Is.EqualTo(Refusal.Finished));
            Assert.That(game.Aim(FieldLayout.ZoneCenter), Is.EqualTo(Refusal.Finished));
            Assert.That(game.Hash(), Is.EqualTo(hash));
            game.Step();
            Assert.That(game.Events, Is.Empty, "終わった後の Tick でも出来事を消す（047）");
            Assert.That(game.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void SwingTwiceAndSwingBeforeThePitchAreRefused()
        {
            var game = TestKit.Game(1);
            Assert.That(game.Swing(), Is.EqualTo(Refusal.WrongPhase), "投げる前");
            Assert.That(game.StartPitch(PitchKind.Straight, new Course(0, 0)), Is.EqualTo(Refusal.Ok));
            Assert.That(game.Swing(), Is.EqualTo(Refusal.WrongPhase), "ワインドアップ中");
            Assert.That(game.Release(), Is.EqualTo(Refusal.Ok));
            Assert.That(game.Release(), Is.EqualTo(Refusal.WrongPhase), "二度目のリリース");
            Assert.That(game.Swing(), Is.EqualTo(Refusal.Ok));
            var hash = game.Hash();
            Assert.That(game.Swing(), Is.EqualTo(Refusal.AlreadySwung));
            Assert.That(game.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void OutOfRangeValuesAreRefused()
        {
            var game = TestKit.Game(1);
            var hash = game.Hash();
            Assert.That(game.StartPitch((PitchKind)3, new Course(0, 0)), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.StartPitch((PitchKind)(-1), new Course(0, 0)), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.StartPitch(PitchKind.Curve, new Course(3, 0)), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.StartPitch(PitchKind.Curve, new Course(0, -3)), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.Steer(2, 0), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.Steer(0, -2), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.Aim(new Vec2i(FieldLayout.CursorMaxX + 1, 800)), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.Aim(new Vec2i(0, FieldLayout.CursorMinY - 1)), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void CursorMovesUntilTheSwingAndStaysInBounds()
        {
            var game = TestKit.Game(1);
            var speed = game.Config.CursorSpeed;
            game.Steer(1, 1);
            game.Step();
            var step = speed * BallGame.DiagonalNumerator / BallGame.DiagonalDenominator;
            Assert.That(game.Cursor, Is.EqualTo(FieldLayout.ZoneCenter + new Vec2i(step, step)), "斜めは各軸 181/256 倍");
            for (var i = 0; i < 200; i++) { game.Step(); }
            Assert.That(game.Cursor, Is.EqualTo(new Vec2i(FieldLayout.CursorMaxX, FieldLayout.CursorMaxY)));

            game.StartPitch(PitchKind.Slow, new Course(0, 0));
            game.Release();
            game.Steer(-1, 0);
            game.Step();
            game.Swing();
            var locked = game.Cursor;
            Assert.That(game.Steer(1, 0), Is.EqualTo(Refusal.Ok), "向きは持つ");
            game.Step();
            Assert.That(game.Cursor, Is.EqualTo(locked), "スイングの後は動かない");
        }

        /// <summary>斜めの矢印でも、動き始めてから n Tick で動いた長さは CPU の狙いと同じ上限（n × 速さ）以下で、長く動かすと速さの 99% 以上で進む。速さ 1 でも止まらない。</summary>
        [TestCase(22)]
        [TestCase(1)]
        [TestCase(7)]
        public void DiagonalSteerIsNoFasterThanTheAim(int speed)
        {
            var config = new BallConfig { CursorSpeed = speed };
            var human = TestKit.Game(1, config);
            var cpu = TestKit.Game(1, config);
            human.Steer(1, -1);
            cpu.Aim(new Vec2i(FieldLayout.CursorMaxX, FieldLayout.CursorMinY));
            const int Ticks = 12;
            for (var i = 0; i < Ticks; i++)
            {
                foreach (var game in new[] { human, cpu })
                {
                    game.Step();
                    var dx = (long)game.Cursor.X - FieldLayout.ZoneCenter.X;
                    var dy = (long)game.Cursor.Y - FieldLayout.ZoneCenter.Y;
                    var limit = (long)speed * (i + 1);
                    Assert.That((dx * dx) + (dy * dy), Is.LessThanOrEqualTo(limit * limit), $"{i + 1} Tick で動いた長さ");
                }
            }

            static double Moved(BallGame g) => System.Math.Sqrt(System.Math.Pow(g.Cursor.X - FieldLayout.ZoneCenter.X, 2) + System.Math.Pow(g.Cursor.Y - FieldLayout.ZoneCenter.Y, 2));
            Assert.That(Moved(human), Is.GreaterThanOrEqualTo((speed * Ticks * 0.99) - 2), "人の斜めは速さどおりに進む（端数を持ち越す）");
            Assert.That(Moved(human), Is.LessThanOrEqualTo(speed * Ticks));
            Assert.That(Moved(cpu), Is.LessThanOrEqualTo(speed * Ticks));
        }

        [Test]
        public void AimMovesAtTheSameSpeedAndStops()
        {
            var game = TestKit.Game(1);
            var target = FieldLayout.ZoneCenter + new Vec2i(game.Config.CursorSpeed * 3, 0);
            game.Aim(target);
            for (var i = 0; i < 2; i++) { game.Step(); }
            Assert.That(game.Cursor, Is.Not.EqualTo(target));
            game.Step();
            Assert.That(game.Cursor, Is.EqualTo(target));
            game.Step();
            Assert.That(game.Cursor, Is.EqualTo(target));
        }

        [Test]
        public void WindupReleasesItselfAtTheLimit()
        {
            var game = TestKit.Game(1);
            game.StartPitch(PitchKind.Straight, new Course(0, 0));
            for (var i = 0; i < game.Config.WindupLimitTicks - 1; i++) { game.Step(); }
            Assert.That(game.Phase, Is.EqualTo(BallPhase.Windup));
            game.Step();
            Assert.That(game.Phase, Is.EqualTo(BallPhase.InFlight));
            Assert.That(game.Events[0].Kind, Is.EqualTo(GameEventKind.Released));
            Assert.That(game.Events[0].Extra, Is.EqualTo(game.Config.MaxScatter), "ずれ最大");
        }

        [Test]
        public void SameSeedAndInputsReplayTheSameGame()
        {
            for (var seed = 1; seed <= 3; seed++)
            {
                var a = TestKit.Game(seed);
                var b = TestKit.Game(seed);
                var hashesA = new List<uint>();
                var hashesB = new List<uint>();
                TestKit.PlayOut(a, seed, g => hashesA.Add(g.Hash()));
                TestKit.PlayOut(b, seed, g => hashesB.Add(g.Hash()));
                Assert.That(hashesB, Is.EqualTo(hashesA));
                TestContext.WriteLine($"シード {seed}：{a.Hash()}u");
                Assert.That(a.Hash(), Is.EqualTo(_fixedHashes[seed - 1]), "整数だけの規則なので .NET と Mono で同じ値（013）");
            }
        }

        [Test]
        public void SeedChangesTheScatter()
        {
            var scatters = new HashSet<Vec2i>();
            for (var seed = 1; seed <= 20; seed++)
            {
                var game = TestKit.Game(seed);
                game.StartPitch(PitchKind.Straight, new Course(0, 0));
                game.Release();
                scatters.Add(game.Flight!.Value.Scatter);
            }

            Assert.That(scatters.Count, Is.GreaterThan(10));
        }

        [Test]
        public void InvariantsHoldOnEveryTickOfManyGames()
        {
            for (var seed = 100; seed < 130; seed++)
            {
                var game = TestKit.Game(seed);
                TestKit.PlayOut(game, seed, g =>
                {
                    Assert.That(g.Balls, Is.InRange(0, BallGame.Balls4));
                    Assert.That(g.Strikes, Is.InRange(0, BallGame.Strikes3));
                    Assert.That(g.Outs, Is.InRange(0, BallGame.Outs3));
                    var ids = new HashSet<int>();
                    for (var b = 1; b <= 3; b++)
                    {
                        if (g.Bases.Occupied(b)) { Assert.That(ids.Add(g.Bases[b].Id), Is.True, "同じ走者が 2 つの塁に"); }
                    }

                    Assert.That(g.Cursor.X, Is.InRange(FieldLayout.CursorMinX, FieldLayout.CursorMaxX));
                    Assert.That(g.Cursor.Y, Is.InRange(FieldLayout.CursorMinY, FieldLayout.CursorMaxY));
                });
            }
        }

        [Test]
        public void ConfigValidationRejectsBadValues()
        {
            Assert.DoesNotThrow(() => new BallConfig().Validate());
            Reject(c => c.Innings = 0);
            Reject(c => c.Innings = BallConfig.MaxInnings + 1);
            Reject(c => c.ExitSpeedPerPower = int.MaxValue);
            Reject(c => c.ExitSpeedBase = c.ExitSpeedMin - 1);
            Reject(c => c.RunSpeedPerSpeed = BallConfig.MaxSpeed);
            Reject(c => c.GaugeRiseTicks = 0);
            Reject(c => c.TimingWindow = -1);
            Reject(c => c.CursorSpeed = 0);
            var edge = new BallConfig { ExitSpeedPerPower = 0, ExitSpeedBase = BallConfig.MaxSpeed };
            Assert.DoesNotThrow(() => edge.Validate(), "上限ちょうど");
            Assert.Throws<ArgumentException>(() => BallGame.Create(new BallConfig { Innings = 0 }, StandardTeams.Visitors(), StandardTeams.Home(), 1));
        }

        [Test]
        public void TeamDataIsValidated()
        {
            var ok = new BatterData("A", 5, 5, 5);
            Assert.Throws<ArgumentException>(() => _ = new TeamData("T", 5, ok, ok));
            Assert.Throws<ArgumentException>(() => _ = new TeamData("T", 5, ok, ok, new BatterData("B", 11, 5, 5)));
            Assert.Throws<ArgumentException>(() => _ = new TeamData("T", 0, ok, ok, ok));
            Assert.Throws<ArgumentException>(() => _ = new TeamData("", 5, ok, ok, ok));
        }

        private static void Reject(Action<BallConfig> change)
        {
            var config = new BallConfig();
            change(config);
            Assert.Throws<ArgumentException>(() => config.Validate());
        }

        private static void AssertRefusalsChangeNothing(BallGame game)
        {
            var hash = game.Hash();
            var events = new List<GameEvent>(game.Events);
            if (game.Phase != BallPhase.PitchSelect) { Assert.That(game.StartPitch(PitchKind.Straight, new Course(0, 0)), Is.EqualTo(Refusal.WrongPhase)); }
            if (game.Phase != BallPhase.Windup) { Assert.That(game.Release(), Is.EqualTo(Refusal.WrongPhase)); }
            if (game.Phase != BallPhase.InFlight) { Assert.That(game.Swing(), Is.EqualTo(Refusal.WrongPhase)); }
            else if (game.SwingTick >= 0) { Assert.That(game.Swing(), Is.EqualTo(Refusal.AlreadySwung)); }
            Assert.That(game.Steer(5, 0), Is.EqualTo(Refusal.OutOfRange));
            Assert.That(game.Hash(), Is.EqualTo(hash), game.Phase.ToString());
            Assert.That(game.Events, Is.EqualTo(events));
        }
    }
}
