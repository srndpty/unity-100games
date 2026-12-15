using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>自機の体：落下・接地・壁・天井・境界。題材固有「採掘/設置後に当たり判定一致」を含む。</summary>
    public sealed class PlayerTests
    {
        private const int Unit = VoxelConfig.UnitsPerBlock;

        private static VoxelWorld FlatWorld(int surfaceY = 10)
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            for (var z = 0; z < VoxelWorld.SizeZ; z++)
            {
                for (var x = 0; x < VoxelWorld.SizeX; x++)
                {
                    for (var y = 0; y <= surfaceY; y++)
                    {
                        world.Set(x, y, z, BlockKind.Stone, dirty);
                    }
                }
            }

            return world;
        }

        [Test]
        public void FallsAndLandsOnSurface()
        {
            var world = FlatWorld();
            var body = new PlayerBody(32 * Unit, 20 * Unit, 32 * Unit);
            for (var i = 0; i < 200 && !body.Grounded; i++)
            {
                body.VelocityY = System.Math.Max(-2400, body.VelocityY - 32);
                body.Move(world);
                Assert.That(body.OverlapsSolid(world), Is.False);
            }

            Assert.That(body.Grounded, Is.True);
            Assert.That(body.Y, Is.EqualTo(11 * Unit));
            Assert.That(body.VelocityY, Is.EqualTo(0));
        }

        [Test]
        public void WallStopsHorizontalMove()
        {
            var world = FlatWorld();
            var dirty = new List<ChunkCoord>();
            for (var y = 11; y <= 13; y++)
            {
                world.Set(35, y, 32, BlockKind.Stone, dirty);
            }

            var body = new PlayerBody(32 * Unit, 11 * Unit, 32 * Unit + (Unit / 2));
            for (var i = 0; i < 100; i++)
            {
                body.VelocityX = 294;
                body.VelocityY = -32;
                body.Move(world);
            }

            Assert.That(body.X, Is.EqualTo((35 * Unit) - PlayerBody.HalfWidth));
            Assert.That(body.VelocityX, Is.EqualTo(0));
            Assert.That(body.Grounded, Is.True);
        }

        [Test]
        public void CeilingStopsJump()
        {
            var world = FlatWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(32, 14, 32, BlockKind.Stone, dirty);
            var body = new PlayerBody(32 * Unit + (Unit / 2), 11 * Unit, 32 * Unit + (Unit / 2));
            body.VelocityY = 620;
            for (var i = 0; i < 30 && body.VelocityY > 0; i++)
            {
                body.Move(world);
                if (body.VelocityY > 0) { body.VelocityY -= 32; }
            }

            // 頭が天井（y=14 の下端）に当たって止まる。
            Assert.That(body.Y + PlayerBody.Height, Is.LessThanOrEqualTo(14 * Unit));
            Assert.That(body.OverlapsSolid(world), Is.False);
        }

        [Test]
        public void WorldBoundaryIsAWall()
        {
            var world = FlatWorld();
            var body = new PlayerBody(2 * Unit, 11 * Unit, 32 * Unit);
            for (var i = 0; i < 100; i++)
            {
                body.VelocityX = -294;
                body.VelocityY = -32;
                body.Move(world);
            }

            Assert.That(body.X, Is.EqualTo(PlayerBody.HalfWidth));
        }

        [Test]
        public void MinedFloorDropsAndPlacedBlockSupports()
        {
            // 題材固有：掘った床からは落ち、置いたブロックには乗れる。
            var world = FlatWorld();
            var dirty = new List<ChunkCoord>();
            var body = new PlayerBody(32 * Unit + (Unit / 2), 11 * Unit, 32 * Unit + (Unit / 2));
            body.VelocityY = -32;
            body.Move(world);
            Assert.That(body.Grounded, Is.True);

            // 足元を掘る（体の幅ぶん 1 列だけでは角に残るので 2x2 掘る）。
            for (var dx = 0; dx <= 1; dx++)
            {
                for (var dz = 0; dz <= 1; dz++)
                {
                    world.Set(32 + dx, 10, 32 + dz, BlockKind.Air, dirty);
                    world.Set(32 + dx, 9, 32 + dz, BlockKind.Air, dirty);
                }
            }

            for (var i = 0; i < 100; i++)
            {
                body.VelocityY = System.Math.Max(-2400, body.VelocityY - 32);
                body.Move(world);
                if (body.Grounded) { break; }
            }

            Assert.That(body.Y, Is.EqualTo(9 * Unit));

            // 置いたブロックの上に乗る。
            world.Set(40, 15, 40, BlockKind.Stone, dirty);
            body.Teleport(40 * Unit + (Unit / 2), 20 * Unit, 40 * Unit + (Unit / 2));
            for (var i = 0; i < 200 && !body.Grounded; i++)
            {
                body.VelocityY = System.Math.Max(-2400, body.VelocityY - 32);
                body.Move(world);
            }

            Assert.That(body.Y, Is.EqualTo(16 * Unit));
        }

        [Test]
        public void StepsUpOneBlockButNotTwo()
        {
            var world = FlatWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(35, 11, 32, BlockKind.Stone, dirty);
            world.Set(38, 11, 32, BlockKind.Stone, dirty);
            world.Set(38, 12, 32, BlockKind.Stone, dirty);
            var body = new PlayerBody(32 * Unit, 11 * Unit, 32 * Unit + (Unit / 2));
            body.VelocityY = -32;
            body.Move(world);
            Assert.That(body.Grounded, Is.True);
            for (var i = 0; i < 200; i++)
            {
                body.VelocityX = 294;
                body.VelocityY = -32;
                body.Move(world);
                Assert.That(body.OverlapsSolid(world), Is.False);
            }

            // 1 ブロックの段差（x=35）は登り、2 ブロックの壁（x=38）で止まる。
            Assert.That(body.X, Is.EqualTo((38 * Unit) - PlayerBody.HalfWidth));
            Assert.That(body.Y, Is.EqualTo(11 * Unit));
        }

        [Test]
        public void OverlapsBlockMatchesBodyBox()
        {
            var body = new PlayerBody(32 * Unit + (Unit / 2), 11 * Unit, 32 * Unit + (Unit / 2));
            Assert.That(body.OverlapsBlock(32, 11, 32), Is.True);
            Assert.That(body.OverlapsBlock(32, 12, 32), Is.True);
            Assert.That(body.OverlapsBlock(32, 13, 32), Is.False);
            Assert.That(body.OverlapsBlock(33, 11, 32), Is.False);
            Assert.That(body.OverlapsBlock(32, 10, 32), Is.False);
        }
    }
}
