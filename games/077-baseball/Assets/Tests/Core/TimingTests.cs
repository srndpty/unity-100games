using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>投打のタイミング判定：スイングの窓と半径の境界、打球の向きと角度、ゲージ、投球の軌跡。三振・ゴロ・フライの違い。</summary>
    public sealed class TimingTests
    {
        private static readonly BatterData _batter = new("テスト", 5, 5, 5);

        private static readonly Vec2i _ball = new(0, 800);

        [Test]
        public void TimingWindowIsInclusive()
        {
            var config = new BallConfig();
            var w = config.TimingWindow;
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball, w).Hit, Is.True);
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball, -w).Hit, Is.True);
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball, w + 1).Hit, Is.False);
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball, -w - 1).Hit, Is.False);
        }

        [Test]
        public void CursorRadiusIsInclusive()
        {
            var config = new BallConfig();
            var r = config.CursorRadius(_batter.Meet);
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball + new Vec2i(r, 0), 0).Hit, Is.True);
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball + new Vec2i(r + 1, 0), 0).Hit, Is.False);
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball + new Vec2i(0, -r), 0).Hit, Is.True);
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball + new Vec2i(0, -r - 1), 0).Hit, Is.False);
        }

        [Test]
        public void MeetWidensTheCursor()
        {
            var config = new BallConfig();
            Assert.That(config.CursorRadius(9), Is.GreaterThan(config.CursorRadius(2)));
        }

        [Test]
        public void EarlyPullsAndLateGoesTheOtherWay()
        {
            var config = new BallConfig();
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball, -2).Spray, Is.LessThan(0), "早い ＝ 三塁側");
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball, 0).Spray, Is.Zero);
            Assert.That(SwingJudge.Judge(config, _batter, _ball, _ball, 2).Spray, Is.GreaterThan(0), "遅い ＝ 一塁側");
        }

        [Test]
        public void VerticalOffsetSeparatesGroundersLinersAndFlies()
        {
            var config = new BallConfig();
            var r = config.CursorRadius(_batter.Meet);
            var over = SwingJudge.Judge(config, _batter, _ball, _ball + new Vec2i(0, r * 2 / 3), 0);
            var center = SwingJudge.Judge(config, _batter, _ball, _ball, 0);
            var under = SwingJudge.Judge(config, _batter, _ball, _ball - new Vec2i(0, r * 2 / 3), 0);
            Assert.That(over.Kind, Is.EqualTo(BattedKind.Grounder), "球の上を叩く");
            Assert.That(center.Kind, Is.EqualTo(BattedKind.Liner), "芯");
            Assert.That(under.Kind, Is.EqualTo(BattedKind.Fly), "球の下を叩く");
            Assert.That(center.Quality, Is.EqualTo(1000));
            Assert.That(center.ExitSpeed, Is.EqualTo(config.ExitSpeedMax(_batter.Power)));
            Assert.That(over.ExitSpeed, Is.LessThan(center.ExitSpeed));
        }

        [Test]
        public void KindBoundaries()
        {
            Assert.That(SwingJudge.KindOf(SwingJudge.LinerFrom - 1), Is.EqualTo(BattedKind.Grounder));
            Assert.That(SwingJudge.KindOf(SwingJudge.LinerFrom), Is.EqualTo(BattedKind.Liner));
            Assert.That(SwingJudge.KindOf(SwingJudge.FlyFrom - 1), Is.EqualTo(BattedKind.Liner));
            Assert.That(SwingJudge.KindOf(SwingJudge.FlyFrom), Is.EqualTo(BattedKind.Fly));
        }

        [Test]
        public void GaugeRisesToTheTopAndFalls()
        {
            Assert.That(Gauge.Value(0, 24), Is.Zero);
            Assert.That(Gauge.Value(12, 24), Is.EqualTo(500));
            Assert.That(Gauge.Value(24, 24), Is.EqualTo(Gauge.Top));
            Assert.That(Gauge.Value(36, 24), Is.EqualTo(500));
            Assert.That(Gauge.Value(48, 24), Is.Zero);
            Assert.That(Gauge.Value(72, 24), Is.EqualTo(Gauge.Top));
            Assert.That(Gauge.ScatterRadius(Gauge.Top, 200), Is.Zero);
            Assert.That(Gauge.ScatterRadius(0, 200), Is.EqualTo(200));
            Assert.That(Gauge.ScatterRadius(-5, 200), Is.EqualTo(200), "範囲の外は切り詰める");
            Assert.That(Gauge.ScatterRadius(5000, 200), Is.Zero);
        }

        [Test]
        public void FlightStartsAtTheHandAndArrivesAtTheTarget()
        {
            var config = new BallConfig();
            foreach (var kind in new[] { PitchKind.Straight, PitchKind.Curve, PitchKind.Slow })
            {
                var flight = PitchFlight.Create(config, kind, new Course(1, -1), new Vec2i(30, -20));
                Assert.That(flight.At(0), Is.EqualTo((0, FieldLayout.PitcherDistance, FieldLayout.ReleaseHeight)));
                var end = flight.At(flight.Ticks);
                Assert.That(end.X, Is.EqualTo(167 + 30));
                Assert.That(end.Depth, Is.Zero);
                Assert.That(end.Height, Is.EqualTo(600 - 20));
            }

            var straight = PitchFlight.Create(config, PitchKind.Straight, new Course(0, 0), Vec2i.Zero);
            var curve = PitchFlight.Create(config, PitchKind.Curve, new Course(0, 0), Vec2i.Zero);
            Assert.That(straight.At(straight.Ticks / 2).X, Is.Zero);
            Assert.That(curve.At(curve.Ticks / 2).X, Is.Not.Zero, "カーブは途中でふくらむ");
            Assert.That(config.SlowTicks, Is.GreaterThan(config.StraightTicks), "遅い球は着くのが遅い");
        }

        [Test]
        public void ZoneEdgesAreStrikes()
        {
            Assert.That(FieldLayout.InZone(new Vec2i(FieldLayout.ZoneHalfWidth + FieldLayout.BallRadius, 800)), Is.True);
            Assert.That(FieldLayout.InZone(new Vec2i(FieldLayout.ZoneHalfWidth + FieldLayout.BallRadius + 1, 800)), Is.False);
            Assert.That(FieldLayout.InZone(new Vec2i(0, FieldLayout.ZoneTop + FieldLayout.BallRadius + 1)), Is.False);
            for (var c = -2; c <= 2; c++)
            {
                for (var r = -2; r <= 2; r++)
                {
                    var course = new Course(c, r);
                    Assert.That(FieldLayout.InZone(course.Target), Is.EqualTo(course.IsZone), course.ToString());
                }
            }
        }

        [Test]
        public void StrikeoutGrounderAndFlyDiffer()
        {
            // 三振：ゾーンを 3 球見逃す。打球は出ず、カウントだけでアウト。
            var game = TestKit.Game(1);
            for (var i = 0; i < 3; i++)
            {
                game.PitchAt(PitchKind.Straight, new Course(0, 0), FieldLayout.ZoneCenter, -1);
                if (i < 2) { InningTests.Finish(game, BallPhase.PitchSelect); }
            }

            Assert.That(game.Phase, Is.EqualTo(BallPhase.PlateResult));
            Assert.That(game.LastResult, Is.EqualTo(PlateResult.Strikeout));
            Assert.That(game.Play, Is.Null);

            // ゴロ：カーソルを球より上（半径の 2/3）に置いて芯の時機で打つ。地面を転がり、内野手が捕って一塁へ投げる。
            var grounder = Swing(2, 2);
            Assert.That(grounder.Ball.Kind, Is.EqualTo(BattedKind.Grounder));
            Assert.That(grounder.Kind, Is.EqualTo(PlayKind.GroundOut).Or.EqualTo(PlayKind.InfieldHit).Or.EqualTo(PlayKind.Hit));
            Assert.That(MaxHeight(grounder.Ball), Is.LessThanOrEqualTo(FieldLayout.ContactHeight), "上がらない");

            // フライ：カーソルを球より下（半径の 2/3）に置く。高く上がる。
            var fly = Swing(3, -2);
            Assert.That(fly.Ball.Kind, Is.EqualTo(BattedKind.Fly));
            Assert.That(MaxHeight(fly.Ball), Is.GreaterThan(5000));
        }

        [Test]
        public void SwingOutsideTheWindowIsASwingingStrike()
        {
            var game = TestKit.Game(1);
            var ticks = game.Config.StraightTicks;
            game.PitchAt(PitchKind.Straight, new Course(0, 0), new Vec2i(0, 800), ticks - game.Config.SwingDelay - game.Config.TimingWindow - 1);
            Assert.That(game.LastCall, Is.EqualTo(PitchCall.SwingingStrike));
            Assert.That(game.Strikes, Is.EqualTo(1));
            Assert.That(game.LastSwing!.Value.Timing, Is.EqualTo(-game.Config.TimingWindow - 1));
        }

        /// <summary>
        /// 遅い側の窓の端：公開の命令（StartPitch → Release → Aim → Swing → Step）で、当たりうる最後の Tick に振ると当たり（時機のずれ ＝ 窓）、
        /// その 1 Tick 後は空振りか受け付けない。窓・遅れが 0 の設定でも、ちょうどの時機に振れる（修正前は判定へ移った後で振れなかった）。
        /// </summary>
        [TestCase(4, 2)]
        [TestCase(4, 0)]
        [TestCase(0, 0)]
        [TestCase(0, 3)]
        public void TheLastLateTickOfTheWindowCanStillHit(int window, int delay)
        {
            var config = new BallConfig { TimingWindow = window, SwingDelay = delay };
            foreach (var late in new[] { 0, 1 })
            {
                var game = TestKit.Game(3, config);
                Assert.That(game.StartPitch(PitchKind.Straight, new Course(0, 0)), Is.EqualTo(Refusal.Ok));
                while (game.Phase == BallPhase.Windup && game.PhaseTick < config.GaugeRiseTicks) { game.Step(); }
                Assert.That(game.Release(), Is.EqualTo(Refusal.Ok));
                Assert.That(game.Phase, Is.EqualTo(BallPhase.InFlight));
                Assert.That(game.Aim(game.Flight!.Value.Arrival), Is.EqualTo(Refusal.Ok));
                var last = game.LastHittingSwingTick;
                Assert.That(last, Is.EqualTo(game.Flight.Value.Ticks + window - delay));
                while (game.Phase == BallPhase.InFlight && game.PhaseTick < last + late) { game.Step(); }
                if (late == 0)
                {
                    Assert.That(game.Phase, Is.EqualTo(BallPhase.InFlight), "最後の Tick はまだ振れる");
                    Assert.That(game.Swing(), Is.EqualTo(Refusal.Ok));
                    while (game.Phase == BallPhase.InFlight) { game.Step(); }
                    Assert.That(game.LastSwing!.Value.Hit, Is.True, "最後の Tick のスイングは当たる");
                    Assert.That(game.LastSwing.Value.Timing, Is.EqualTo(window));
                }
                else if (game.Phase == BallPhase.InFlight)
                {
                    Assert.That(game.Swing(), Is.EqualTo(Refusal.Ok));
                    while (game.Phase == BallPhase.InFlight) { game.Step(); }
                    Assert.That(game.LastSwing!.Value.Hit, Is.False, "1 Tick 遅いと空振り");
                    Assert.That(game.LastCall, Is.EqualTo(PitchCall.SwingingStrike));
                }
                else
                {
                    Assert.That(game.Swing(), Is.EqualTo(Refusal.WrongPhase), "判定の後は振れない");
                }
            }
        }

        /// <summary>真ん中のストレートを芯の時機で打つ。カーソルは球より半径の <paramref name="thirdsAbove"/>/3 だけ上。</summary>
        private static PlayOutcome Swing(int seed, int thirdsAbove)
        {
            var game = TestKit.Game(seed);
            var ticks = game.Config.StraightTicks;
            game.PitchAt(PitchKind.Straight, new Course(0, 0), new Vec2i(0, 800 + (game.CursorRadius * thirdsAbove / 3)), ticks - game.Config.SwingDelay);
            Assert.That(game.Phase, Is.EqualTo(BallPhase.InPlay));
            return game.Play!;
        }

        private static int MaxHeight(BattedBall ball)
        {
            var max = 0;
            for (var t = 0; t < ball.Length; t++) { max = System.Math.Max(max, ball.HeightAt(t)); }
            return max;
        }
    }
}
