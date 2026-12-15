using System;

namespace Game.Core
{
    /// <summary>レイキャストの結果。当たったブロックと、入った面の法線。</summary>
    public readonly struct RayHit
    {
        public RayHit(int x, int y, int z, int normalX, int normalY, int normalZ, int distanceUnits)
        {
            X = x;
            Y = y;
            Z = z;
            NormalX = normalX;
            NormalY = normalY;
            NormalZ = normalZ;
            DistanceUnits = distanceUnits;
        }

        public int X { get; }

        public int Y { get; }

        public int Z { get; }

        /// <summary>入った面の法線（単位軸ベクトル）。始点が固体の中なら 0。</summary>
        public int NormalX { get; }

        public int NormalY { get; }

        public int NormalZ { get; }

        /// <summary>始点から当たった面までの距離（単位）。</summary>
        public int DistanceUnits { get; }

        /// <summary>設置先（当たったブロックの法線側の隣）。</summary>
        public void Adjacent(out int x, out int y, out int z)
        {
            x = X + NormalX;
            y = Y + NormalY;
            z = Z + NormalZ;
        }
    }

    /// <summary>
    /// ボクセルに対するレイキャスト（DDA）。始点は単位座標、向きは Q14 の整数ベクトル
    /// （<see cref="IntGeometry.Trig.One"/> が 1.0）。距離の比較は分数の交差乗算で厳密に行い、
    /// 浮動小数点を使わない。面の境界ちょうどで軸が同点のときは X → Y → Z の順に進む。
    /// </summary>
    public static class VoxelRaycast
    {
        public static bool Cast(
            VoxelWorld world,
            int originX, int originY, int originZ,
            int directionX, int directionY, int directionZ,
            int maxDistanceUnits,
            out RayHit hit)
        {
            if (world == null) { throw new ArgumentNullException(nameof(world)); }
            if (directionX == 0 && directionY == 0 && directionZ == 0)
            {
                throw new ArgumentException("向きが 0 です。", nameof(directionX));
            }

            if (maxDistanceUnits < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDistanceUnits));
            }

            hit = default;
            var blockX = FloorDiv(originX, VoxelConfig.UnitsPerBlock);
            var blockY = FloorDiv(originY, VoxelConfig.UnitsPerBlock);
            var blockZ = FloorDiv(originZ, VoxelConfig.UnitsPerBlock);
            if (world.IsSolid(blockX, blockY, blockZ))
            {
                hit = new RayHit(blockX, blockY, blockZ, 0, 0, 0, 0);
                return true;
            }

            // 軸ごとに、次に境界へ当たるまでの距離を分数 num/den（単位）で持つ。
            // 位置 = 始点 + 向き * 距離 / Trig.One なので、境界までの距離は
            // (境界 - 始点) * Trig.One / 向き。
            var stepX = Math.Sign(directionX);
            var stepY = Math.Sign(directionY);
            var stepZ = Math.Sign(directionZ);
            var numX = BoundaryDistance(originX, blockX, stepX);
            var numY = BoundaryDistance(originY, blockY, stepY);
            var numZ = BoundaryDistance(originZ, blockZ, stepZ);
            var denX = Math.Abs((long)directionX);
            var denY = Math.Abs((long)directionY);
            var denZ = Math.Abs((long)directionZ);
            var cell = (long)VoxelConfig.UnitsPerBlock * IntGeometry.Trig.One;
            while (true)
            {
                // 一番近い境界を選ぶ。同点は X → Y → Z。
                var axis = 0;
                if (IsCloser(numY, denY, numX, denX)) { axis = 1; }
                if (axis == 0)
                {
                    if (IsCloser(numZ, denZ, numX, denX)) { axis = 2; }
                }
                else if (IsCloser(numZ, denZ, numY, denY))
                {
                    axis = 2;
                }

                long num;
                long den;
                int normalX = 0;
                int normalY = 0;
                int normalZ = 0;
                if (axis == 0)
                {
                    num = numX;
                    den = denX;
                    blockX += stepX;
                    normalX = -stepX;
                    numX += cell;
                }
                else if (axis == 1)
                {
                    num = numY;
                    den = denY;
                    blockY += stepY;
                    normalY = -stepY;
                    numY += cell;
                }
                else
                {
                    num = numZ;
                    den = denZ;
                    blockZ += stepZ;
                    normalZ = -stepZ;
                    numZ += cell;
                }

                if (den == 0) { return false; }
                // 距離 num/den が上限を超えたら終わり（ちょうどは当たる）。
                if (num > (long)maxDistanceUnits * den) { return false; }
                if (world.IsSolid(blockX, blockY, blockZ))
                {
                    hit = new RayHit(blockX, blockY, blockZ, normalX, normalY, normalZ, (int)(num / den));
                    return true;
                }
            }
        }

        /// <summary>分数 a/b が c/d より小さいか。分母 0（その軸に進まない）は無限大として扱う。</summary>
        private static bool IsCloser(long numA, long denA, long numB, long denB)
        {
            if (denA == 0) { return false; }
            if (denB == 0) { return true; }
            return numA * denB < numB * denA;
        }

        /// <summary>始点から次の境界までの距離の分子（分母は向きの絶対値）。</summary>
        private static long BoundaryDistance(int origin, int block, int step)
        {
            if (step > 0)
            {
                var boundary = (block + 1) * VoxelConfig.UnitsPerBlock;
                return (long)(boundary - origin) * IntGeometry.Trig.One;
            }

            if (step < 0)
            {
                var boundary = block * VoxelConfig.UnitsPerBlock;
                return (long)(origin - boundary) * IntGeometry.Trig.One;
            }

            return 0;
        }

        private static int FloorDiv(int value, int divisor) =>
            value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);
    }
}
