using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 3D 整数座標（1m = <see cref="Units.Tile"/> = 256 単位）。
    /// X が東（右）、Y が北（奥）、Z が高さ（上）を表す。
    /// </summary>
    public readonly struct Vec3i : IEquatable<Vec3i>
    {
        public Vec3i(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public int X { get; }

        public int Y { get; }

        public int Z { get; }

        public Vec2i XY => new(X, Y);

        public long LengthSquared => ((long)X * X) + ((long)Y * Y) + ((long)Z * Z);

        public static Vec3i Zero => new(0, 0, 0);

        public static Vec3i operator +(Vec3i a, Vec3i b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vec3i operator -(Vec3i a, Vec3i b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static bool operator ==(Vec3i left, Vec3i right) => left.Equals(right);

        public static bool operator !=(Vec3i left, Vec3i right) => !left.Equals(right);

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

    /// <summary>3D 軸平行直方体（閉区間 [Min, Max]）。遮蔽物およびヒットボックスの判定に使う。</summary>
    public readonly struct Box3i : IEquatable<Box3i>
    {
        public Box3i(int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
        {
            if (maxX < minX || maxY < minY || maxZ < minZ)
            {
                throw new ArgumentOutOfRangeException(nameof(maxX), "直方体の最大座標は最小座標以上にしてください。");
            }

            MinX = minX;
            MinY = minY;
            MinZ = minZ;
            MaxX = maxX;
            MaxY = maxY;
            MaxZ = maxZ;
        }

        public int MinX { get; }

        public int MinY { get; }

        public int MinZ { get; }

        public int MaxX { get; }

        public int MaxY { get; }

        public int MaxZ { get; }

        public Vec3i Center => new((MinX + MaxX) / 2, (MinY + MaxY) / 2, (MinZ + MaxZ) / 2);

        public static Box3i FromCenterXY(int centerX, int centerY, int halfWidth, int minZ, int maxZ) =>
            new(centerX - halfWidth, centerY - halfWidth, minZ, centerX + halfWidth, centerY + halfWidth, maxZ);

        public bool Contains(Vec3i point) =>
            point.X >= MinX && point.X <= MaxX
            && point.Y >= MinY && point.Y <= MaxY
            && point.Z >= MinZ && point.Z <= MaxZ;

        public static bool operator ==(Box3i left, Box3i right) => left.Equals(right);

        public static bool operator !=(Box3i left, Box3i right) => !left.Equals(right);

        public bool Equals(Box3i other) =>
            MinX == other.MinX && MinY == other.MinY && MinZ == other.MinZ
            && MaxX == other.MaxX && MaxY == other.MaxY && MaxZ == other.MaxZ;

        public override bool Equals(object? obj) => obj is Box3i other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(MinX, MinY, MinZ, MaxX, MaxY, MaxZ);
    }

    /// <summary>3D の視点角度（Yaw / Pitch）と方向ベクトルの整数演算。</summary>
    public static class Angle3i
    {
        /// <summary>1 度あたりの整数角度単位（65536 / 360 ≒ 182.044）。</summary>
        public const int MaxPitch = 14563; // 約 80 度

        public static int ClampPitch(int pitch)
        {
            if (pitch > MaxPitch) { return MaxPitch; }
            if (pitch < -MaxPitch) { return -MaxPitch; }
            return pitch;
        }

        public static int DegreesToUnits(int degrees) => (int)((long)degrees * Trig.FullTurn / 360);

        /// <summary>符号付き最小角度差 [-FullTurn/2, FullTurn/2)。</summary>
        public static int ShortestDelta(int fromYaw, int toYaw)
        {
            var diff = Trig.Normalize(toYaw - fromYaw);
            if (diff >= Trig.FullTurn / 2) { diff -= Trig.FullTurn; }
            return diff;
        }

        /// <summary>Yaw / Pitch から長さ <see cref="Trig.One"/> (16384) 相当の整数方向ベクトルを得る。</summary>
        public static Vec3i Direction(int yaw, int pitch)
        {
            var clampedPitch = ClampPitch(pitch);
            var cosP = Trig.Cos(clampedPitch);
            var sinP = Trig.Sin(clampedPitch);
            var dx = (int)((long)Trig.Cos(yaw) * cosP / Trig.One);
            var dy = (int)((long)Trig.Sin(yaw) * cosP / Trig.One);
            return new(dx, dy, sinP);
        }

        /// <summary>原点から終点へ向かう方向の Yaw / Pitch を算出する。</summary>
        public static void LookAt(Vec3i from, Vec3i to, int fallbackYaw, out int yaw, out int pitch)
        {
            var dx = (long)to.X - from.X;
            var dy = (long)to.Y - from.Y;
            var dz = (long)to.Z - from.Z;
            yaw = Trig.Atan2(dy, dx, fallbackYaw);
            var horiz = IntMath.Sqrt((dx * dx) + (dy * dy));
            if (horiz == 0 && dz == 0)
            {
                pitch = 0;
                return;
            }

            var rawPitch = Trig.Atan2(dz, horiz, 0);
            if (rawPitch >= Trig.FullTurn / 2) { rawPitch -= Trig.FullTurn; }
            pitch = ClampPitch(rawPitch);
        }
    }
}
