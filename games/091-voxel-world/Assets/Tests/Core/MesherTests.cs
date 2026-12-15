using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// チャンクメッシュ生成：可視面のみ出すこと（素朴な参照実装との照合）と、
    /// 題材固有テスト「境界の隣接面が正しく更新」。
    /// </summary>
    public sealed class MesherTests
    {
        /// <summary>素朴な参照実装：全ブロック・全方向を数える。</summary>
        private static int ReferenceFaceCount(VoxelWorld world)
        {
            var total = 0;
            for (var y = 0; y < VoxelWorld.SizeY; y++)
            {
                for (var z = 0; z < VoxelWorld.SizeZ; z++)
                {
                    for (var x = 0; x < VoxelWorld.SizeX; x++)
                    {
                        if (!world.IsSolid(x, y, z)) { continue; }
                        for (var face = 0; face < 6; face++)
                        {
                            BlockTiles.Normal((FaceDirection)face, out var nx, out var ny, out var nz);
                            if (!world.IsSolid(x + nx, y + ny, z + nz)) { total++; }
                        }
                    }
                }
            }

            return total;
        }

        private static int ChunkFaceCount(VoxelWorld world, ChunkCoord chunk) =>
            ChunkMesher.Build(world, chunk).FaceCount;

        [Test]
        public void EmptyWorldHasNoFaces()
        {
            var world = new VoxelWorld();
            Assert.That(ChunkMesher.CountAllFaces(world), Is.EqualTo(0));
        }

        [Test]
        public void SingleBlockHasSixFaces()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(20, 20, 20, BlockKind.Stone, dirty);
            var mesh = ChunkMesher.Build(world, new ChunkCoord(1, 1, 1));
            Assert.That(mesh.FaceCount, Is.EqualTo(6));
            Assert.That(mesh.VertexCount, Is.EqualTo(24));
            Assert.That(mesh.Indices.Count, Is.EqualTo(36));
        }

        [Test]
        public void AdjacentBlocksHideSharedFaces()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(20, 20, 20, BlockKind.Stone, dirty);
            world.Set(21, 20, 20, BlockKind.Stone, dirty);
            Assert.That(ChunkMesher.CountAllFaces(world), Is.EqualTo(10));
        }

        [Test]
        public void SolidChunkHasOnlyOuterFaces()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            for (var y = 0; y < 16; y++)
            {
                for (var z = 0; z < 16; z++)
                {
                    for (var x = 0; x < 16; x++)
                    {
                        world.Set(x, y, z, BlockKind.Stone, dirty);
                    }
                }
            }

            // 16^3 の立方体の表面だけ。
            Assert.That(ChunkFaceCount(world, new ChunkCoord(0, 0, 0)), Is.EqualTo(6 * 16 * 16));
        }

        [Test]
        public void GeneratedWorldMatchesReference()
        {
            foreach (var seed in new[] { 1, 42, 2026 })
            {
                var world = TerrainGenerator.Generate(seed);
                Assert.That(ChunkMesher.CountAllFaces(world), Is.EqualTo(ReferenceFaceCount(world)), $"seed={seed}");
            }
        }

        [Test]
        public void RandomEditsMatchReference()
        {
            var world = TerrainGenerator.Generate(7);
            var random = new IntGeometry.SeededRandom(12345);
            var dirty = new List<ChunkCoord>();
            for (var i = 0; i < 2000; i++)
            {
                var x = random.Next(VoxelWorld.SizeX);
                var y = random.Next(VoxelWorld.SizeY);
                var z = random.Next(VoxelWorld.SizeZ);
                var kind = (BlockKind)random.Next(BlockTiles.KindCount + 1);
                world.Set(x, y, z, kind, dirty);
                if (i % 250 == 249)
                {
                    Assert.That(ChunkMesher.CountAllFaces(world), Is.EqualTo(ReferenceFaceCount(world)), $"i={i}");
                }
            }
        }

        [Test]
        public void BoundaryFacesUpdateOnBothSides()
        {
            // 題材固有：境界をまたいで置くと両側の面が消え、掘ると両側に面が戻る。
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(15, 20, 20, BlockKind.Stone, dirty);
            Assert.That(ChunkFaceCount(world, new ChunkCoord(0, 1, 1)), Is.EqualTo(6));
            Assert.That(ChunkFaceCount(world, new ChunkCoord(1, 1, 1)), Is.EqualTo(0));

            dirty.Clear();
            world.Set(16, 20, 20, BlockKind.Stone, dirty);
            Assert.That(dirty, Is.EquivalentTo(new[] { new ChunkCoord(0, 1, 1), new ChunkCoord(1, 1, 1) }));
            Assert.That(ChunkFaceCount(world, new ChunkCoord(0, 1, 1)), Is.EqualTo(5));
            Assert.That(ChunkFaceCount(world, new ChunkCoord(1, 1, 1)), Is.EqualTo(5));

            world.Set(16, 20, 20, BlockKind.Air, dirty);
            Assert.That(ChunkFaceCount(world, new ChunkCoord(0, 1, 1)), Is.EqualTo(6));
            Assert.That(ChunkFaceCount(world, new ChunkCoord(1, 1, 1)), Is.EqualTo(0));
        }

        [Test]
        public void VerticalBoundaryFacesUpdate()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(20, 15, 20, BlockKind.Stone, dirty);
            world.Set(20, 16, 20, BlockKind.Stone, dirty);
            Assert.That(ChunkFaceCount(world, new ChunkCoord(1, 0, 1)), Is.EqualTo(5));
            Assert.That(ChunkFaceCount(world, new ChunkCoord(1, 1, 1)), Is.EqualTo(5));
        }

        [Test]
        public void FaceGeometryIsConsistent()
        {
            var world = TerrainGenerator.Generate(3);
            var mesh = ChunkMesher.Build(world, new ChunkCoord(1, 0, 1));
            Assert.That(mesh.FaceCount, Is.GreaterThan(0));
            for (var face = 0; face < mesh.FaceCount; face++)
            {
                var first = face * 4;
                // 法線は 4 頂点とも同じ単位軸ベクトル。
                var nx = mesh.Normals[first * 3];
                var ny = mesh.Normals[(first * 3) + 1];
                var nz = mesh.Normals[(first * 3) + 2];
                Assert.That(Math.Abs(nx) + Math.Abs(ny) + Math.Abs(nz), Is.EqualTo(1));
                // 巻き方向：(v1-v0) × (v2-v0) が法線と同方向（Unity の表向き）。
                var ax = mesh.Positions[((first + 1) * 3)] - mesh.Positions[first * 3];
                var ay = mesh.Positions[((first + 1) * 3) + 1] - mesh.Positions[(first * 3) + 1];
                var az = mesh.Positions[((first + 1) * 3) + 2] - mesh.Positions[(first * 3) + 2];
                var bx = mesh.Positions[((first + 2) * 3)] - mesh.Positions[first * 3];
                var by = mesh.Positions[((first + 2) * 3) + 1] - mesh.Positions[(first * 3) + 1];
                var bz = mesh.Positions[((first + 2) * 3) + 2] - mesh.Positions[(first * 3) + 2];
                var crossX = (ay * bz) - (az * by);
                var crossY = (az * bx) - (ax * bz);
                var crossZ = (ax * by) - (ay * bx);
                var unit = VoxelConfig.UnitsPerBlock;
                Assert.That(crossX, Is.EqualTo(nx * unit * unit), $"face={face}");
                Assert.That(crossY, Is.EqualTo(ny * unit * unit), $"face={face}");
                Assert.That(crossZ, Is.EqualTo(nz * unit * unit), $"face={face}");
                // 頂点はブロック格子の上、UV はアトラスの中、明暗は面で決まる。
                for (var i = 0; i < 4; i++)
                {
                    for (var axis = 0; axis < 3; axis++)
                    {
                        Assert.That(mesh.Positions[((first + i) * 3) + axis] % unit, Is.EqualTo(0));
                    }

                    Assert.That(mesh.Uvs[(first + i) * 2], Is.InRange(0, 256));
                    Assert.That(mesh.Uvs[((first + i) * 2) + 1], Is.InRange(0, 256));
                    Assert.That(
                        mesh.Shades[first + i],
                        Is.EqualTo(ChunkMesher.ShadeOf(BlockTiles.FromNormal(nx, ny, nz))));
                }

                // インデックスは面の 4 頂点を指す。
                for (var i = 0; i < 6; i++)
                {
                    Assert.That(mesh.Indices[(face * 6) + i], Is.InRange(first, first + 3));
                }
            }
        }

        [Test]
        public void GrassTopAndSideUseDifferentTiles()
        {
            var world = new VoxelWorld();
            var dirty = new List<ChunkCoord>();
            world.Set(20, 20, 20, BlockKind.Grass, dirty);
            var mesh = ChunkMesher.Build(world, new ChunkCoord(1, 1, 1));
            var tiles = new HashSet<int>();
            for (var face = 0; face < mesh.FaceCount; face++)
            {
                var u = mesh.Uvs[face * 8];
                var v = mesh.Uvs[(face * 8) + 1];
                // 左下の UV からタイル番号を戻す。
                var column = Math.Min(u, 255) / 64;
                var rowFromBottom = Math.Min(v, 255) / 128;
                tiles.Add(((BlockTiles.AtlasRows - 1 - rowFromBottom) * BlockTiles.AtlasColumns) + column);
            }

            Assert.That(tiles, Is.EquivalentTo(new[] { BlockTiles.GrassTop, BlockTiles.GrassSide, BlockTiles.Dirt }));
        }

        [Test]
        public void BuildOutsideChunkThrows()
        {
            var world = new VoxelWorld();
            Assert.That(
                () => ChunkMesher.Build(world, new ChunkCoord(VoxelWorld.ChunksX, 0, 0)),
                Throws.TypeOf<ArgumentOutOfRangeException>());
        }
    }
}
