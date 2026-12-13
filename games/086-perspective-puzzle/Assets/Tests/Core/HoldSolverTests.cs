using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class HoldSolverTests
    {
        private const int M = Vec3i.Meter;

        private static readonly PerspectiveConfig _config = new();

        private static readonly Box3i _farAway = Box3i.Meters(50, 50, 50, 51, 51, 51);

        [Test]
        public void OverlapRangeMatchesPointwiseCheckAtItsEndsAndInside()
        {
            SeededRandom random = new(86);
            var checkedRanges = 0;
            for (var n = 0; n < 3000; n++)
            {
                var eye = RandomPoint(random, 8);
                var direction = ViewAngle.Direction(random.Range(0, Trig.FullTurn), random.Range(-ViewAngle.MaxPitch, ViewAngle.MaxPitch + 1));
                Grip grip = new(random.Range(_config.MinHalf, _config.MaxHalf + 1), random.Range(_config.NearDistance, _config.GrabReach + 1));
                var obstacle = RandomBox(random, 12, 4);
                var found = HoldSolver.OverlapRange(eye, direction, grip, obstacle, out var from, out var to);
                for (var k = 0; k < 40; k++)
                {
                    long s = random.Range(1, _config.FarDistance + 1);
                    Assert.That(HoldSolver.OverlapsAt(eye, direction, grip, obstacle, s), Is.EqualTo(found && s >= from && s <= to), $"s={s} [{from}, {to}]");
                }

                if (!found)
                {
                    continue;
                }

                checkedRanges++;
                Assert.That(HoldSolver.OverlapsAt(eye, direction, grip, obstacle, from), Is.True);
                if (to < 1_000_000_000L)
                {
                    Assert.That(HoldSolver.OverlapsAt(eye, direction, grip, obstacle, to), Is.True);
                    Assert.That(HoldSolver.OverlapsAt(eye, direction, grip, obstacle, to + 1), Is.False);
                }

                if (from > 0)
                {
                    Assert.That(HoldSolver.OverlapsAt(eye, direction, grip, obstacle, from - 1), Is.False);
                }

            }

            Assert.That(checkedRanges, Is.GreaterThan(200), "重なる場合を十分に試す");
        }

        [Test]
        public void OverlapRangeMatchesExhaustiveScanOnSmallScale()
        {
            SeededRandom random = new(7);
            for (var n = 0; n < 200; n++)
            {
                Vec3i eye = new(random.Range(-40, 41), random.Range(-40, 41), random.Range(-40, 41));
                Vec3i direction = new(random.Range(-16384, 16385), random.Range(-16384, 16385), random.Range(-16384, 16385));
                Grip grip = new(random.Range(1, 30), random.Range(20, 200));
                Vec3i min = new(random.Range(-200, 200), random.Range(-200, 200), random.Range(-200, 200));
                Box3i obstacle = new(min, min + new Vec3i(random.Range(0, 80), random.Range(0, 80), random.Range(0, 80)));
                var found = HoldSolver.OverlapRange(eye, direction, grip, obstacle, out var from, out var to);
                for (long s = 1; s <= 600; s++)
                {
                    Assert.That(HoldSolver.OverlapsAt(eye, direction, grip, obstacle, s), Is.EqualTo(found && s >= from && s <= to));
                }
            }
        }

        [Test]
        public void SolvedBoxNeverPenetratesAndTouchesWhatStoppedIt()
        {
            SeededRandom random = new(1234);
            var ok = 0;
            var limited = 0;
            for (var n = 0; n < 4000; n++)
            {
                var eye = RandomPoint(random, 3);
                var body = new Box3i(new(eye.X - 1229, eye.Y - 6349, eye.Z - 1229), new(eye.X + 1229, eye.Y + 614, eye.Z + 1229));
                var direction = ViewAngle.Direction(random.Range(0, Trig.FullTurn), random.Range(-ViewAngle.MaxPitch, ViewAngle.MaxPitch + 1));
                var half = random.Range(_config.MinHalf, _config.MaxHalf + 1);
                Grip grip = new(half, random.Range(System.Math.Max(_config.NearDistance, 3 * half), _config.GrabReach + 1));
                List<Box3i> obstacles = new();
                var count = random.Range(4, 13);
                for (var i = 0; i < count; i++)
                {
                    obstacles.Add(RandomBox(random, 20, 6));
                }

                var pose = HoldSolver.Solve(eye, direction, grip, body, obstacles, _config);
                if (!pose.IsOk)
                {
                    continue;
                }

                ok++;
                Assert.That(pose.Box, Is.EqualTo(HoldSolver.BoxAt(eye, direction, grip, pose.Distance)));
                HoldSolver.OverlapRange(eye, direction, grip, body, out var bodyFrom, out var bodyTo);
                Assert.That(pose.Box.Overlaps(body), Is.False, $"体に食い込まない s={pose.Distance} body=[{bodyFrom}, {bodyTo}] box={pose.Box} body={body}");
                foreach (var obstacle in obstacles)
                {
                    Assert.That(pose.Box.Overlaps(obstacle), Is.False, "丸めた箱も食い込まない");
                    Assert.That(HoldSolver.OverlapsAt(eye, direction, grip, obstacle, pose.Distance), Is.False);
                }

                // 手前から止まった距離までのどこでも食い込まない（通り抜けていない）。
                for (var k = 0; k < 30; k++)
                {
                    var s = pose.Distance - random.Range(0, 4096);
                    if (s < _config.NearDistance)
                    {
                        break;
                    }

                    if (HoldSolver.OverlapsAt(eye, direction, grip, body, s))
                    {
                        continue;
                    }

                    foreach (var obstacle in obstacles)
                    {
                        Assert.That(HoldSolver.OverlapsAt(eye, direction, grip, obstacle, s), Is.False);
                    }
                }

                if (pose.LimitedByObstacle)
                {
                    limited++;
                    Assert.That(obstacles.Exists(o => HoldSolver.OverlapsAt(eye, direction, grip, o, pose.Distance + 1)), Is.True, "1 単位先で触れる");
                }
            }

            Assert.That(ok, Is.GreaterThan(400));
            Assert.That(limited, Is.GreaterThan(200));
        }

        [Test]
        public void ApparentSizeStaysConstantAsTheWallMoves()
        {
            Vec3i eye = new(0, 6349, 0);
            var direction = ViewAngle.Direction(0, 0);
            Grip grip = new(M / 4, 3 * M);
            var previous = -1L;
            for (var wall = 3; wall <= 20; wall++)
            {
                var obstacles = new[] { Box3i.Meters(-30, -30, wall, 30, 30, wall + 1) };
                var pose = HoldSolver.Solve(eye, direction, grip, _farAway, obstacles, _config);
                Assert.That(pose.IsOk, Is.True);
                var half = pose.Box.Size.X / 2;

                // 見かけの大きさ（半辺 / 距離）が掴んだときと同じ：丸めの誤差は 1 単位まで。
                Assert.That(System.Math.Abs(((long)half * grip.Distance) - ((long)grip.Half * pose.Distance)), Is.LessThan(grip.Distance));
                Assert.That(pose.Box.Max.Z, Is.InRange((wall * M) - 2, wall * M), "奥の壁に接する");
                Assert.That(pose.LimitedByObstacle, Is.True);
                Assert.That(pose.Distance, Is.GreaterThan(previous), "壁が遠いほど遠く大きい");
                previous = pose.Distance;
            }
        }

        [Test]
        public void HalfAtFollowsTheRatioAtEveryDistance()
        {
            Grip grip = new(1000, 7000);
            for (long s = 1; s <= 200000; s += 37)
            {
                var half = grip.HalfAt(s);
                Assert.That((long)half * 7000, Is.LessThanOrEqualTo(1000 * s));
                Assert.That(((long)half + 1) * 7000, Is.GreaterThan(1000 * s));
            }
        }

        [Test]
        public void SizeLimitsAreExactAtTheirBoundaries()
        {
            Grip grip = new(1500, 9000);
            var low = grip.DistanceForAtLeast(_config.MinHalf);
            Assert.That(grip.HalfAt(low), Is.GreaterThanOrEqualTo(_config.MinHalf));
            Assert.That(grip.HalfAt(low - 1), Is.LessThan(_config.MinHalf));
            var high = grip.DistanceForAtMost(_config.MaxHalf);
            Assert.That(grip.HalfAt(high), Is.LessThanOrEqualTo(_config.MaxHalf));
            Assert.That(grip.HalfAt(high + 1), Is.GreaterThan(_config.MaxHalf));
        }

        [Test]
        public void NothingAheadStopsAtTheMaximumSize()
        {
            Vec3i eye = new(0, 6349, 0);
            Grip grip = new(M / 2, 2 * M);
            var pose = HoldSolver.Solve(eye, ViewAngle.Direction(0, 0), grip, _farAway, new List<Box3i>(), _config);
            Assert.That(pose.IsOk, Is.True);
            Assert.That(pose.LimitedByObstacle, Is.False);
            Assert.That(pose.Box.Size.X / 2, Is.EqualTo(_config.MaxHalf));
            Assert.That(pose.Distance, Is.EqualTo(grip.DistanceForAtMost(_config.MaxHalf)));
        }

        [Test]
        public void SmallestSizeIsKeptWhenTheFloorIsRightThere()
        {
            Vec3i eye = new(0, 6349, 0);
            Grip grip = new(M / 4, 4 * M);
            var low = grip.DistanceForAtLeast(_config.MinHalf);
            var direction = ViewAngle.Direction(0, 0);

            // 最小の箱がちょうど接する位置 W に壁を置く（W − 1 なら食い込む）。
            var wall = HoldSolver.BoxAt(eye, direction, grip, low).Max.Z - 3;
            while (HoldSolver.OverlapsAt(eye, direction, grip, WallAt(wall), low))
            {
                wall++;
            }

            var pose = HoldSolver.Solve(eye, direction, grip, _farAway, new[] { WallAt(wall) }, _config);
            Assert.That(pose.IsOk, Is.True);
            Assert.That(pose.Distance, Is.EqualTo(low), "最小の大きさのまま止まる");
            Assert.That(pose.Box.Size.X / 2, Is.GreaterThanOrEqualTo(_config.MinHalf));

            // 壁が 1 単位手前なら、最小の箱がもう食い込むので置けない。
            var closer = new[] { WallAt(wall - 1) };
            Assert.That(HoldSolver.Solve(eye, ViewAngle.Direction(0, 0), grip, _farAway, closer, _config).Status, Is.EqualTo(HoldStatus.Blocked));
        }

        [Test]
        public void CannotTunnelThroughAWallBeforeReachingTheMinimumSize()
        {
            // 小さい比（0.3 m を 3.6 m）では最小の大きさは 1.2 m 先。0.1 m 先の壁を飛び越えてはいけない。
            Vec3i eye = new(0, 6349, 0);
            var body = new Box3i(new(-1229, 0, -1229), new(1229, 6963, 1229));
            Grip grip = new(Vec3i.ToUnits(0.3), Vec3i.ToUnits(3.6));
            var thinWall = new[] { Box3i.Meters(-5, 0, 0.4, 5, 7, 0.7) };
            Assert.That(grip.DistanceForAtLeast(_config.MinHalf), Is.GreaterThan(Vec3i.ToUnits(1.0)));
            var pose = HoldSolver.Solve(eye, ViewAngle.Direction(0, 0), grip, body, thinWall, _config);
            Assert.That(pose.Status, Is.EqualTo(HoldStatus.Blocked));
        }

        [Test]
        public void ImpossibleRatioIsOutOfRange()
        {
            Vec3i eye = new(0, 6349, 0);

            // 半辺 0.1 m を 40 m で見る比では、最小の大きさは 40 m より遠い。
            Grip grip = new(_config.MinHalf - 1, _config.FarDistance);
            var pose = HoldSolver.Solve(eye, ViewAngle.Direction(0, 0), grip, _farAway, new List<Box3i>(), _config);
            Assert.That(pose.Status, Is.EqualTo(HoldStatus.OutOfRange));
        }

        [Test]
        public void BoxStartsOutsideTheBody()
        {
            Vec3i eye = new(0, 6349, 0);
            var body = new Box3i(new(-1229, 0, -1229), new(1229, 6963, 1229));
            Grip grip = new(M / 2, 2 * M);
            var pose = HoldSolver.Solve(eye, ViewAngle.Direction(0, -ViewAngle.Degrees(60)), grip, body, new[] { Box3i.Meters(-20, -1, -20, 20, 0, 20) }, _config);
            Assert.That(pose.IsOk, Is.True);
            Assert.That(pose.Box.Overlaps(body), Is.False);
            Assert.That(pose.Box.Min.Y, Is.InRange(0, 2), "床に接する");

            // 真下を見ると、体を抜けた時点で床に食い込む。
            var down = HoldSolver.Solve(eye, ViewAngle.Direction(0, -ViewAngle.MaxPitch), grip, body, new[] { Box3i.Meters(-20, -1, -20, 20, 0, 20) }, _config);
            Assert.That(down.Status, Is.EqualTo(HoldStatus.Blocked));
        }

        private static Box3i WallAt(int z) => new(new(-M, 0, z), new(M, 8 * M, z + M));

        private static Vec3i RandomPoint(SeededRandom random, int meters) =>
            new(random.Range(-meters * M, (meters * M) + 1), random.Range(-meters * M, (meters * M) + 1), random.Range(-meters * M, (meters * M) + 1));

        private static Box3i RandomBox(SeededRandom random, int meters, int maxSize)
        {
            var min = RandomPoint(random, meters);
            return new(min, min + new Vec3i(random.Range(1, (maxSize * M) + 1), random.Range(1, (maxSize * M) + 1), random.Range(1, (maxSize * M) + 1)));
        }
    }
}
