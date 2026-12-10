using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 3D 整数座標・ベクトル（1m = <see cref="Meter"/> = 4096 単位）。
    /// Unity のワールド座標と同じく X=右、Y=上（高さ）、Z=コース進行方向（下り）。
    /// </summary>
    public readonly struct Vec3i : IEquatable<Vec3i>
    {
        /// <summary>1 メートルあたりの整数単位数（2^12）。</summary>
        public const int Meter = 4096;

        /// <summary>正規化ベクトルの 1.0（<see cref="Trig.One"/> = 2^14 と同一）。</summary>
        public const int NormalOne = Trig.One;

        public Vec3i(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public int X { get; }

        public int Y { get; }

        public int Z { get; }

        public static Vec3i Zero => new(0, 0, 0);

        public static Vec3i UpNormal => new(0, NormalOne, 0);

        public long LengthSquared => ((long)X * X) + ((long)Y * Y) + ((long)Z * Z);

        public int Length => (int)IntMath.Sqrt(LengthSquared);

        public long HorizontalLengthSquared => ((long)X * X) + ((long)Z * Z);

        public int HorizontalLength => (int)IntMath.Sqrt(HorizontalLengthSquared);

        public static Vec3i operator +(Vec3i a, Vec3i b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vec3i operator -(Vec3i a, Vec3i b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static Vec3i operator -(Vec3i a) => new(-a.X, -a.Y, -a.Z);

        public static bool operator ==(Vec3i left, Vec3i right) => left.Equals(right);

        public static bool operator !=(Vec3i left, Vec3i right) => !left.Equals(right);

        public static long Dot(Vec3i a, Vec3i b) =>
            ((long)a.X * b.X) + ((long)a.Y * b.Y) + ((long)a.Z * b.Z);

        /// <summary>
        /// 任意ベクトルを長さ <see cref="NormalOne"/>（Q14）へ正規化する。
        /// ゼロベクトルの場合は <paramref name="fallback"/> を返す。
        /// </summary>
        public static Vec3i NormalizeQ14(long x, long y, long z, Vec3i fallback)
        {
            while (Math.Abs(x) > (1L << 20) || Math.Abs(y) > (1L << 20) || Math.Abs(z) > (1L << 20))
            {
                x >>= 1;
                y >>= 1;
                z >>= 1;
            }

            var lenSq = (x * x) + (y * y) + (z * z);
            if (lenSq == 0)
            {
                return fallback;
            }

            // 精度を保つため 2^10 倍してから平方根を取る。
            const int scaleBits = 10;
            var mag = IntMath.Sqrt(lenSq << (2 * scaleBits));
            if (mag == 0)
            {
                return fallback;
            }

            return new Vec3i(
                IntMath.RoundDiv((x * NormalOne) << scaleBits, mag),
                IntMath.RoundDiv((y * NormalOne) << scaleBits, mag),
                IntMath.RoundDiv((z * NormalOne) << scaleBits, mag));
        }

        /// <summary>
        /// 水平 Yaw 角（0 = +Z 前方、正 = +X 右回り）から水平単位ベクトル（Q14）を返す。
        /// </summary>
        public static Vec3i HorizontalForwardQ14(int yaw) =>
            new(Trig.Sin(yaw), 0, Trig.Cos(yaw));

        /// <summary>
        /// 角度を [-HalfTurn, +HalfTurn) の符号付き角度へ正規化する。
        /// </summary>
        public static int NormalizeSignedAngle(int angle)
        {
            var normalized = Trig.Normalize(angle);
            return normalized >= Trig.FullTurn / 2 ? normalized - Trig.FullTurn : normalized;
        }

        /// <summary>
        /// 角度の 0（水平・正面）からの絶対誤差（0〜HalfTurn）。
        /// </summary>
        public static int AngleErrorFromZero(int angle) => Math.Abs(NormalizeSignedAngle(angle));

        public bool Equals(Vec3i other) => X == other.X && Y == other.Y && Z == other.Z;

        public override bool Equals(object? obj) => obj is Vec3i other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        public override string ToString() => $"({X}, {Y}, {Z})";

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(X);
            hash.Mix(Y);
            hash.Mix(Z);
        }
    }
}
