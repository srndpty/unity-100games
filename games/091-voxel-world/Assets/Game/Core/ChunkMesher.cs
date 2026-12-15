using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// チャンク 1 つ分のメッシュデータ（Unity 非依存）。座標はブロック単位の整数
    /// （1 ブロック = <see cref="VoxelConfig.UnitsPerBlock"/>）で、ワールド原点からの絶対座標。
    /// UV はアトラス全体を 256 とした整数。明暗は面の向きで決まる 0..255。
    /// </summary>
    public sealed class MeshData
    {
        internal MeshData(int[] positions, int[] normals, int[] uvs, byte[] shades, int[] indices)
        {
            Positions = positions;
            Normals = normals;
            Uvs = uvs;
            Shades = shades;
            Indices = indices;
        }

        /// <summary>頂点座標（x, y, z の繰り返し）。</summary>
        public IReadOnlyList<int> Positions { get; }

        /// <summary>頂点法線（x, y, z の繰り返し、単位軸ベクトル）。</summary>
        public IReadOnlyList<int> Normals { get; }

        /// <summary>UV（u, v の繰り返し。0..256、アトラスの左下が原点）。</summary>
        public IReadOnlyList<int> Uvs { get; }

        /// <summary>頂点ごとの明暗（0..255）。</summary>
        public IReadOnlyList<byte> Shades { get; }

        public IReadOnlyList<int> Indices { get; }

        public int VertexCount => Positions.Count / 3;

        public int FaceCount => Indices.Count / 6;
    }

    /// <summary>
    /// チャンクメッシュ生成。ボクセルデータ（<see cref="VoxelWorld"/>）とは分離した純粋関数で、
    /// 隣が空気（またはワールドの外）の面だけを出す（可視面のみ描画）。
    /// 隣接チャンクのブロックも読むので、境界の面は両側で正しく消える。
    /// </summary>
    public static class ChunkMesher
    {
        // 面ごとの接線軸。u × v = 法線 になる組で、側面は v が上を向く（テクスチャが回らない）。
        // 添字は FaceDirection の値。
        private static readonly int[,] _uAxis =
        {
            { 0, 0, -1 }, // +X
            { 0, 0, 1 }, // -X
            { 1, 0, 0 }, // +Y
            { 1, 0, 0 }, // -Y
            { 1, 0, 0 }, // +Z
            { -1, 0, 0 }, // -Z
        };

        private static readonly int[,] _vAxis =
        {
            { 0, 1, 0 },
            { 0, 1, 0 },
            { 0, 0, -1 },
            { 0, 0, 1 },
            { 0, 1, 0 },
            { 0, 1, 0 },
        };

        private static readonly byte[] _shades = { 200, 200, 255, 140, 170, 170 };

        /// <summary>面の向きごとの明暗（0..255）。</summary>
        public static byte ShadeOf(FaceDirection face) => _shades[(int)face];

        public static MeshData Build(VoxelWorld world, ChunkCoord chunk)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            if (!VoxelWorld.ContainsChunk(chunk))
            {
                throw new ArgumentOutOfRangeException(nameof(chunk), chunk, "チャンクがワールドの外です。");
            }

            var positions = new List<int>();
            var normals = new List<int>();
            var uvs = new List<int>();
            var shades = new List<byte>();
            var indices = new List<int>();
            var baseX = chunk.X * VoxelWorld.ChunkSize;
            var baseY = chunk.Y * VoxelWorld.ChunkSize;
            var baseZ = chunk.Z * VoxelWorld.ChunkSize;
            for (var y = baseY; y < baseY + VoxelWorld.ChunkSize; y++)
            {
                for (var z = baseZ; z < baseZ + VoxelWorld.ChunkSize; z++)
                {
                    for (var x = baseX; x < baseX + VoxelWorld.ChunkSize; x++)
                    {
                        var kind = world.Get(x, y, z);
                        if (kind == BlockKind.Air) { continue; }
                        for (var face = 0; face < 6; face++)
                        {
                            BlockTiles.Normal((FaceDirection)face, out var nx, out var ny, out var nz);
                            if (world.IsSolid(x + nx, y + ny, z + nz)) { continue; }
                            AddFace(positions, normals, uvs, shades, indices, x, y, z, kind, (FaceDirection)face);
                        }
                    }
                }
            }

            return new MeshData(positions.ToArray(), normals.ToArray(), uvs.ToArray(), shades.ToArray(), indices.ToArray());
        }

        /// <summary>全チャンクの面数の合計（参照実装との照合や記録用）。</summary>
        public static int CountAllFaces(VoxelWorld world)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            var total = 0;
            for (var cy = 0; cy < VoxelWorld.ChunksY; cy++)
            {
                for (var cz = 0; cz < VoxelWorld.ChunksZ; cz++)
                {
                    for (var cx = 0; cx < VoxelWorld.ChunksX; cx++)
                    {
                        total += Build(world, new ChunkCoord(cx, cy, cz)).FaceCount;
                    }
                }
            }

            return total;
        }

        private static void AddFace(
            List<int> positions, List<int> normals, List<int> uvs, List<byte> shades, List<int> indices,
            int x, int y, int z, BlockKind kind, FaceDirection face)
        {
            BlockTiles.Normal(face, out var nx, out var ny, out var nz);
            var ux = _uAxis[(int)face, 0];
            var uy = _uAxis[(int)face, 1];
            var uz = _uAxis[(int)face, 2];
            var vx = _vAxis[(int)face, 0];
            var vy = _vAxis[(int)face, 1];
            var vz = _vAxis[(int)face, 2];
            // 面の左下の隅（u・v の向きに進む前の点）。法線の軸は面の側、接線の軸は進む向きの反対側。
            var cornerX = x + (nx > 0 ? 1 : 0) + (ux < 0 ? 1 : 0) + (vx < 0 ? 1 : 0);
            var cornerY = y + (ny > 0 ? 1 : 0) + (uy < 0 ? 1 : 0) + (vy < 0 ? 1 : 0);
            var cornerZ = z + (nz > 0 ? 1 : 0) + (uz < 0 ? 1 : 0) + (vz < 0 ? 1 : 0);
            var tile = BlockTiles.TileOf(kind, face);
            var tileU = (tile % BlockTiles.AtlasColumns) * (256 / BlockTiles.AtlasColumns);
            var tileV = (BlockTiles.AtlasRows - 1 - (tile / BlockTiles.AtlasColumns)) * (256 / BlockTiles.AtlasRows);
            var tileWidth = 256 / BlockTiles.AtlasColumns;
            var tileHeight = 256 / BlockTiles.AtlasRows;
            var first = positions.Count / 3;
            for (var i = 0; i < 4; i++)
            {
                var alongU = i == 1 || i == 2 ? 1 : 0;
                var alongV = i >= 2 ? 1 : 0;
                positions.Add((cornerX + (ux * alongU) + (vx * alongV)) * VoxelConfig.UnitsPerBlock);
                positions.Add((cornerY + (uy * alongU) + (vy * alongV)) * VoxelConfig.UnitsPerBlock);
                positions.Add((cornerZ + (uz * alongU) + (vz * alongV)) * VoxelConfig.UnitsPerBlock);
                normals.Add(nx);
                normals.Add(ny);
                normals.Add(nz);
                uvs.Add(tileU + (alongU * tileWidth));
                uvs.Add(tileV + (alongV * tileHeight));
                shades.Add(_shades[(int)face]);
            }

            indices.Add(first);
            indices.Add(first + 1);
            indices.Add(first + 2);
            indices.Add(first);
            indices.Add(first + 2);
            indices.Add(first + 3);
        }
    }
}
