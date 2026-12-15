using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 目標が達成可能かの検査。6 種すべてに「空気に接していて掘れる」ブロックがあり、
    /// スポーンが安全で、チャンク境界の列にも置ける場所があることを、シードごとに確かめる。
    /// </summary>
    public static class Playability
    {
        public static IReadOnlyList<string> Check(int seed)
        {
            var failures = new List<string>();
            var world = TerrainGenerator.Generate(seed);
            var exposed = new bool[BlockTiles.KindCount + 1];
            for (var y = 1; y < VoxelWorld.SizeY; y++)
            {
                for (var z = 0; z < VoxelWorld.SizeZ; z++)
                {
                    for (var x = 0; x < VoxelWorld.SizeX; x++)
                    {
                        var kind = world.Get(x, y, z);
                        if (kind == BlockKind.Air || exposed[(int)kind]) { continue; }
                        for (var face = 0; face < 6; face++)
                        {
                            BlockTiles.Normal((FaceDirection)face, out var nx, out var ny, out var nz);
                            if (!world.IsSolid(x + nx, y + ny, z + nz))
                            {
                                exposed[(int)kind] = true;
                                break;
                            }
                        }
                    }
                }
            }

            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                if (!exposed[kind])
                {
                    failures.Add($"seed={seed}: {Texts.BlockName((BlockKind)kind)} に掘れるブロックがない");
                }
            }

            TerrainGenerator.SpawnPoint(world, out var spawnX, out var spawnY, out var spawnZ);
            var body = new PlayerBody(spawnX, spawnY, spawnZ);
            if (body.OverlapsSolid(world))
            {
                failures.Add($"seed={seed}: スポーンが固体と重なる");
            }

            // チャンク境界の列（x が 16 の倍数）の地表に、置ける空きがあるか。
            var boundaryPlaceable = false;
            for (var x = 0; x < VoxelWorld.SizeX && !boundaryPlaceable; x += VoxelWorld.ChunkSize)
            {
                for (var z = 0; z < VoxelWorld.SizeZ; z++)
                {
                    var surface = world.SurfaceY(x, z);
                    if (surface + 1 < VoxelWorld.SizeY && !world.IsSolid(x, surface + 1, z))
                    {
                        boundaryPlaceable = true;
                        break;
                    }
                }
            }

            if (!boundaryPlaceable)
            {
                failures.Add($"seed={seed}: チャンク境界に置ける場所がない");
            }

            return failures;
        }

        public static IReadOnlyList<string> CheckSeeds(int firstSeed, int count)
        {
            var failures = new List<string>();
            for (var i = 0; i < count; i++)
            {
                failures.AddRange(Check(firstSeed + i));
            }

            return failures;
        }
    }
}
