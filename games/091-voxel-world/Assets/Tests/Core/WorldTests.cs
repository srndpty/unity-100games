using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>ボクセルデータ：読み書き・汚れたチャンク・ハッシュ。</summary>
    public sealed class WorldTests
    {
        [Test]
        public void OutsideReadsAsAir()
        {
            var world = new VoxelWorld();
            Assert.That(world.Get(-1, 0, 0), Is.EqualTo(BlockKind.Air));
            Assert.That(world.Get(0, VoxelWorld.SizeY, 0), Is.EqualTo(BlockKind.Air));
            Assert.That(world.IsSolid(VoxelWorld.SizeX, 0, 0), Is.False);
        }

        [Test]
        public void SetOutsideThrows()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            Assert.That(
                () => world.Set(VoxelWorld.SizeX, 0, 0, BlockKind.Stone, dirty),
                Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void SetSameValueChangesNothing()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            Assert.That(world.Set(3, 4, 5, BlockKind.Stone, dirty), Is.True);
            dirty.Clear();
            Assert.That(world.Set(3, 4, 5, BlockKind.Stone, dirty), Is.False);
            Assert.That(dirty, Is.Empty);
        }

        [Test]
        public void InteriorEditDirtiesOnlyItsChunk()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(20, 20, 20, BlockKind.Dirt, dirty);
            Assert.That(dirty, Is.EqualTo(new[] { new ChunkCoord(1, 1, 1) }));
        }

        [Test]
        public void FaceBoundaryEditDirtiesBothSides()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            // x=15 はチャンク 0 の右端。隣のチャンク 1 の左面も作り直す。
            world.Set(15, 20, 20, BlockKind.Dirt, dirty);
            Assert.That(dirty, Is.EquivalentTo(new[] { new ChunkCoord(0, 1, 1), new ChunkCoord(1, 1, 1) }));
            dirty.Clear();
            world.Set(16, 20, 20, BlockKind.Dirt, dirty);
            Assert.That(dirty, Is.EquivalentTo(new[] { new ChunkCoord(0, 1, 1), new ChunkCoord(1, 1, 1) }));
        }

        [Test]
        public void CornerEditDirtiesFourChunks()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            // (15,15,15) は 3 軸とも境界。面で接する隣は 3 つで、合計 4 チャンク。
            world.Set(15, 15, 15, BlockKind.Dirt, dirty);
            Assert.That(dirty.Count, Is.EqualTo(4));
            Assert.That(dirty, Contains.Item(new ChunkCoord(0, 0, 0)));
            Assert.That(dirty, Contains.Item(new ChunkCoord(1, 0, 0)));
            Assert.That(dirty, Contains.Item(new ChunkCoord(0, 1, 0)));
            Assert.That(dirty, Contains.Item(new ChunkCoord(0, 0, 1)));
        }

        [Test]
        public void WorldEdgeEditDoesNotDirtyOutside()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(0, 0, 0, BlockKind.Stone, dirty);
            Assert.That(dirty, Is.EqualTo(new[] { new ChunkCoord(0, 0, 0) }));
        }

        [Test]
        public void HashChangesWithEditAndReturnsWhenReverted()
        {
            var world = TerrainGenerator.Generate(42);
            var before = world.Hash();
            var dirty = new List<ChunkCoord>();
            var original = world.Get(10, 25, 10);
            world.Set(10, 25, 10, BlockKind.Stone, dirty);
            Assert.That(world.Hash(), Is.Not.EqualTo(before));
            world.Set(10, 25, 10, original, dirty);
            Assert.That(world.Hash(), Is.EqualTo(before));
        }

        [Test]
        public void IndexRoundTrips()
        {
            for (var index = 0; index < VoxelWorld.BlockCount; index += 997)
            {
                VoxelWorld.CoordinatesOf(index, out var x, out var y, out var z);
                Assert.That(VoxelWorld.IndexOf(x, y, z), Is.EqualTo(index));
                Assert.That(VoxelWorld.Contains(x, y, z), Is.True);
            }
        }

        [Test]
        public void CloneIsIndependent()
        {
            var world = TerrainGenerator.Generate(7);
            var clone = world.Clone();
            var dirty = new List<ChunkCoord>();
            clone.Set(1, 30, 1, BlockKind.Sand, dirty);
            Assert.That(world.Get(1, 30, 1), Is.Not.EqualTo(BlockKind.Sand));
            Assert.That(clone.Hash(), Is.Not.EqualTo(world.Hash()));
        }
    }
}
