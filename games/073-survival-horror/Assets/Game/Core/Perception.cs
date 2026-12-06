using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 視線の判定（030 から複製）。2 点を結ぶ閉じた線分が、視線を遮るマス（壁・開いていない扉）の閉じた正方形に 1 点でも触れたら遮られる。
    /// 斜めの角をちょうどかすめる視線は、その角を共有するマスのどれかが遮れば見えない（保守的）。整数だけで判定する。
    /// </summary>
    public static class LineOfSight
    {
        /// <summary>
        /// <paramref name="from"/> から <paramref name="to"/> が見通せるか。<paramref name="ignore"/> のマスは遮らないものとする
        /// （扉や品のマスそのものが見えるかを調べるとき）。
        /// </summary>
        public static bool Clear(ISightGrid grid, Vec2i from, Vec2i to, Cell? ignore = null)
        {
            if (grid == null) { throw new ArgumentNullException(nameof(grid)); }

            // 閉じた正方形 [c·T, (c+1)·T] が x を含む列は floor((x - 1) / T)〜floor(x / T) の範囲にある。
            var fromColumn = Units.FloorDiv(Math.Min(from.X, to.X) - 1, Units.Tile);
            var toColumn = Units.FloorDiv(Math.Max(from.X, to.X), Units.Tile);
            var fromRow = Units.FloorDiv(Math.Min(from.Y, to.Y) - 1, Units.Tile);
            var toRow = Units.FloorDiv(Math.Max(from.Y, to.Y), Units.Tile);
            for (var row = fromRow; row <= toRow; row++)
            {
                for (var column = fromColumn; column <= toColumn; column++)
                {
                    var cell = new Cell(column, row);
                    if (cell != ignore && grid.BlocksSight(column, row) && Touches(from, to, cell.Box)) { return false; }
                }
            }

            return true;
        }

        /// <summary>閉じた線分が閉じた箱に触れるか。</summary>
        public static bool Touches(Vec2i from, Vec2i to, Box box) => Enter(from, to, box, out _, out _);

        /// <summary>
        /// 閉じた線分が閉じた箱に触れるなら、最初に触れる位置の割合（0〜1、<paramref name="numerator"/> / <paramref name="denominator"/>）を返す。
        /// Liang–Barsky の区間を分数のまま比べる。
        /// </summary>
        public static bool Enter(Vec2i from, Vec2i to, Box box, out long numerator, out long denominator)
        {
            long lowNum = 0;
            long lowDen = 1;
            long highNum = 1;
            long highDen = 1;
            var touches = Clip(from.X, to.X, box.Left, box.Right, ref lowNum, ref lowDen, ref highNum, ref highDen)
                && Clip(from.Y, to.Y, box.Bottom, box.Top, ref lowNum, ref lowDen, ref highNum, ref highDen)
                && (lowNum * highDen) <= (highNum * lowDen);
            numerator = lowNum;
            denominator = lowDen;
            return touches;
        }

        private static bool Clip(long a, long b, long min, long max, ref long lowNum, ref long lowDen, ref long highNum, ref long highDen)
        {
            var d = b - a;
            if (d == 0) { return a >= min && a <= max; }
            long lo, hi, den;
            if (d > 0)
            {
                lo = min - a;
                hi = max - a;
                den = d;
            }
            else
            {
                lo = a - max;
                hi = a - min;
                den = -d;
            }

            if (lo * lowDen > lowNum * den)
            {
                lowNum = lo;
                lowDen = den;
            }

            if (hi * highDen < highNum * den)
            {
                highNum = hi;
                highDen = den;
            }

            return true;
        }
    }

    /// <summary>視界の形。視程（単位）と、向きから左右それぞれの角度（<see cref="Trig"/> の角度。半周なら全周）。</summary>
    public readonly struct VisionSpec
    {
        public VisionSpec(int range, int halfAngle)
        {
            if (range < 0) { throw new ArgumentOutOfRangeException(nameof(range), range, "視程は 0 以上にしてください。"); }
            if (halfAngle < 0 || halfAngle > Trig.FullTurn / 2) { throw new ArgumentOutOfRangeException(nameof(halfAngle), halfAngle, "半視野角は 0〜半周にしてください。"); }
            Range = range;
            HalfAngle = halfAngle;
        }

        public int Range { get; }

        public int HalfAngle { get; }
    }

    /// <summary>
    /// 視覚のセンサ（030 から複製）。状態を持たず、判断を知らない。
    /// 見えるのは、距離が視程以下、向きとの角が半視野角以下、かつ視線が遮られていないとき。敵の目とプレイヤーの目の両方に使う。
    /// </summary>
    public static class Vision
    {
        /// <summary>目 <paramref name="eye"/>・向き <paramref name="facing"/> から <paramref name="target"/> が見えるか。</summary>
        public static bool Sees(ISightGrid grid, Vec2i eye, int facing, VisionSpec spec, Vec2i target, Cell? ignore = null)
        {
            var offset = target - eye;
            if (offset.LengthSquared > (long)spec.Range * spec.Range) { return false; }
            return InCone(facing, spec.HalfAngle, offset) && LineOfSight.Clear(grid, eye, target, ignore);
        }

        /// <summary>
        /// 向き <paramref name="facing"/> との角が <paramref name="halfAngle"/> 以下か。角度表の値で cosθ ≥ cos(半視野角) を、
        /// 平方して整数で比べる。重なった点（差 0）はいつも内側。
        /// </summary>
        public static bool InCone(int facing, int halfAngle, Vec2i offset)
        {
            if (offset.IsZero || halfAngle >= Trig.FullTurn / 2) { return true; }
            var dot = ((long)Trig.Cos(facing) * offset.X) + ((long)Trig.Sin(facing) * offset.Y);
            var c = (long)Trig.Cos(halfAngle);
            var lhs = dot * dot;
            var rhs = c * c * offset.LengthSquared;
            return c >= 0 ? dot >= 0 && lhs >= rhs : dot >= 0 || lhs <= rhs;
        }

        /// <summary>扇の <paramref name="index"/> 本目（全 <paramref name="count"/> 本）の光線の向き。両端は視野の端。</summary>
        public static int FanAngle(int facing, int halfAngle, int index, int count)
        {
            if (count < 2) { throw new ArgumentOutOfRangeException(nameof(count), count, "光線は 2 本以上にしてください。"); }
            if (index < 0 || index >= count) { throw new ArgumentOutOfRangeException(nameof(index), index, "光線の番号が範囲外です。"); }
            return Trig.Normalize(facing - halfAngle + (int)((2L * halfAngle * index) / (count - 1)));
        }

        /// <summary>
        /// 描画用の扇。各光線について、視線（<see cref="LineOfSight.Clear"/>）が通る最も遠い距離（視程まで）を
        /// <paramref name="distances"/> に書く。判定と同じ関数を使うので、描いた扇と見える範囲が食い違わない。
        /// </summary>
        public static void Fan(ISightGrid grid, Vec2i eye, int facing, VisionSpec spec, int[] distances)
        {
            if (distances == null) { throw new ArgumentNullException(nameof(distances)); }
            for (var i = 0; i < distances.Length; i++)
            {
                var angle = FanAngle(facing, spec.HalfAngle, i, distances.Length);
                distances[i] = Reach(grid, eye, angle, spec.Range);
            }
        }

        /// <summary>向き <paramref name="angle"/> の光線が見通せる距離（0〜<paramref name="range"/>）。</summary>
        public static int Reach(ISightGrid grid, Vec2i eye, int angle, int range)
        {
            if (LineOfSight.Clear(grid, eye, PointAt(eye, angle, range))) { return range; }
            var low = 0;
            var high = range;
            while (high - low > 1)
            {
                var mid = low + ((high - low) / 2);
                if (LineOfSight.Clear(grid, eye, PointAt(eye, angle, mid))) { low = mid; }
                else { high = mid; }
            }

            return low;
        }

        public static Vec2i PointAt(Vec2i origin, int angle, int length)
        {
            return new(origin.X + IntMath.RoundDiv((long)Trig.Cos(angle) * length, Trig.One), origin.Y + IntMath.RoundDiv((long)Trig.Sin(angle) * length, Trig.One));
        }
    }

    /// <summary>音の種類。届く距離は設定で決まる。</summary>
    public enum SoundKind
    {
        /// <summary>プレイヤーの歩く足音。</summary>
        Walk,

        /// <summary>プレイヤーの走る足音。</summary>
        Run,

        /// <summary>発砲。</summary>
        Gunshot,

        /// <summary>扉の開閉。</summary>
        Door,

        /// <summary>徘徊者の足音（プレイヤーが聞く）。</summary>
        WandererStep,

        /// <summary>追跡者の足音（プレイヤーが聞く）。</summary>
        StalkerStep,
    }

    /// <summary>その Tick に出た音。</summary>
    public readonly struct Sound
    {
        public Sound(SoundKind kind, Cell source, int radius)
        {
            Kind = kind;
            Source = source;
            Radius = radius;
        }

        public SoundKind Kind { get; }

        public Cell Source { get; }

        public int Radius { get; }
    }

    /// <summary>
    /// 聴覚のセンサ。音源のマスから、壁を通らない 4 近傍の経路の長さを数える。床のマスへ進むのは 1、
    /// 閉じた（鍵のかかった）扉のマスへ進むのは 1 + <see cref="HorrorConfig.DoorMuffle"/>。届く距離以内のマスでだけ聞こえる。
    /// 壁越しの直線距離では聞こえない。
    /// </summary>
    internal sealed class Hearing
    {
        private readonly DoorSet _doors;
        private readonly int _muffle;
        private readonly int[] _distance;
        private readonly int[][] _buckets;
        private readonly int[] _bucketCount;

        public Hearing(DoorSet doors, int muffle)
        {
            _doors = doors ?? throw new ArgumentNullException(nameof(doors));
            if (muffle < 0) { throw new ArgumentOutOfRangeException(nameof(muffle), muffle, "弱め方は 0 以上にしてください。"); }
            _muffle = muffle;
            var count = doors.Map.Count;
            _distance = new int[count];
            _buckets = new int[HorrorConfig.MaxNoise + 1][];
            for (var i = 0; i < _buckets.Length; i++) { _buckets[i] = new int[count]; }
            _bucketCount = new int[_buckets.Length];
            Clear();
        }

        /// <summary>音源 <paramref name="source"/> から <paramref name="radius"/> まで広げる。前の音は消える。</summary>
        public void Spread(Cell source, int radius)
        {
            if (radius < 0 || radius > HorrorConfig.MaxNoise) { throw new ArgumentOutOfRangeException(nameof(radius), radius, "届く距離が範囲外です。"); }
            Clear();
            var map = _doors.Map;
            if (!map.Contains(source) || map[source] == TileKind.Wall) { return; }
            var start = map.IndexOf(source);
            _distance[start] = 0;
            _buckets[0][_bucketCount[0]++] = start;

            // 重みが 1 か 1 + 弱め方なので、距離ごとの箱で順に広げる（ダイクストラ法を箱で行う）。
            for (var d = 0; d <= radius; d++)
            {
                for (var k = 0; k < _bucketCount[d]; k++)
                {
                    var index = _buckets[d][k];
                    if (_distance[index] != d) { continue; }
                    var cell = map.CellAt(index);
                    for (var direction = 0; direction < 4; direction++)
                    {
                        var next = Grid.Neighbor(cell, direction);
                        if (!map.Contains(next) || map[next] == TileKind.Wall) { continue; }
                        var nd = d + 1 + (_doors.Muffles(next) ? _muffle : 0);
                        if (nd > radius) { continue; }
                        var nextIndex = map.IndexOf(next);
                        if (_distance[nextIndex] >= 0 && _distance[nextIndex] <= nd) { continue; }
                        _distance[nextIndex] = nd;
                        _buckets[nd][_bucketCount[nd]++] = nextIndex;
                    }
                }
            }
        }

        /// <summary>音源からの距離。届いていなければ -1。</summary>
        public int DistanceTo(Cell cell) => _doors.Map.Contains(cell) ? _distance[_doors.Map.IndexOf(cell)] : -1;

        /// <summary>そのマスで聞こえるか。</summary>
        public bool Hears(Cell cell) => DistanceTo(cell) >= 0;

        public void Clear()
        {
            for (var i = 0; i < _distance.Length; i++) { _distance[i] = -1; }
            for (var i = 0; i < _bucketCount.Length; i++) { _bucketCount[i] = 0; }
        }
    }

    /// <summary>
    /// 敵がその Tick に感じたもの。センサ（視覚・聴覚）と体の状態から作り、判断（<see cref="EnemyBrain"/>）が読む。
    /// 判断は地図も視線も知らず、これだけで状態を決める。
    /// </summary>
    public readonly struct Percept
    {
        public Percept(Vec2i? seen, Cell? heard, Cell? standingOn, bool stuck, int facing)
        {
            Seen = seen;
            Heard = heard;
            StandingOn = standingOn;
            Stuck = stuck;
            Facing = facing;
        }

        /// <summary>見えたプレイヤーの位置（見えなければ null）。</summary>
        public Vec2i? Seen { get; }

        /// <summary>聞こえた音のマス（聞こえなければ null）。</summary>
        public Cell? Heard { get; }

        /// <summary>体がマスの中心にちょうど立っていればそのマス（移動の途中なら null）。</summary>
        public Cell? StandingOn { get; }

        /// <summary>前の Tick に、向かう先へ届く経路がなくて進めなかったか。</summary>
        public bool Stuck { get; }

        /// <summary>今の向き（見回しの基準に使う）。</summary>
        public int Facing { get; }

        public static Percept Nothing(Cell? standingOn, int facing) => new(null, null, standingOn, false, facing);
    }
}
