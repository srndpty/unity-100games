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
            return EchoRun.Restore(config, 2026, 0, fresh.PlayerX, fresh.PlayerZ, yaw, 0, 0, 0, 0, 0, false, 0, -1);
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

        [Test]
        public void BodyBoxIsHalfOpenAgainstTheWallCells()
        {
            // 体は [中心 − 半径, 中心 + 半径) の箱。床のセルの中で、壁の側の端がちょうどセルの境界に
            // 着く位置は置け、1 単位でも越えたら置けない。両側の向きで確かめる。
            var config = new EchoConfig();
            var run = new EchoRun(config, 2026);
            var maze = run.Maze;
            var r = config.BodyRadius;
            var checkedSides = 0;
            for (var x = 0; x < maze.Size; x++)
            {
                for (var z = 0; z < maze.Size; z++)
                {
                    if (maze.IsWall(x, z))
                    {
                        continue;
                    }

                    var cz = Maze.CenterOf(z);
                    if (maze.IsWall(x + 1, z) && !maze.IsWall(x, z + 1) && !maze.IsWall(x, z - 1))
                    {
                        var edge = (x + 1) * Maze.CellUnits;
                        Assert.That(run.CanOccupy(edge - r, cz), Is.True, "右の壁に接するだけ");
                        Assert.That(run.CanOccupy(edge - r + 1, cz), Is.False, "右の壁に 1 単位重なる");
                        checkedSides++;
                    }

                    if (maze.IsWall(x - 1, z) && !maze.IsWall(x, z + 1) && !maze.IsWall(x, z - 1))
                    {
                        var edge = x * Maze.CellUnits;
                        Assert.That(run.CanOccupy(edge + r, cz), Is.True, "左の壁に接するだけ");
                        Assert.That(run.CanOccupy(edge + r - 1, cz), Is.False, "左の壁に 1 単位重なる");
                        checkedSides++;
                    }
                }
            }

            Assert.That(checkedSides, Is.GreaterThan(0));
        }

        [Test]
        public void StartPositionCanBeOccupiedAtTheLargestRadius()
        {
            var config = new EchoConfig { BodyRadius = EchoConfig.MaxBodyRadius };
            for (var stage = 0; stage < config.StageCount; stage++)
            {
                var run = new EchoRun(config, 2026 + stage);
                Assert.That(run.CanOccupy(run.PlayerX, run.PlayerZ), Is.True);
            }
        }

        [Test]
        public void ExtremeCoordinatesCannotBeOccupied()
        {
            // 半径を足し引きすると int があふれる座標。盤の範囲を先に見るので、あふれた範囲で検査を素通りしない。
            var run = new EchoRun(new EchoConfig(), 2026);
            var x = run.PlayerX;
            var z = run.PlayerZ;
            Assert.That(run.CanOccupy(x, z), Is.True);
            Assert.That(run.CanOccupy(int.MaxValue, z), Is.False);
            Assert.That(run.CanOccupy(int.MinValue, z), Is.False);
            Assert.That(run.CanOccupy(x, int.MaxValue), Is.False);
            Assert.That(run.CanOccupy(x, int.MinValue), Is.False);
        }

        [Test]
        public void PingOnTheGoalTickKeepsTheStageItWasAcceptedOn()
        {
            // ゴールのセルの中で Space を押した Tick に、ピンを受け付けてから次の問へ移る。
            var config = new EchoConfig();
            var fresh = new EchoRun(config, 2026);
            var run = EchoRun.Restore(config, 2026, 0, fresh.GoalX, fresh.GoalZ, 16384, 0, 0, 0, 0, 0, false, 0, -1);
            var expected = run.Echo(16384);
            Assert.That(expected, Is.GreaterThan(0), "ゴールの右には 10m 以内に壁がある");
            run.Step(new MoveIntent(0, 0, 0, false, true));
            Assert.That(run.JustClearedStage, Is.True);
            Assert.That(run.Stage, Is.EqualTo(1));
            Assert.That(run.LastPingDistance, Is.EqualTo(-1), "次の問の初期状態");
            Assert.That(run.PingThisTick.HasValue, Is.True);
            var ping = run.PingThisTick!.Value;
            Assert.That(ping.Stage, Is.Zero, "受け付けた問");
            Assert.That(ping.Yaw, Is.EqualTo(16384), "受け付けた向き");
            Assert.That(ping.Distance, Is.EqualTo(expected), "前の問で測った距離");

            run.Step(new MoveIntent(0, 0, 0, false, false));
            Assert.That(run.PingThisTick.HasValue, Is.False, "次の Tick には残らない");
        }

        [Test]
        public void PingCooldownMustOutlastTheLongestEcho()
        {
            // 最も遅い返り（680ms 未満）＋ 音の長さ（250ms）→ 56 Tick。既定は 60 Tick（1 秒）。
            Assert.That(Acoustics.LongestEchoMs, Is.EqualTo(929), "届く範囲の端の手前 1 単位で 679ms");
            Assert.That(EchoConfig.MinPingCooldownTicks, Is.EqualTo(56));
            Assert.That(new EchoConfig().PingCooldownTicks, Is.EqualTo(60));
            Assert.That(
                () => new EchoConfig { PingCooldownTicks = 56 }.Validate(),
                Throws.Nothing);
            Assert.That(
                () => new EchoConfig { PingCooldownTicks = 55 }.Validate(),
                Throws.TypeOf<ArgumentOutOfRangeException>());
        }
    }
}
