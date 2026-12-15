using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>題材固有テスト 3：壁へのめり込みを防ぐ（姿勢の補正）。</summary>
    public sealed class PostureTests
    {
        private static readonly string[] _lockFloor =
        {
            "G#########",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#S.......#",
            "#xxxxxxxx#",
        };

        [Test]
        public void RandomPlayNeverOverlapsSolid()
        {
            var turns = 0;
            for (uint seed = 1; seed <= 150; seed++)
            {
                var rng = new Lab.Rng(seed);
                var room = Lab.Room(Lab.RandomMap(rng, 10));
                var run = new GravityRun(room, new GravityConfig());
                for (var t = 0; t < 600; t++)
                {
                    run.Tick(Lab.RandomInput(rng));
                    if (run.Status == RunStatus.Cleared) { break; }
                    var body = run.Player.Body;
                    Assert.That(Lab.Overlaps(room, body), Is.False, $"シード {seed} の {t} Tick");
                    var (w, h) = GravityFrame.BodySize(run.Player.Gravity, Player.Width, Player.Height);
                    Assert.That(body.Width == w && body.Height == h, Is.True);
                }

                turns += run.Turns;
            }

            Assert.That(turns, Is.GreaterThan(150), "乱択の通しで実際に何度も切り替えた");
        }

        [Test]
        public void EveryStandingSpotTurnsWithoutOverlap()
        {
            var config = new GravityConfig();
            var turnedTotal = 0;
            for (uint seed = 1; seed <= 40; seed++)
            {
                var room = Lab.Room(Lab.RandomMap(new Lab.Rng(seed), 10));
                for (var row = 0; row < room.Size; row++)
                {
                    for (var col = 0; col < room.Size; col++)
                    {
                        if (room.IsSolid(col, row)) { continue; }
                        for (var g = 0; g < 4; g++)
                        {
                            var gravity = (Gravity)g;
                            foreach (var offset in new[] { 0, -3 * Units.Pixel, 3 * Units.Pixel })
                            {
                                var placed = GravityFrame.PlaceInTile(gravity, col, row, Player.Width, Player.Height);
                                var (ox, oy) = GravityFrame.ToWorld(gravity, offset, 0);
                                var box = placed.Offset(ox, oy);
                                if (Lab.Overlaps(room, box) || !Player.IsGrounded(room, box, gravity)) { continue; }
                                foreach (var turn in new[] { Turn.Up, Turn.Left, Turn.Right })
                                {
                                    var player = new Player(gravity, box, config.TurnTicks);
                                    var (_, outcome) = player.Step(room, config, new PlayerInput(0, false, false, turn));
                                    Assert.That(Lab.Overlaps(room, player.Body), Is.False, $"シード {seed} ({col}, {row}) {gravity} {turn}");
                                    if (outcome == TurnOutcome.Turned) { turnedTotal++; }
                                    else { Assert.That(player.Gravity, Is.EqualTo(gravity)); }
                                }
                            }
                        }
                    }
                }
            }

            Assert.That(turnedTotal, Is.GreaterThan(1000), "実際に多くの切り替えを確かめた");
        }

        [Test]
        public void TurningAgainstAWallPushesOutByExactlyTheNudge()
        {
            var nudge = (Player.Height - Player.Width) / 2;
            var ok = TurnRightAtRightWall(nudge);
            Assert.That(ok.Player.Gravity, Is.EqualTo(Gravity.Right));
            Assert.That(ok.Player.Body.Right, Is.EqualTo(9 * Units.Tile), "新しい床（右の壁）にちょうど接する");
            Assert.That(ok.Player.Grounded, Is.True);

            var cramped = TurnRightAtRightWall(nudge - 1);
            Assert.That(cramped.Player.Gravity, Is.EqualTo(Gravity.Down));
            Assert.That(cramped.LastRefusal, Is.EqualTo(TurnOutcome.Cramped));
            Assert.That(Lab.Overlaps(cramped.Room, cramped.Player.Body), Is.False);
        }

        [Test]
        public void ZeroNudgeRefusesWhenTheRotatedBodyWouldOverlap()
        {
            var run = TurnRightAtRightWall(0);
            Assert.That(run.LastRefusal, Is.EqualTo(TurnOutcome.Cramped));
            Assert.That(run.Turns, Is.Zero);
        }

        [Test]
        public void LockFloorRefusesTurning()
        {
            var run = Lab.Run(_lockFloor);
            Lab.Settle(run);
            var before = run.Player.Body;
            run.Tick(Lab.Turn(Turn.Up));
            Assert.That(run.LastRefusal, Is.EqualTo(TurnOutcome.Locked));
            Assert.That(run.Player.Gravity, Is.EqualTo(Gravity.Down));
            Assert.That(run.Player.Body, Is.EqualTo(before));
        }

        [Test]
        public void FastFallDoesNotTunnelThroughThinWalls()
        {
            var config = new GravityConfig { Fall = GravityConfig.MaxSpeed, MaxFallSpeed = GravityConfig.MaxSpeed, JumpSpeed = GravityConfig.MaxSpeed };
            var map = new[]
            {
                "##########",
                "#S.......#",
                "#........#",
                "#........#",
                "#........#",
                "#........#",
                "#........#",
                "#........#",
                "#.......G#",
                "##########",
            };
            for (var k = 0; k < 4; k++)
            {
                var run = Lab.Run(map, GravityFrame.Rotate(Gravity.Down, k), config);
                for (var t = 0; t < 120; t++)
                {
                    run.Tick(PlayerInput.None);
                    Assert.That(Lab.Overlaps(run.Room, run.Player.Body), Is.False);
                    Assert.That(run.Status, Is.EqualTo(RunStatus.Playing));
                }

                Assert.That(run.Player.Grounded, Is.True);
                map = Lab.RotateMap(map);
            }
        }

        /// <summary>床を右へ歩いて右の壁に着き、画面の右（世界の右）へ切り替える。</summary>
        private static GravityRun TurnRightAtRightWall(int nudge)
        {
            var map = new[]
            {
                "G#########",
                "#........#",
                "#........#",
                "#........#",
                "#........#",
                "#........#",
                "#........#",
                "#........#",
                "#S.......#",
                "##########",
            };
            var run = Lab.Run(map, Gravity.Down, new GravityConfig { PostureNudge = nudge });
            Lab.Settle(run);
            for (var i = 0; i < 300 && run.Player.Body.Right < 9 * Units.Tile; i++) { run.Tick(new PlayerInput(1, false)); }
            Lab.Hold(run, PlayerInput.None, 20);
            Assert.That(run.Player.Body.Right, Is.EqualTo(9 * Units.Tile));
            run.Tick(Lab.Turn(Turn.Right));
            return run;
        }
    }
}
