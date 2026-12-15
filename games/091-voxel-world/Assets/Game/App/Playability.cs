using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 生成した地形が目標の必要条件を満たすかの静的な検査。6 種すべてが最下層（掘れない）より上にあり、
    /// スポーンが安全で、チャンク境界の列にも置ける場所があることを、シードごとに確かめる。
    /// 最下層より上のブロックは、手前を掘り進めればどれも照準に入る（石は地表に出ず、掘って届く）。
    /// これは届く・狙えることの証明ではない。実際に全ての目標を達成できることは、製品の既定シードで
    /// 操縦役（<see cref="Pilot"/>）が入力の経路を通して確かめる。
    /// </summary>
    public static class Playability
    {
        public static IReadOnlyList<string> Check(int seed)
        {
            var failures = new List<string>();
            var world = TerrainGenerator.Generate(seed);
            var present = new bool[BlockTiles.KindCount + 1];
            for (var y = 1; y < VoxelWorld.SizeY; y++)
            {
                for (var z = 0; z < VoxelWorld.SizeZ; z++)
                {
                    for (var x = 0; x < VoxelWorld.SizeX; x++)
                    {
                        present[(int)world.Get(x, y, z)] = true;
                    }
                }
            }

            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                if (!present[kind])
                {
                    failures.Add($"seed={seed}: {Texts.BlockName((BlockKind)kind)} に掘れるブロックがない");
                }
            }

            if (!TerrainGenerator.TryFindSafeSpawn(world, out var spawnX, out var spawnY, out var spawnZ) ||
                new PlayerBody(spawnX, spawnY, spawnZ).OverlapsSolid(world))
            {
                failures.Add($"seed={seed}: 安全なスポーンがない");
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
