using System;

namespace Game.Core
{
    /// <summary>ブロックの種類。空気はブロックではない（0）。6 種が置ける・掘れる対象。</summary>
    public enum BlockKind : byte
    {
        Air = 0,
        Grass = 1,
        Dirt = 2,
        Stone = 3,
        Log = 4,
        Leaves = 5,
        Sand = 6,
    }

    /// <summary>面の向き。値は法線の軸と符号を表す。</summary>
    public enum FaceDirection
    {
        PositiveX = 0,
        NegativeX = 1,
        PositiveY = 2,
        NegativeY = 3,
        PositiveZ = 4,
        NegativeZ = 5,
    }

    /// <summary>
    /// ブロックとテクスチャアトラスの対応。アトラスは 4 列 × 2 行のタイルで、
    /// タイル番号は左上から右へ数える。描画（Unity 層）のアトラス生成もこの表を読む。
    /// </summary>
    public static class BlockTiles
    {
        public const int AtlasColumns = 4;
        public const int AtlasRows = 2;
        public const int TileCount = AtlasColumns * AtlasRows;

        // タイル番号: 0 草の上面 / 1 草の側面 / 2 土 / 3 石 / 4 原木の側面 / 5 原木の断面 / 6 葉 / 7 砂
        public const int GrassTop = 0;
        public const int GrassSide = 1;
        public const int Dirt = 2;
        public const int Stone = 3;
        public const int LogSide = 4;
        public const int LogEnd = 5;
        public const int Leaves = 6;
        public const int Sand = 7;

        /// <summary>置けるブロックの種類の数（空気を除く）。</summary>
        public const int KindCount = 6;

        public static bool IsPlaceable(BlockKind kind) =>
            kind >= BlockKind.Grass && kind <= BlockKind.Sand;

        /// <summary>その面に貼るタイル番号。</summary>
        public static int TileOf(BlockKind kind, FaceDirection face)
        {
            switch (kind)
            {
                case BlockKind.Grass:
                    if (face == FaceDirection.PositiveY) { return GrassTop; }
                    return face == FaceDirection.NegativeY ? Dirt : GrassSide;
                case BlockKind.Dirt:
                    return Dirt;
                case BlockKind.Stone:
                    return Stone;
                case BlockKind.Log:
                    return face == FaceDirection.PositiveY || face == FaceDirection.NegativeY ? LogEnd : LogSide;
                case BlockKind.Leaves:
                    return Leaves;
                case BlockKind.Sand:
                    return Sand;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "空気にはタイルがありません。");
            }
        }

        /// <summary>面の向きの法線（単位ベクトル）。</summary>
        public static void Normal(FaceDirection face, out int x, out int y, out int z)
        {
            x = 0;
            y = 0;
            z = 0;
            switch (face)
            {
                case FaceDirection.PositiveX: x = 1; break;
                case FaceDirection.NegativeX: x = -1; break;
                case FaceDirection.PositiveY: y = 1; break;
                case FaceDirection.NegativeY: y = -1; break;
                case FaceDirection.PositiveZ: z = 1; break;
                case FaceDirection.NegativeZ: z = -1; break;
                default: throw new ArgumentOutOfRangeException(nameof(face), face, "面の向きが不正です。");
            }
        }

        /// <summary>法線から面の向きへ。単位軸ベクトルでなければ例外。</summary>
        public static FaceDirection FromNormal(int x, int y, int z)
        {
            if (x == 1 && y == 0 && z == 0) { return FaceDirection.PositiveX; }
            if (x == -1 && y == 0 && z == 0) { return FaceDirection.NegativeX; }
            if (x == 0 && y == 1 && z == 0) { return FaceDirection.PositiveY; }
            if (x == 0 && y == -1 && z == 0) { return FaceDirection.NegativeY; }
            if (x == 0 && y == 0 && z == 1) { return FaceDirection.PositiveZ; }
            if (x == 0 && y == 0 && z == -1) { return FaceDirection.NegativeZ; }
            throw new ArgumentException($"法線 ({x}, {y}, {z}) は単位軸ベクトルではありません。");
        }
    }
}
