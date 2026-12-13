using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>掴んだときに決めた見かけの比（半辺 h0 を距離 s0 で見た）。距離 s での半辺は floor(h0·s / s0)。</summary>
    public readonly struct Grip : IEquatable<Grip>
    {
        public Grip(int half, int distance)
        {
            if (half <= 0 || distance <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(half), "見かけの比は正の値にしてください。");
            }

            Half = half;
            Distance = distance;
        }

        public int Half { get; }

        public int Distance { get; }

        public static bool operator ==(Grip left, Grip right) => left.Equals(right);

        public static bool operator !=(Grip left, Grip right) => !left.Equals(right);

        public int HalfAt(long distance) => (int)((long)Half * distance / Distance);

        /// <summary>半辺が <paramref name="half"/> 以上になる最小の距離。</summary>
        public long DistanceForAtLeast(int half) => CeilDiv((long)half * Distance, Half);

        /// <summary>半辺が <paramref name="half"/> 以下に収まる最大の距離。</summary>
        public long DistanceForAtMost(int half) => (((long)half + 1) * Distance - 1) / Half;

        public bool Equals(Grip other) => Half == other.Half && Distance == other.Distance;

        public override bool Equals(object? obj) => obj is Grip other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Half, Distance);

        private static long CeilDiv(long a, long b) => a >= 0 ? (a + b - 1) / b : -(-a / b);
    }

    public enum HoldStatus
    {
        /// <summary>置ける姿勢が見つかった。</summary>
        Ok,

        /// <summary>手前の限界の時点ですでに何かに食い込む（壁に顔を寄せた・足元を真下に見た）。</summary>
        Blocked,

        /// <summary>大きさの上限・下限と距離の限界を同時に満たせない。</summary>
        OutOfRange,
    }

    /// <summary>保持の解。<see cref="Distance"/> は視線上の距離（e + D·s / One の s）。</summary>
    public readonly struct HoldPose
    {
        public HoldPose(HoldStatus status, long distance, Box3i box, bool limitedByObstacle)
        {
            Status = status;
            Distance = distance;
            Box = box;
            LimitedByObstacle = limitedByObstacle;
        }

        public HoldStatus Status { get; }

        public long Distance { get; }

        public Box3i Box { get; }

        /// <summary>奥の何かに触れて止まった（false なら大きさか距離の上限で止まった）。</summary>
        public bool LimitedByObstacle { get; }

        public bool IsOk => Status == HoldStatus.Ok;
    }

    /// <summary>
    /// 掴んだ箱を視線上に置く厳密解。箱は視線上を手前から奥へ、見かけの比を保ったまま大きくなりながら進み、
    /// 何かに最初に触れる直前（接するのは可）で止まる。
    /// 各障害物と重なる距離の範囲は、軸ごとの一次不等式から整数の範囲として厳密に求める。
    /// </summary>
    public static class HoldSolver
    {
        private const long N = ViewAngle.One;

        /// <summary>
        /// 視点 <paramref name="eye"/> から視線 <paramref name="direction"/> の向きに箱を置く。
        /// <paramref name="body"/>（プレイヤーの体）からは押し出した位置から進め、<paramref name="obstacles"/> には食い込まない。
        /// </summary>
        public static HoldPose Solve(
            Vec3i eye,
            Vec3i direction,
            Grip grip,
            Box3i body,
            IReadOnlyList<Box3i> obstacles,
            PerspectiveConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (obstacles == null)
            {
                throw new ArgumentNullException(nameof(obstacles));
            }

            var low = Math.Max(config.NearDistance, grip.DistanceForAtLeast(config.MinHalf));
            var high = Math.Min(config.FarDistance, grip.DistanceForAtMost(config.MaxHalf));
            if (low > high)
            {
                return new(HoldStatus.OutOfRange, low, default, false);
            }

            // 箱は目から視線に沿って進む。体と重なる間は数えず、体を抜けた所（start）から先で何かを通り抜けてはいけない。
            // 最小の大きさ・手前の限界（low）に届くまでの区間も、通り抜けの判定には含める。
            long start = 1;
            if (OverlapRange(eye, direction, grip, body, out var bodyLow, out var bodyHigh) && bodyLow <= 1)
            {
                // 見かけの比が大きすぎると、箱はどこまで進めても目を含んだまま体から抜けない。
                if (bodyHigh >= high)
                {
                    return new(HoldStatus.Blocked, high, default, false);
                }

                start = bodyHigh + 1;
            }

            low = Math.Max(low, start);
            var end = high;
            var limited = false;
            for (var i = 0; i < obstacles.Count; i++)
            {
                if (!OverlapRange(eye, direction, grip, obstacles[i], out var from, out var to) || to < start)
                {
                    continue;
                }

                if (from <= low)
                {
                    return new(HoldStatus.Blocked, low, BoxAt(eye, direction, grip, low), false);
                }

                if (from - 1 < end)
                {
                    end = from - 1;
                    limited = true;
                }
                else if (from - 1 == end)
                {
                    limited = true;
                }
            }

            var box = BoxAt(eye, direction, grip, end);
            for (var i = 0; i < obstacles.Count; i++)
            {
                if (box.Overlaps(obstacles[i]))
                {
                    throw new InvalidOperationException($"丸めた箱 {box} が障害物 {obstacles[i]} に食い込みました。");
                }
            }

            return new(HoldStatus.Ok, end, box, limited);
        }

        /// <summary>視線上の距離 s での箱（中心は四捨五入、半辺は切り捨て）。</summary>
        public static Box3i BoxAt(Vec3i eye, Vec3i direction, Grip grip, long distance)
        {
            var center = new Vec3i(
                eye.X + RoundDiv(direction.X * distance, N),
                eye.Y + RoundDiv(direction.Y * distance, N),
                eye.Z + RoundDiv(direction.Z * distance, N));
            return Box3i.Cube(center, grip.HalfAt(distance));
        }

        /// <summary>
        /// 丸める前の箱（中心 e + D·s/N、半辺 h0·s/s0）が <paramref name="obstacle"/> と重なる整数の距離の範囲 [from, to]。
        /// 範囲は 1 つの区間になる（各軸の条件が半直線なので）。重ならなければ false。
        /// </summary>
        public static bool OverlapRange(Vec3i eye, Vec3i direction, Grip grip, Box3i obstacle, out long from, out long to)
        {
            from = 0;
            to = long.MaxValue;
            for (var axis = 0; axis < 3; axis++)
            {
                // 箱の上端 > 障害物の下端：(N·s0·e + s0·D·s + N·h0·s) > N·s0·min
                if (!Constrain(((long)grip.Distance * direction[axis]) + (N * grip.Half), N * grip.Distance * ((long)obstacle.Min[axis] - eye[axis]), ref from, ref to))
                {
                    return false;
                }

                // 箱の下端 < 障害物の上端：(N·s0·e + s0·D·s − N·h0·s) < N·s0·max ⇔ −(s0·D − N·h0)·s > −N·s0·(max − e)
                if (!Constrain(-(((long)grip.Distance * direction[axis]) - (N * grip.Half)), -(N * grip.Distance * ((long)obstacle.Max[axis] - eye[axis])), ref from, ref to))
                {
                    return false;
                }
            }

            return from <= to;
        }

        /// <summary>丸める前の箱が距離 s で障害物と重なるか（参照・検算用）。</summary>
        public static bool OverlapsAt(Vec3i eye, Vec3i direction, Grip grip, Box3i obstacle, long distance)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                // 両辺を N·s0 倍した値で比べる。
                var center = (N * grip.Distance * eye[axis]) + ((long)grip.Distance * direction[axis] * distance);
                var half = N * grip.Half * distance;
                var min = N * grip.Distance * obstacle.Min[axis];
                var max = N * grip.Distance * obstacle.Max[axis];
                if (!(center - half < max && center + half > min))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>整数 s について a·s &gt; b を課す。</summary>
        private static bool Constrain(long a, long b, ref long from, ref long to)
        {
            if (a == 0)
            {
                return 0 > b;
            }

            if (a > 0)
            {
                // s > b / a ⇔ s ≥ floor(b / a) + 1
                var bound = FloorDiv(b, a) + 1;
                if (bound > from)
                {
                    from = bound;
                }
            }
            else
            {
                // s < b / a（a < 0）⇔ s ≤ ceil(b / a) − 1
                var bound = CeilDiv(b, a) - 1;
                if (bound < to)
                {
                    to = bound;
                }
            }

            return true;
        }

        private static long FloorDiv(long a, long b)
        {
            var q = a / b;
            return (a % b != 0) && ((a < 0) != (b < 0)) ? q - 1 : q;
        }

        private static long CeilDiv(long a, long b)
        {
            var q = a / b;
            return (a % b != 0) && ((a < 0) == (b < 0)) ? q + 1 : q;
        }

        private static int RoundDiv(long a, long b)
        {
            var q = FloorDiv((2 * a) + b, 2 * b);
            return (int)q;
        }
    }
}
