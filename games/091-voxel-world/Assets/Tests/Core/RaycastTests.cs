using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>レイキャスト（DDA）：軸方向・斜め・上限距離・始点が固体の中。</summary>
    public sealed class RaycastTests
    {
        private const int Unit = VoxelConfig.UnitsPerBlock;

        private static VoxelWorld WorldWith(params (int X, int Y, int Z)[] blocks)
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            foreach (var (x, y, z) in blocks)
            {
                world.Set(x, y, z, BlockKind.Stone, dirty);
            }

            return world;
        }

        [Test]
        public void AxisRayHitsBlockAndFace()
        {
            var world = WorldWith((10, 10, 10));
            // ブロックの西から東へ。
            var hit = VoxelRaycast.Cast(world, 5 * Unit, 10 * Unit + (Unit / 2), 10 * Unit + (Unit / 2),
                Trig.One, 0, 0, 6 * Unit, out var result);
            Assert.That(hit, Is.True);
            Assert.That((result.X, result.Y, result.Z), Is.EqualTo((10, 10, 10)));
            Assert.That((result.NormalX, result.NormalY, result.NormalZ), Is.EqualTo((-1, 0, 0)));
            Assert.That(result.DistanceUnits, Is.EqualTo(5 * Unit));
            result.Adjacent(out var x, out var y, out var z);
            Assert.That((x, y, z), Is.EqualTo((9, 10, 10)));
        }

        [Test]
        public void DownwardRayHitsTopFace()
        {
            var world = WorldWith((10, 10, 10));
            var hit = VoxelRaycast.Cast(world, 10 * Unit + (Unit / 2), 15 * Unit, 10 * Unit + (Unit / 2),
                0, -Trig.One, 0, 6 * Unit, out var result);
            Assert.That(hit, Is.True);
            Assert.That((result.NormalX, result.NormalY, result.NormalZ), Is.EqualTo((0, 1, 0)));
            Assert.That(result.DistanceUnits, Is.EqualTo(4 * Unit));
        }

        [Test]
        public void MissAndTooFarReturnFalse()
        {
            var world = WorldWith((10, 10, 10));
            Assert.That(
                VoxelRaycast.Cast(world, 5 * Unit, 12 * Unit, 10 * Unit, Trig.One, 0, 0, 6 * Unit, out _),
                Is.False);
            // 届く距離ちょうどは当たり、1 単位短いと当たらない。
            Assert.That(
                VoxelRaycast.Cast(world, 5 * Unit, 10 * Unit + (Unit / 2), 10 * Unit + (Unit / 2),
                    Trig.One, 0, 0, 5 * Unit, out _),
                Is.True);
            Assert.That(
                VoxelRaycast.Cast(world, 5 * Unit, 10 * Unit + (Unit / 2), 10 * Unit + (Unit / 2),
                    Trig.One, 0, 0, (5 * Unit) - 1, out _),
                Is.False);
        }

        [Test]
        public void NearestBlockWins()
        {
            var world = WorldWith((8, 10, 10), (10, 10, 10));
            VoxelRaycast.Cast(world, 5 * Unit, 10 * Unit + (Unit / 2), 10 * Unit + (Unit / 2),
                Trig.One, 0, 0, 6 * Unit, out var result);
            Assert.That(result.X, Is.EqualTo(8));
        }

        [Test]
        public void DiagonalRayStepsThroughCells()
        {
            var world = WorldWith((12, 12, 10));
            // 45 度で上がりながら東へ。(10.5, 10.5) から (12, 12) のブロックに入る。
            var component = 11585; // cos45° の Q14 近似
            var hit = VoxelRaycast.Cast(world, 10 * Unit + (Unit / 2), 10 * Unit + (Unit / 2), 10 * Unit + (Unit / 2),
                component, component, 0, 6 * Unit, out var result);
            Assert.That(hit, Is.True);
            Assert.That((result.X, result.Y, result.Z), Is.EqualTo((12, 12, 10)));
        }

        [Test]
        public void OriginInsideSolidHitsImmediately()
        {
            var world = WorldWith((10, 10, 10));
            var hit = VoxelRaycast.Cast(world, 10 * Unit + 1, 10 * Unit + 1, 10 * Unit + 1,
                Trig.One, 0, 0, 6 * Unit, out var result);
            Assert.That(hit, Is.True);
            Assert.That(result.DistanceUnits, Is.EqualTo(0));
            Assert.That((result.NormalX, result.NormalY, result.NormalZ), Is.EqualTo((0, 0, 0)));
        }

        [Test]
        public void RayFromOutsideEntersWorld()
        {
            var world = WorldWith((0, 10, 10));
            var hit = VoxelRaycast.Cast(world, -3 * Unit, 10 * Unit + (Unit / 2), 10 * Unit + (Unit / 2),
                Trig.One, 0, 0, 6 * Unit, out var result);
            Assert.That(hit, Is.True);
            Assert.That(result.X, Is.EqualTo(0));
            Assert.That(result.NormalX, Is.EqualTo(-1));
        }
    }
}
