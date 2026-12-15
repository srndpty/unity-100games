using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>題材固有テスト 1：重力を変えた直後も速度の扱いが明示されている。</summary>
    public sealed class TurnTests
    {
        /// <summary>一辺 12 の部屋の真ん中の床に S。どの重力で始めても、落ちた先の面の中央に立てる。</summary>
        private static readonly string[] _middle =
        {
            "G###########",
            "#..........#",
            "#..........#",
            "#..........#",
            "#..........#",
            "#..........#",
            "#....S.....#",
            "#..........#",
            "#..........#",
            "#..........#",
            "#..........#",
            "############",
        };

        private static GravityRun Standing(Gravity gravity)
        {
            var run = Lab.Run(_middle, gravity);
            Lab.Settle(run);
            Assert.That(run.Player.Grounded, Is.True);
            return run;
        }

        [Test]
        public void TurningDropsAllVelocityForEveryPair()
        {
            var config = new GravityConfig();
            for (var g = 0; g < GravityFrame.Count; g++)
            {
                foreach (var turn in new[] { Turn.Up, Turn.Left, Turn.Right })
                {
                    var from = (Gravity)g;
                    var run = Standing(from);
                    Lab.Hold(run, new PlayerInput(1, false), 6);
                    Assert.That(run.Player.VelocityRight, Is.Not.Zero, $"{from} は走っている");
                    run.TakeEvents();

                    run.Tick(new PlayerInput(1, true, true, turn));

                    var player = run.Player;
                    var to = GravityFrame.Apply(from, turn);
                    Assert.That(player.Gravity, Is.EqualTo(to));
                    Assert.That(player.PreviousGravity, Is.EqualTo(from));
                    Assert.That(player.VelocityRight, Is.Zero, $"{from} → {to}");
                    Assert.That(player.VelocityUp, Is.Zero, $"{from} → {to}");
                    Assert.That(player.SinceTurn, Is.Zero);
                    Assert.That(run.Turns, Is.EqualTo(1));
                    Assert.That(run.TakeEvents() & (RunEvents.Turned | RunEvents.Jumped), Is.EqualTo(RunEvents.Turned));

                    // 切り替えた Tick は動かない（回しただけの箱。真ん中なので押し出しもない）。
                    var turned = player.Body;
                    Assert.That(player.LastMotion.Start, Is.EqualTo(turned));
                    Assert.That(player.LastMotion.End, Is.EqualTo(turned));

                    // 回転の途中（TurnTicks の間）は、横・ジャンプ・切り替えを押しても動かない。
                    for (var t = 1; t <= config.TurnTicks; t++)
                    {
                        run.Tick(new PlayerInput(1, true, true, Turn.Up));
                        Assert.That(player.Body, Is.EqualTo(turned), $"{from} → {to}：回転の {t} Tick 目");
                        Assert.That((player.VelocityRight, player.VelocityUp, player.SinceTurn), Is.EqualTo((0, 0, t)));
                        Assert.That((player.Gravity, player.PreviousGravity), Is.EqualTo((to, from)), "回転の途中の切り替えは断る（カメラの回転の始めも変わらない）");
                        Assert.That(run.LastRefusal, Is.EqualTo(TurnOutcome.Turning));
                        Assert.That(run.TakeEvents() & (RunEvents.Jumped | RunEvents.Turned | RunEvents.TurnRefused), Is.EqualTo(RunEvents.TurnRefused));
                    }

                    // 回り終えた次の Tick から新しい重力で落ち始める（横は押していないので 0 のまま）。押したままのジャンプでは跳ばない。
                    run.Tick(new PlayerInput(0, true));
                    Assert.That(player.VelocityUp, Is.EqualTo(-config.Fall));
                    Assert.That(player.VelocityRight, Is.Zero);
                    var (dx, dy) = GravityFrame.ToWorld(to, 0, -config.Fall);
                    Assert.That(player.Body, Is.EqualTo(turned.Offset(dx, dy)), $"{from} → {to}");
                    Assert.That(run.TakeEvents() & RunEvents.Jumped, Is.EqualTo(RunEvents.None));
                }
            }
        }

        [Test]
        public void TurningInTheAirIsRefusedAndKeepsMotion()
        {
            var run = Standing(Gravity.Down);
            run.Tick(new PlayerInput(1, true, true));
            Assert.That(run.Player.Grounded, Is.False);
            var up = run.Player.VelocityUp;
            run.TakeEvents();

            run.Tick(new PlayerInput(1, true, false, Turn.Up));

            Assert.That(run.Player.Gravity, Is.EqualTo(Gravity.Down));
            Assert.That(run.LastRefusal, Is.EqualTo(TurnOutcome.Airborne));
            Assert.That(run.TakeEvents() & RunEvents.TurnRefused, Is.EqualTo(RunEvents.TurnRefused));
            Assert.That(run.Turns, Is.Zero);
            Assert.That(run.Player.VelocityUp, Is.EqualTo(up - new GravityConfig().Fall), "拒否した Tick は普通に動く");
        }

        [Test]
        public void TurnedGravityIsRelativeToTheScreen()
        {
            // 画面の右へ → 左 → 上 を順に。重力は 下 → 右 → 下 → 上 と回る。
            var run = Standing(Gravity.Down);
            run.Tick(Lab.Turn(Turn.Right));
            Assert.That(run.Player.Gravity, Is.EqualTo(Gravity.Right));
            Lab.Settle(run);
            run.Tick(Lab.Turn(Turn.Left));
            Assert.That(run.Player.Gravity, Is.EqualTo(Gravity.Down));
            Lab.Settle(run);
            run.Tick(Lab.Turn(Turn.Up));
            Assert.That(run.Player.Gravity, Is.EqualTo(Gravity.Up));
        }

        [Test]
        public void ScreenTurnTableCoversAllGravities()
        {
            var expected = new[,]
            {
                // 画面の上・左・右
                { Gravity.Up, Gravity.Left, Gravity.Right },   // 下
                { Gravity.Left, Gravity.Down, Gravity.Up },    // 右
                { Gravity.Down, Gravity.Right, Gravity.Left }, // 上
                { Gravity.Right, Gravity.Up, Gravity.Down },   // 左
            };
            for (var g = 0; g < 4; g++)
            {
                var gravity = (Gravity)g;
                Assert.That(GravityFrame.Apply(gravity, Turn.None), Is.EqualTo(gravity));
                Assert.That(GravityFrame.Apply(gravity, Turn.Up), Is.EqualTo(expected[g, 0]));
                Assert.That(GravityFrame.Apply(gravity, Turn.Left), Is.EqualTo(expected[g, 1]));
                Assert.That(GravityFrame.Apply(gravity, Turn.Right), Is.EqualTo(expected[g, 2]));

                // 画面の左右は、カメラを回した後の画面の左右（世界の単位ベクトルで確かめる）。
                Assert.That(GravityFrame.Down(GravityFrame.Apply(gravity, Turn.Right)), Is.EqualTo(GravityFrame.Right(gravity)));
                Assert.That(GravityFrame.Down(GravityFrame.Apply(gravity, Turn.Up)), Is.EqualTo(GravityFrame.Up(gravity)));
            }
        }

        [Test]
        public void FrameIsARotation()
        {
            for (var g = 0; g < 4; g++)
            {
                var gravity = (Gravity)g;
                var (rx, ry) = GravityFrame.Right(gravity);
                var (ux, uy) = GravityFrame.Up(gravity);
                Assert.That((rx * ux) + (ry * uy), Is.Zero);
                Assert.That((rx * uy) - (ry * ux), Is.EqualTo(1), "右手系（右 × 上 = +1）");
                Assert.That(GravityFrame.ToLocal(gravity, GravityFrame.ToWorld(gravity, 3, -5).X, GravityFrame.ToWorld(gravity, 3, -5).Y), Is.EqualTo((3, -5)));
                Assert.That(GravityFrame.CameraDegrees(gravity), Is.EqualTo(g * 90));
                Assert.That(GravityFrame.Down(GravityFrame.Rotate(gravity, 1)), Is.EqualTo(GravityFrame.Right(gravity)));
            }
        }

        [Test]
        public void PlaceInTileFollowsRotation()
        {
            const int size = 10 * Units.Tile;
            for (var g = 0; g < 4; g++)
            {
                var gravity = (Gravity)g;
                var box = GravityFrame.PlaceInTile(gravity, 2, 7, Player.Width, Player.Height);
                var turned = GravityFrame.PlaceInTile(GravityFrame.Rotate(gravity, 1), 10 - 1 - 7, 2, Player.Width, Player.Height);
                Assert.That(GravityFrame.RotateInSquare(box, size), Is.EqualTo(turned));
            }
        }
    }
}
