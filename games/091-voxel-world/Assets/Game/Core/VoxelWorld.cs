using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>チャンクの座標（ワールド内の位置）。</summary>
    public readonly struct ChunkCoord : IEquatable<ChunkCoord>
    {
        public ChunkCoord(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public int X { get; }

        public int Y { get; }

        public int Z { get; }

        public static bool operator ==(ChunkCoord left, ChunkCoord right) => left.Equals(right);

        public static bool operator !=(ChunkCoord left, ChunkCoord right) => !left.Equals(right);

        public bool Equals(ChunkCoord other) => X == other.X && Y == other.Y && Z == other.Z;

        public override bool Equals(object? obj) => obj is ChunkCoord other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        public override string ToString() => $"chunk({X}, {Y}, {Z})";
    }

    /// <summary>
    /// ボクセルのデータそのもの。描画（チャンクメッシュ）とは分離し、ここはブロックの配列と
    /// 固体判定・編集・汚れたチャンクの通知だけを持つ。当たり判定・レイキャスト・メッシュ生成は
    /// 全てこの配列を読むので、編集の直後から一致する。
    /// </summary>
    public sealed class VoxelWorld
    {
        public const int ChunkSize = 16;
        public const int ChunksX = 4;
        public const int ChunksY = 2;
        public const int ChunksZ = 4;
        public const int SizeX = ChunkSize * ChunksX;
        public const int SizeY = ChunkSize * ChunksY;
        public const int SizeZ = ChunkSize * ChunksZ;
        public const int BlockCount = SizeX * SizeY * SizeZ;
        public const int ChunkCount = ChunksX * ChunksY * ChunksZ;

        private readonly byte[] _blocks = new byte[BlockCount];
        private uint _hash;
        private bool _hashDirty = true;

        public static bool Contains(int x, int y, int z) =>
            x >= 0 && x < SizeX && y >= 0 && y < SizeY && z >= 0 && z < SizeZ;

        public static bool ContainsChunk(ChunkCoord chunk) =>
            chunk.X >= 0 && chunk.X < ChunksX && chunk.Y >= 0 && chunk.Y < ChunksY && chunk.Z >= 0 && chunk.Z < ChunksZ;

        /// <summary>ブロック座標から、そのブロックを含むチャンク。</summary>
        public static ChunkCoord ChunkOf(int x, int y, int z) =>
            new(x / ChunkSize, y / ChunkSize, z / ChunkSize);

        /// <summary>配列の添字。保存の編集差分のキーにも使う。</summary>
        public static int IndexOf(int x, int y, int z) => x + (SizeX * (z + (SizeZ * y)));

        /// <summary>添字からブロック座標へ（<see cref="IndexOf"/> の逆）。</summary>
        public static void CoordinatesOf(int index, out int x, out int y, out int z)
        {
            x = index % SizeX;
            var rest = index / SizeX;
            z = rest % SizeZ;
            y = rest / SizeZ;
        }

        /// <summary>ワールドの外は空気として読む（境界の面が描かれる）。</summary>
        public BlockKind Get(int x, int y, int z) =>
            Contains(x, y, z) ? (BlockKind)_blocks[IndexOf(x, y, z)] : BlockKind.Air;

        /// <summary>固体か。ワールドの外は固体ではない（境界の壁は自機の移動側で止める）。</summary>
        public bool IsSolid(int x, int y, int z) => Get(x, y, z) != BlockKind.Air;

        /// <summary>
        /// ブロックを書き換え、メッシュを作り直すべきチャンクを <paramref name="dirty"/> に足す。
        /// 汚れるのは、そのブロックを含むチャンクと、チャンク境界に接しているときだけ面で隣り合う
        /// チャンク（角では最大 4 つ）。同じ値への書き換えは何もしない。
        /// </summary>
        /// <returns>実際に変わったか。</returns>
        public bool Set(int x, int y, int z, BlockKind kind, List<ChunkCoord> dirty)
        {
            if (dirty == null) { throw new ArgumentNullException(nameof(dirty)); }
            if (!Contains(x, y, z))
            {
                throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}, {z}) はワールドの外です。");
            }

            var index = IndexOf(x, y, z);
            if (_blocks[index] == (byte)kind) { return false; }
            _blocks[index] = (byte)kind;
            _hashDirty = true;
            AddDirty(dirty, ChunkOf(x, y, z));
            if (x % ChunkSize == 0) { AddDirty(dirty, new ChunkCoord((x / ChunkSize) - 1, y / ChunkSize, z / ChunkSize)); }
            if (x % ChunkSize == ChunkSize - 1) { AddDirty(dirty, new ChunkCoord((x / ChunkSize) + 1, y / ChunkSize, z / ChunkSize)); }
            if (y % ChunkSize == 0) { AddDirty(dirty, new ChunkCoord(x / ChunkSize, (y / ChunkSize) - 1, z / ChunkSize)); }
            if (y % ChunkSize == ChunkSize - 1) { AddDirty(dirty, new ChunkCoord(x / ChunkSize, (y / ChunkSize) + 1, z / ChunkSize)); }
            if (z % ChunkSize == 0) { AddDirty(dirty, new ChunkCoord(x / ChunkSize, y / ChunkSize, (z / ChunkSize) - 1)); }
            if (z % ChunkSize == ChunkSize - 1) { AddDirty(dirty, new ChunkCoord(x / ChunkSize, y / ChunkSize, (z / ChunkSize) + 1)); }
            return true;
        }

        /// <summary>生成時の書き込み（汚れたチャンクを数えない）。</summary>
        internal void SetGenerated(int x, int y, int z, BlockKind kind)
        {
            if (!Contains(x, y, z)) { return; }
            _blocks[IndexOf(x, y, z)] = (byte)kind;
            _hashDirty = true;
        }

        /// <summary>その列（x, z）で一番上にある固体の y。無ければ -1。</summary>
        public int SurfaceY(int x, int z)
        {
            for (var y = SizeY - 1; y >= 0; y--)
            {
                if (IsSolid(x, y, z)) { return y; }
            }

            return -1;
        }

        /// <summary>種類ごとの個数（添字は <see cref="BlockKind"/> の値）。</summary>
        public int[] CountByKind()
        {
            var counts = new int[BlockTiles.KindCount + 1];
            foreach (var block in _blocks)
            {
                counts[block]++;
            }

            return counts;
        }

        /// <summary>世界全体のハッシュ。編集で変わり、保存再読込の照合に使う。</summary>
        public uint Hash()
        {
            if (!_hashDirty) { return _hash; }
            var hash = StateHash.Start();
            hash.Mix(SizeX);
            hash.Mix(SizeY);
            hash.Mix(SizeZ);
            // 4 バイトずつ混ぜる（131072 個でも速い）。
            for (var i = 0; i < _blocks.Length; i += 4)
            {
                hash.Mix(_blocks[i] | (_blocks[i + 1] << 8) | (_blocks[i + 2] << 16) | (_blocks[i + 3] << 24));
            }

            _hash = hash.Value;
            _hashDirty = false;
            return _hash;
        }

        public VoxelWorld Clone()
        {
            var copy = new VoxelWorld();
            Array.Copy(_blocks, copy._blocks, _blocks.Length);
            copy._hash = _hash;
            copy._hashDirty = _hashDirty;
            return copy;
        }

        private static void AddDirty(List<ChunkCoord> dirty, ChunkCoord chunk)
        {
            if (ContainsChunk(chunk) && !dirty.Contains(chunk))
            {
                dirty.Add(chunk);
            }
        }
    }
}
