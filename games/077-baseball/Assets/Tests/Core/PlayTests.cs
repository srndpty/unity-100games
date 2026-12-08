using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>打球と守備の規則：本塁打・ファウル・捕球・ゴロアウト・安打、軌跡の性質。</summary>
    public sealed class PlayTests
    {
        private static readonly BallConfig _config = new();

        [Test]
        public void HighHardFlyClearsTheFence()
        {
            var ball = BattedBall.Fly(_config, 640, 30, 0);
            Assert.That(ball.HomeRun, Is.True);
            var play = PlayOutcome.Resolve(_config, ball, TestKit.Bases(0b111), TestKit.R(99));
            Assert.That(play.Kind, Is.EqualTo(PlayKind.HomeRun));
            Assert.That(play.Advance!.Value.Scorers.Count, Is.EqualTo(4));
        }

        [Test]
        public void OutsideTheLinesIsFoul()
        {
            var ball = BattedBall.Fly(_config, 500, 20, 50);
            Assert.That(ball.Fair, Is.False);
            var play = PlayOutcome.Resolve(_config, ball, Bases.Empty, TestKit.R(99));
            Assert.That(play.Kind, Is.EqualTo(PlayKind.Foul));
            Assert.That(play.Result, Is.Null);
            Assert.That(play.EndTick, Is.LessThanOrEqualTo(_config.FoulShowTicks + 1));
            Assert.That(FieldLayout.IsFair(new Vec2i(100, 100)), Is.True, "ちょうど線上はフェア");
            Assert.That(FieldLayout.IsFair(new Vec2i(101, 100)), Is.False);
        }

        [Test]
        public void PopUpIsCaught()
        {
            var play = PlayOutcome.Resolve(_config, BattedBall.Fly(_config, 330, 55, 0), TestKit.Bases(0b001), TestKit.R(99));
            Assert.That(play.Kind, Is.EqualTo(PlayKind.Caught));
            Assert.That(play.Result, Is.EqualTo(PlateResult.FlyOut));
            Assert.That(play.Ball.Airborne(play.FieldTick), Is.True);
            Assert.That(play.Ball.HeightAt(play.FieldTick), Is.LessThanOrEqualTo(_config.CatchHeight));
            Assert.That(play.Advance!.Value.After, Is.EqualTo(TestKit.Bases(0b001)), "走者は動かない");
        }

        [Test]
        public void GrounderToTheShortstopIsThrownOut()
        {
            var play = PlayOutcome.Resolve(_config, BattedBall.Fly(_config, 330, -15, -12), Bases.Empty, TestKit.R(99, 5));
            Assert.That(play.Ball.Kind, Is.EqualTo(BattedKind.Grounder));
            Assert.That(play.Kind, Is.EqualTo(PlayKind.GroundOut));
            Assert.That(FieldLayout.IsInfielder(play.Fielder!.Value), Is.True);
            Assert.That(play.ThrowBase, Is.EqualTo(1));
            Assert.That(play.ThrowArrive, Is.LessThan(_config.BatterStartTicks + PlayOutcome.TicksPerBase(_config, 5)));
        }

        [Test]
        public void SlowRollerBeatsTheThrowWithAFastBatter()
        {
            // 弱いゴロは野手が着くのが遅く、足の速い打者が先に一塁に着く。
            var play = PlayOutcome.Resolve(_config, BattedBall.Fly(_config, 120, -20, 30), Bases.Empty, TestKit.R(99, 10));
            Assert.That(play.Kind, Is.EqualTo(PlayKind.InfieldHit));
            Assert.That(play.Result, Is.EqualTo(PlateResult.InfieldHit));
        }

        [Test]
        public void LinerDroppingInFrontOfTheOutfieldIsAHit()
        {
            var play = PlayOutcome.Resolve(_config, BattedBall.Fly(_config, 480, 14, -22), TestKit.Bases(0b010), TestKit.R(99));
            Assert.That(play.Kind, Is.EqualTo(PlayKind.Hit));
            Assert.That(play.Result, Is.EqualTo(PlateResult.OneBaseHit).Or.EqualTo(PlateResult.TwoBaseHit).Or.EqualTo(PlateResult.ThreeBaseHit));
            Assert.That(play.Advance!.Value.Finals[2], Is.GreaterThanOrEqualTo(3), "走者は少なくとも打者の塁打数だけ進む");
        }

        [Test]
        public void BallDownTheLineGoesForExtraBases()
        {
            var play = PlayOutcome.Resolve(_config, BattedBall.Fly(_config, 550, 15, -44), Bases.Empty, TestKit.R(99, 8));
            Assert.That(play.Kind, Is.EqualTo(PlayKind.Hit));
            Assert.That(play.Result, Is.EqualTo(PlateResult.TwoBaseHit).Or.EqualTo(PlateResult.ThreeBaseHit));
        }

        [Test]
        public void GroundingTickCountsAsLanding()
        {
            // 高さがちょうど 0 になる Tick も着地（024）：下向きに打った球は 1 Tick 目に着く。
            var ball = BattedBall.Fly(_config, 1000, -80, 0);
            Assert.That(ball.LandTick, Is.EqualTo(1));
            Assert.That(ball.HeightAt(1), Is.Zero);
        }

        [Test]
        public void RunnersMoveAlongTheBasePaths()
        {
            var move = new RunnerMove(TestKit.R(1), 1, 3, 0, 100, -1);
            Assert.That(move.At(0), Is.EqualTo(FieldLayout.FirstBase));
            Assert.That(move.At(100), Is.EqualTo(FieldLayout.SecondBase));
            Assert.That(move.At(150), Is.EqualTo(new Vec2i(-FieldLayout.BaseDiagonal / 2, (3 * FieldLayout.BaseDiagonal) / 2)));
            Assert.That(move.At(500), Is.EqualTo(FieldLayout.ThirdBase), "着いたら止まる");
            Assert.That(move.Arrive, Is.EqualTo(200));
        }
    }
}
