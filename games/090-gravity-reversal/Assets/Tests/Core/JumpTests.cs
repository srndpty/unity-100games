using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>題材固有テスト 2：逆さに接地しているときのジャンプ判定。</summary>
    public sealed class JumpTests
    {
        /// <summary>床から天井まで 2 マス（体 14 px が跳ぶと頭を打つ）。</summary>
        private static readonly string[] _low =
        {
            "G#########",
            "##########",
            "##########",
            "##########",
            "##########",
            "##########",
            "#........#",
            "#S.......#",
            "##########",
            "##########",
        };

        /// <summary>左の段から右へ歩くと落ちる。</summary>
        private static readonly string[] _ledge =
        {
            "G#########",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#S.......#",
            "####.....#",
            "#........#",
            "#........#",
            "##########",
        };

        [Test]
        public void StandingOnTheCeilingJumpsDownward()
        {
            var run = Lab.Run(Lab.Box10, Gravity.Up);
            Lab.Settle(run);
            var player = run.Player;
            Assert.That(player.Grounded, Is.True);
            Assert.That(player.Body.Top, Is.EqualTo(9 * Units.Tile), "天井に立っている");
            var before = player.Body;
            run.TakeEvents();

            run.Tick(new PlayerInput(0, true, true));

            var config = new GravityConfig();
            Assert.That(run.TakeEvents() & RunEvents.Jumped, Is.EqualTo(RunEvents.Jumped));
            Assert.That(player.VelocityUp, Is.EqualTo(config.JumpSpeed - config.Fall));
            Assert.That(player.Body, Is.EqualTo(before.Offset(0, -(config.JumpSpeed - config.Fall))), "世界の下へ跳ぶ");
        }

        [Test]
        public void HeadOnTheCeilingIsNotGround()
        {
            var room = Lab.Room(_low);
            var ceiling = 4 * Units.Tile;
            var head = new Box(Units.Tile + 48, ceiling - Player.Height, Player.Width, Player.Height);
            Assert.That(Player.IsGrounded(room, head, Gravity.Down), Is.False, "重力が下なら頭の上は地面ではない");
            Assert.That(Player.IsGrounded(room, head, Gravity.Up), Is.True, "重力が上なら同じ面が地面");

            // 実際に跳んで頭を打った Tick から毎 Tick 押し続けても、跳ぶのは床に戻ってから。
            var run = new GravityRun(room, new GravityConfig());
            Lab.Settle(run);
            var floor = run.Player.Body.Bottom;
            run.Tick(new PlayerInput(0, true, true));
            run.TakeEvents();
            var bumped = false;
            for (var i = 0; i < 120; i++)
            {
                bumped |= run.Player.Body.Top == ceiling;
                run.Tick(new PlayerInput(0, true, bumped));
                if ((run.TakeEvents() & RunEvents.Jumped) != 0)
                {
                    Assert.That(run.Player.LastMotion.Start.Bottom, Is.EqualTo(floor), "跳んだのは床の上から");
                    Assert.That(bumped, Is.True);
                    return;
                }
            }

            Assert.Fail("頭を打った後の押下が先行入力として床で効かなかった");
        }

        [Test]
        public void CoyoteWindowIsTheSameForAllGravities()
        {
            var config = new GravityConfig();
            int? reference = null;
            var map = _ledge;
            for (var k = 0; k < 4; k++)
            {
                var gravity = GravityFrame.Rotate(Gravity.Down, k);
                var jumpable = 0;
                var lastOk = -1;
                for (var delay = 0; delay <= config.CoyoteTicks + 4; delay++)
                {
                    if (JumpsAfterLeaving(map, gravity, delay))
                    {
                        jumpable++;
                        lastOk = delay;
                    }
                }

                Assert.That(lastOk, Is.EqualTo(jumpable - 1), "跳べる遅れは 0 から続く");
                reference ??= jumpable;
                Assert.That(jumpable, Is.EqualTo(reference), $"重力 {gravity}");
                map = Lab.RotateMap(map);
            }

            Assert.That(reference, Is.EqualTo(config.CoyoteTicks), "床を離れてから猶予の Tick 数だけ跳べる");
        }

        /// <summary>右へ歩いて段を離れ、離れてから <paramref name="delay"/> Tick 後に押して跳べるか。</summary>
        private static bool JumpsAfterLeaving(string[] map, Gravity gravity, int delay)
        {
            var run = Lab.Run(map, gravity);
            Lab.Settle(run);
            var walk = new PlayerInput(1, false);
            for (var i = 0; i < 300 && run.Player.Grounded; i++) { run.Tick(walk); }
            Assert.That(run.Player.Grounded, Is.False, "段を離れる");
            Lab.Hold(run, walk, delay);
            run.TakeEvents();
            run.Tick(new PlayerInput(1, true, true));
            var jumped = (run.TakeEvents() & RunEvents.Jumped) != 0;
            return jumped && run.Player.VelocityUp > 0;
        }
    }
}
