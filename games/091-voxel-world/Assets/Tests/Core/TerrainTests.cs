using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>地形生成：決定性・境界の連続・6 種の存在・スポーン。</summary>
    public sealed class TerrainTests
    {
        [Test]
        public void SameSeedSameWorldDifferentSeedDifferentWorld()
        {
            Assert.That(TerrainGenerator.Generate(123).Hash(), Is.EqualTo(TerrainGenerator.Generate(123).Hash()));
            Assert.That(TerrainGenerator.Generate(123).Hash(), Is.Not.EqualTo(TerrainGenerator.Generate(124).Hash()));
        }

        [Test]
        public void HeightIsContinuousAcrossChunkBoundaries()
        {
            for (var seed = 1; seed <= 10; seed++)
            {
                for (var z = 0; z < VoxelWorld.SizeZ; z++)
                {
                    for (var x = 1; x < VoxelWorld.SizeX; x++)
                    {
                        var step = TerrainGenerator.HeightAt(seed, x, z) - TerrainGenerator.HeightAt(seed, x - 1, z);
                        Assert.That(step, Is.InRange(-2, 2), $"seed={seed} x={x} z={z}");
                    }
                }
            }
        }

        [Test]
        public void HeightStaysInRange()
        {
            for (var seed = -5; seed <= 20; seed++)
            {
                for (var z = 0; z < VoxelWorld.SizeZ; z += 3)
                {
                    for (var x = 0; x < VoxelWorld.SizeX; x += 3)
                    {
                        Assert.That(
                            TerrainGenerator.HeightAt(seed, x, z),
                            Is.InRange(TerrainGenerator.MinHeight, TerrainGenerator.MaxHeight));
                    }
                }
            }
        }

        [Test]
        public void AllSixKindsExistForManySeeds()
        {
            for (var seed = 1; seed <= 30; seed++)
            {
                var counts = TerrainGenerator.Generate(seed).CountByKind();
                for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
                {
                    Assert.That(counts[kind], Is.GreaterThan(0), $"seed={seed} kind={(BlockKind)kind}");
                }
            }
        }

        [Test]
        public void LayersAreGrassDirtStoneFromTop()
        {
            var world = TerrainGenerator.Generate(99);
            for (var z = 0; z < VoxelWorld.SizeZ; z++)
            {
                for (var x = 0; x < VoxelWorld.SizeX; x++)
                {
                    // 木のある列は地表が原木や葉で覆われるので、地面の列だけ見る。
                    var height = TerrainGenerator.HeightAt(99, x, z);
                    var surface = world.Get(x, height, z);
                    if (surface == BlockKind.Log) { continue; }
                    Assert.That(surface, Is.EqualTo(BlockKind.Grass).Or.EqualTo(BlockKind.Sand), $"({x}, {height}, {z})");
                    Assert.That(world.Get(x, 0, z), Is.EqualTo(BlockKind.Stone));
                    Assert.That(world.Get(x, 1, z), Is.EqualTo(BlockKind.Stone));
                }
            }
        }

        [Test]
        public void SpawnStandsOnSurfaceWithoutTree()
        {
            for (var seed = 1; seed <= 20; seed++)
            {
                var world = TerrainGenerator.Generate(seed);
                Assert.That(TerrainGenerator.TryFindSafeSpawn(world, out var x, out var y, out var z), Is.True);
                Assert.That(x / VoxelConfig.UnitsPerBlock, Is.EqualTo(TerrainGenerator.SpawnX), "生成した世界ではスポーンの列に立つ");
                Assert.That(z / VoxelConfig.UnitsPerBlock, Is.EqualTo(TerrainGenerator.SpawnZ));
                var body = new PlayerBody(x, y, z);
                Assert.That(body.OverlapsSolid(world), Is.False, $"seed={seed}");
                var surface = world.Get(TerrainGenerator.SpawnX, (y / VoxelConfig.UnitsPerBlock) - 1, TerrainGenerator.SpawnZ);
                Assert.That(surface, Is.EqualTo(BlockKind.Grass).Or.EqualTo(BlockKind.Sand), $"seed={seed}");
            }
        }

        [Test]
        public void TreesCrossChunkBoundariesIntact()
        {
            // 境界の列（x=15 や 16）に原木があるシードを探し、葉が両側にまたがることを確かめる。
            var found = false;
            for (var seed = 1; seed <= 200 && !found; seed++)
            {
                var world = TerrainGenerator.Generate(seed);
                for (var z = 2; z < VoxelWorld.SizeZ - 2 && !found; z++)
                {
                    foreach (var x in new[] { 15, 16, 31, 32, 47, 48 })
                    {
                        var height = TerrainGenerator.HeightAt(seed, x, z);
                        if (world.Get(x, height + 1, z) != BlockKind.Log) { continue; }
                        var leavesLeft = 0;
                        var leavesRight = 0;
                        for (var y = height + 1; y < VoxelWorld.SizeY; y++)
                        {
                            if (world.Get(x - 1, y, z) == BlockKind.Leaves) { leavesLeft++; }
                            if (world.Get(x + 1, y, z) == BlockKind.Leaves) { leavesRight++; }
                        }

                        Assert.That(leavesLeft, Is.GreaterThan(0), $"seed={seed} x={x} z={z}");
                        Assert.That(leavesRight, Is.GreaterThan(0), $"seed={seed} x={x} z={z}");
                        found = true;
                        break;
                    }
                }
            }

            Assert.That(found, Is.True, "境界に木のあるシードが見つからなかった");
        }
    }
}
