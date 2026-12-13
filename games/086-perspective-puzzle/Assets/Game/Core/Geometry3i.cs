using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>3D 整数座標（1 m = <see cref="Meter"/> 単位）。Unity と同じく X = 右、Y = 上、Z = 奥。</summary>
    public readonly struct Vec3i : IEquatable<Vec3i>
    {
        /// <summary>1 m あたりの整数単位。</summary>
        public const int Meter = 4096;

        public Vec3i(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public int X { get; }

        public int Y { get; }

        public int Z { get; }

        public int this[int axis] => axis switch
        {
            0 => X,
            1 => Y,
            2 => Z,
            _ => throw new ArgumentOutOfRangeException(nameof(axis)),
        };

        public long LengthSquared => ((long)X * X) + ((long)Y * Y) + ((long)Z * Z);

        public static Vec3i operator +(Vec3i a, Vec3i b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vec3i operator -(Vec3i a, Vec3i b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static bool operator ==(Vec3i left, Vec3i right) => left.Equals(right);

        public static bool operator !=(Vec3i left, Vec3i right) => !left.Equals(right);

        public static long Dot(Vec3i a, Vec3i b) => ((long)a.X * b.X) + ((long)a.Y * b.Y) + ((long)a.Z * b.Z);

        /// <summary>メートルの値から作る（定義データ用）。</summary>
        public static Vec3i Meters(double x, double y, double z) => new(ToUnits(x), ToUnits(y), ToUnits(z));

        public static int ToUnits(double meters) => (int)Math.Round(meters * Meter, MidpointRounding.AwayFromZero);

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

    /// <summary>軸平行の直方体（閉区間の座標を持つが、重なりは内部どうしが交わるときだけ＝接するのは重ならない）。</summary>
    public readonly struct Box3i : IEquatable<Box3i>
    {
        public Box3i(Vec3i min, Vec3i max)
        {
            if (max.X < min.X || max.Y < min.Y || max.Z < min.Z)
            {
                throw new ArgumentOutOfRangeException(nameof(max), "直方体の最大座標は最小座標以上にしてください。");
            }

            Min = min;
            Max = max;
        }

        public Vec3i Min { get; }

        public Vec3i Max { get; }

        public Vec3i Size => Max - Min;

        public static bool operator ==(Box3i left, Box3i right) => left.Equals(right);

        public static bool operator !=(Box3i left, Box3i right) => !left.Equals(right);

        public static Box3i Cube(Vec3i center, int half) =>
            new(new(center.X - half, center.Y - half, center.Z - half), new(center.X + half, center.Y + half, center.Z + half));

        /// <summary>メートルの最小・最大の角から作る（定義データ用）。</summary>
        public static Box3i Meters(double minX, double minY, double minZ, double maxX, double maxY, double maxZ) =>
            new(Vec3i.Meters(minX, minY, minZ), Vec3i.Meters(maxX, maxY, maxZ));

        /// <summary>内部どうしが交わる（面で接するだけなら false）。</summary>
        public bool Overlaps(Box3i other) =>
            Min.X < other.Max.X && other.Min.X < Max.X
            && Min.Y < other.Max.Y && other.Min.Y < Max.Y
            && Min.Z < other.Max.Z && other.Min.Z < Max.Z;

        /// <summary>X と Z の内部どうしが交わる（上下の積み重ねの判定用）。</summary>
        public bool OverlapsXZ(Box3i other) =>
            Min.X < other.Max.X && other.Min.X < Max.X
            && Min.Z < other.Max.Z && other.Min.Z < Max.Z;

        public Box3i Offset(Vec3i delta) => new(Min + delta, Max + delta);

        public bool Equals(Box3i other) => Min == other.Min && Max == other.Max;

        public override bool Equals(object? obj) => obj is Box3i other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Min, Max);

        public override string ToString() => $"[{Min} - {Max}]";

        public void MixInto(ref StateHash hash)
        {
            Min.MixInto(ref hash);
            Max.MixInto(ref hash);
        }
    }

    /// <summary>視点の角度（<see cref="Trig.FullTurn"/> で 1 周）と視線ベクトル。</summary>
    public static class ViewAngle
    {
        /// <summary>視線ベクトルの長さの目安（<see cref="Trig.One"/>）。位置は e + D·s / One で表す。</summary>
        public const int One = Trig.One;

        /// <summary>見上げ・見下ろしの上限（約 85 度）。</summary>
        public const int MaxPitch = 15474;

        public static int ClampPitch(int pitch) => pitch > MaxPitch ? MaxPitch : pitch < -MaxPitch ? -MaxPitch : pitch;

        public static int NormalizeYaw(int yaw) => Trig.Normalize(yaw);

        public static int Degrees(double degrees) => (int)Math.Round(degrees * Trig.FullTurn / 360.0, MidpointRounding.AwayFromZero);

        /// <summary>角度を度に直す（-180 度より大きく 180 度以下、端数あり）。描画に使う。</summary>
        public static double ToDegreesExact(int angle)
        {
            var normalized = Trig.Normalize(angle);
            if (normalized > Trig.FullTurn / 2)
            {
                normalized -= Trig.FullTurn;
            }

            return normalized * 360.0 / Trig.FullTurn;
        }

        /// <summary>角度を最も近い整数の度に直す（-180 度より大きく 180 度以下）。</summary>
        public static int ToDegrees(int angle)
        {
            var normalized = Trig.Normalize(angle);
            if (normalized > Trig.FullTurn / 2)
            {
                normalized -= Trig.FullTurn;
            }

            return (int)Math.Round(normalized * 360.0 / Trig.FullTurn, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Yaw（0 = +Z、正で右回り）と Pitch（正で見上げ）からの視線。長さはおよそ <see cref="One"/>。
        /// </summary>
        public static Vec3i Direction(int yaw, int pitch)
        {
            var clamped = ClampPitch(pitch);
            var cosP = Trig.Cos(clamped);
            var sinP = Trig.Sin(clamped);
            var x = (int)((long)Trig.Sin(yaw) * cosP / One);
            var z = (int)((long)Trig.Cos(yaw) * cosP / One);
            return new(x, sinP, z);
        }

        /// <summary><paramref name="from"/> から <paramref name="to"/> を見る Yaw と Pitch。</summary>
        public static void LookAt(Vec3i from, Vec3i to, out int yaw, out int pitch)
        {
            long dx = to.X - from.X;
            long dy = to.Y - from.Y;
            long dz = to.Z - from.Z;
            yaw = Trig.Atan2(dx, dz, 0);
            var horizontal = IntMath.Sqrt((dx * dx) + (dz * dz));
            var raw = Trig.Atan2(dy, horizontal, 0);
            if (raw >= Trig.FullTurn / 2)
            {
                raw -= Trig.FullTurn;
            }

            pitch = ClampPitch(raw);
        }
    }
}
