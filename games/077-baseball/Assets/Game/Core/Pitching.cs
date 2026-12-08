using System;
using IntGeometry;

namespace Game.Core
{
    public enum PitchKind
    {
        /// <summary>まっすぐ（速い）。</summary>
        Straight,

        /// <summary>カーブ（途中で横へふくらみ、狙いの点へ戻る）。</summary>
        Curve,

        /// <summary>遅い球（見た目はまっすぐと同じ投げ方で、着くのが遅い。少し山なり）。</summary>
        Slow,
    }

    /// <summary>
    /// リリースのゲージ：0 から 1000 へ <see cref="BallConfig.GaugeRiseTicks"/> で上がり、同じ Tick で 0 へ下がるのを繰り返す。
    /// 頂点（1000）で押すとずれ 0、底で押すとずれ最大。
    /// </summary>
    public static class Gauge
    {
        public const int Top = 1000;

        public static bool IsDefined(PitchKind kind) => kind >= PitchKind.Straight && kind <= PitchKind.Slow;

        /// <summary>ワインドアップを始めてから <paramref name="tick"/> Tick 目のゲージの値（0〜1000）。</summary>
        public static int Value(int tick, int riseTicks)
        {
            if (tick < 0) { throw new ArgumentOutOfRangeException(nameof(tick)); }
            if (riseTicks <= 0) { throw new ArgumentOutOfRangeException(nameof(riseTicks)); }
            var phase = tick % (2 * riseTicks);
            var up = phase <= riseTicks ? phase : (2 * riseTicks) - phase;
            return (int)((long)up * Top / riseTicks);
        }

        /// <summary>ゲージの値から、ぶれの半径（mm）。頂点で 0、底で <paramref name="maxScatter"/>。</summary>
        public static int ScatterRadius(int value, int maxScatter) => (int)((long)(Top - Math.Max(0, Math.Min(Top, value))) * maxScatter / Top);
    }

    /// <summary>
    /// 1 球の軌跡。投手の手（マウンド、高さ <see cref="FieldLayout.ReleaseHeight"/>）から本塁の面の通過点（<see cref="Arrival"/>）まで、
    /// <see cref="Ticks"/> Tick で進む。進み具合 f = k / Ticks の位置は、左右 ＝ 通過点 × f ＋ 曲がり × f(1 − f)、
    /// 高さ ＝ 手の高さから通過点まで直線 ＋ 山なり × f(1 − f)。曲がりと山なりは途中だけをずらし、通過点は狙い ＋ ぶれのまま。
    /// </summary>
    public readonly struct PitchFlight
    {
        /// <summary>遅い球の山なり（mm、f = 1/2 のときの 1/4）。</summary>
        public const int SlowArc = 1200;

        public PitchFlight(PitchKind kind, Course course, Vec2i scatter, int ticks, int bend, int arc)
        {
            if (ticks <= 0) { throw new ArgumentOutOfRangeException(nameof(ticks)); }
            Kind = kind;
            Course = course;
            Scatter = scatter;
            Ticks = ticks;
            Bend = bend;
            Arc = arc;
        }

        public PitchKind Kind { get; }

        public Course Course { get; }

        /// <summary>狙いからのぶれ（本塁の面、mm）。</summary>
        public Vec2i Scatter { get; }

        /// <summary>手を離してから本塁の面を通るまでの Tick。</summary>
        public int Ticks { get; }

        public int Bend { get; }

        public int Arc { get; }

        /// <summary>本塁の面の通過点（狙い ＋ ぶれ）。</summary>
        public Vec2i Arrival => Course.Target + Scatter;

        public bool IsStrike => FieldLayout.InZone(Arrival);

        public static PitchFlight Create(BallConfig config, PitchKind kind, Course course, Vec2i scatter)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var bend = kind == PitchKind.Curve ? config.CurveBreak : 0;
            var arc = kind == PitchKind.Slow ? SlowArc : 0;
            return new PitchFlight(kind, course, scatter, config.FlightTicks(kind), bend, arc);
        }

        /// <summary>手を離してから <paramref name="tick"/> Tick 目の球の位置：(左右, 本塁からの奥行き, 高さ)（mm）。通過後も同じ向きに進む。</summary>
        public (int X, int Depth, int Height) At(int tick)
        {
            if (tick < 0) { throw new ArgumentOutOfRangeException(nameof(tick)); }
            long t = Ticks;
            long k = tick;
            var arrival = Arrival;
            var spread = k * (t - k);
            var x = ((arrival.X * k * t) + (Bend * spread)) / (t * t);
            var height = ((FieldLayout.ReleaseHeight * t * t) + ((arrival.Y - (long)FieldLayout.ReleaseHeight) * k * t) + (Arc * spread)) / (t * t);
            var depth = FieldLayout.PitcherDistance * (t - k) / t;
            return ((int)x, (int)depth, (int)Math.Max(0, height));
        }
    }
}
