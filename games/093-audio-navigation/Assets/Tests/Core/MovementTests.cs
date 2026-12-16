using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class MovementTests
    {
        private static EchoRun StartFacing(int yaw)
        {
            var config = new EchoConfig();
            var fresh = new EchoRun(config, 2026);
            return EchoRun.Restore(config, 2026, 0, fresh.PlayerX, fresh.PlayerZ, yaw, 0, 0, 0, 0, 0);
        }

        [TestCase(0)]
        [TestCase(300)]
        [TestCase(5000)]
        [TestCase(8192)]
        [TestCase(23000)]
        [TestCase(40000)]
        [TestCase(65000)]
        public void WalksTowardTheFacingDirectionAtAnyYaw(int yaw)
        {
            // 1 Tick（約 204 単位）は開始セルの中に収まるので、壁に当たらない。
            var expected = new EchoConfig().WalkSpeed / 60;
            foreach (var (forward, strafe) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var run = StartFacing(yaw);
                var x = run.PlayerX;
                var z = run.PlayerZ;
                run.Step(new MoveIntent(forward, strafe, 0, false, false));
                long dx = run.PlayerX - x;
                long dz = run.PlayerZ - z;

                // 前 = (sin, cos)、右 = (cos, -sin)。
                long dirX = (forward * (long)Trig.Sin(yaw)) + (strafe * (long)Trig.Cos(yaw));
                long dirZ = (forward * (long)Trig.Cos(yaw)) - (strafe * (long)Trig.Sin(yaw));
                var label = $"yaw {yaw} forward {forward} strafe {strafe}";
                Assert.That(Math.Sqrt((dx * dx) + (dz * dz)), Is.EqualTo(expected).Within(2), label);
                Assert.That((dx * dirX) + (dz * dirZ), Is.GreaterThan(0), label);
                var cross = Math.Abs((dx * dirZ) - (dz * dirX)) / (double)Trig.One;
                Assert.That(cross, Is.LessThan(3), label + "：向きからずれない");
                Assert.That(run.Collisions, Is.Zero, label);
            }
        }

        [Test]
        public void PushingIntoAWallCountsOneCollisionUntilLeavingIt()
        {
            var probe = StartFacing(0);
            var heading = -1;
            for (var h = 0; h < 4; h++)
            {
                if (probe.Echo(h * Trig.FullTurn / 4) <= Maze.CellUnits)
                {
                    heading = h;
                    break;
                }
            }

            Assert.That(heading, Is.GreaterThanOrEqualTo(0), "開始セルの隣のどこかは壁");

            // 壁へ少し斜めに向いて押し続ける（横の成分は壁沿いに滑る）。
            var run = StartFacing((heading * Trig.FullTurn / 4) + 900);
            for (var i = 0; i < 180; i++)
            {
                run.Step(new MoveIntent(1, 0, 0, false, false));
            }

            Assert.That(run.TouchingWall, Is.True);
            Assert.That(run.Collisions, Is.EqualTo(1), "押し続けても 1 回");

            run.Step(new MoveIntent(0, 0, 0, false, false));
            Assert.That(run.TouchingWall, Is.False, "止まれば離れたことになる");
            run.Step(new MoveIntent(1, 0, 0, false, false));
            Assert.That(run.Collisions, Is.EqualTo(2), "もう一度ぶつかれば数える");
        }
    }
}
