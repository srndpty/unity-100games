using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 音ずれ補正の範囲と、ずれ測定（単調なクリックに合わせて押す）から補正値を求める規則。
    /// 正の値は音が遅れて聞こえる環境向けで、表示と判定の位置をその分だけ遅らせる（031 と同じ）。補正値は 1 ms 単位で持ち、
    /// ←→ と自動の算出は <see cref="StepMs"/> 単位で動かす。
    /// </summary>
    public static class Calibration
    {
        public const int MinOffsetMs = -200;
        public const int MaxOffsetMs = 300;
        public const int StepMs = 5;

        /// <summary>ずれ測定のテンポ（1 ステップ 7200 サンプル）とクリックの数の範囲（4 分音符、4 の倍数）。</summary>
        public const int MeasureBpm = 100;

        public const int MinClicks = 16;
        public const int MaxClicks = 32;
        public const string MeasureTitle = "ずれ測定";

        public static bool ValidOffset(int milliseconds) => milliseconds is >= MinOffsetMs and <= MaxOffsetMs;

        public static bool ValidClicks(int clicks) => clicks is >= MinClicks and <= MaxClicks && clicks % 4 == 0;

        public static int ClampOffset(int milliseconds) => Math.Clamp(milliseconds, MinOffsetMs, MaxOffsetMs);

        /// <summary>
        /// 測ったずれの中央値（サンプル、遅く押したら正）から次の補正値を求める。
        /// 遅れて押す人は音が遅れて聞こえているので、補正値を同じだけ増やす。5 ms に丸めて範囲に収める。
        /// </summary>
        public static int Suggest(int currentMs, long medianSamples)
        {
            if (!ValidOffset(currentMs)) { throw new ArgumentOutOfRangeException(nameof(currentMs)); }

            var unit = (long)StepMs * Clock.SamplesPerMs;
            var steps = (Math.Abs(medianSamples) + (unit / 2)) / unit * Math.Sign(medianSamples);
            var next = currentMs + Math.Clamp(steps * StepMs, -1000, 1000);
            return ClampOffset((int)next);
        }

        /// <summary>
        /// ずれ測定の譜面：1 小節のカウント（クリックだけ）の後、4 分音符の対象を <paramref name="clicks"/> 個。最後の 1 小節は休止で、音を止めて余白にする。
        /// </summary>
        public static Chart MeasureChart(int clicks)
        {
            if (!ValidClicks(clicks)) { throw new ArgumentOutOfRangeException(nameof(clicks), $"クリックの数は {MinClicks}〜{MaxClicks} の 4 の倍数です（{clicks}）。"); }

            var bars = (clicks / 4) + 2;
            var rest = new bool[bars];
            rest[bars - 1] = true;
            var targets = new List<(long Step, TargetKind Kind)>();
            for (var i = 0; i < clicks; i++) { targets.Add((Clock.StepsPerBar + ((long)i * Clock.StepsPerBeat), TargetKind.Tap)); }

            var tempo = new TempoMap(new[] { new TempoChange(0, MeasureBpm) });
            return new Chart(GameKind.Mimic, MeasureTitle, bars, tempo, rest, Array.Empty<(long, TargetKind)>(), targets);
        }

        /// <summary>
        /// 各クリックに、隣のクリックとの間隔の半分未満で最も近い押下を 1 つだけ対応させ、ずれ（遅く押したら正）の中央値から補正値を求める（031 と同じ）。
        /// 押下の位置は補正をかけない再生位置で測る。対応した押下がクリックの半数に満たなければ補正値は null。
        /// </summary>
        public static Measurement Measure(Chart chart, IReadOnlyList<long> taps)
        {
            if (chart == null) { throw new ArgumentNullException(nameof(chart)); }
            if (taps == null) { throw new ArgumentNullException(nameof(taps)); }

            var targets = chart.Targets;
            var gap = long.MaxValue;
            for (var i = 1; i < targets.Count; i++) { gap = Math.Min(gap, targets[i].Sample - targets[i - 1].Sample); }

            var reach = targets.Count == 1 ? Clock.Ms(MaxOffsetMs + StepMs) : (gap + 1) / 2;
            var errors = new List<long>();
            foreach (var target in targets)
            {
                long? best = null;
                foreach (var tap in taps)
                {
                    var error = tap - target.Sample;
                    if (Math.Abs(error) < reach && (best == null || Math.Abs(error) < Math.Abs(best.Value))) { best = error; }
                }

                if (best is { } found) { errors.Add(found); }
            }

            if (errors.Count == 0 || errors.Count * 2 < targets.Count) { return new Measurement(targets.Count, errors.Count, taps.Count, 0, null); }

            errors.Sort();
            var middle = errors.Count / 2;
            var twice = errors.Count % 2 == 1 ? 2 * errors[middle] : errors[middle - 1] + errors[middle];
            var unit = 2L * StepMs * Clock.SamplesPerMs;
            var steps = (Math.Abs(twice) + (unit / 2)) / unit * Math.Sign(twice);
            var offset = ClampOffset((int)Math.Clamp(steps * StepMs, -1000, 1000));
            return new Measurement(targets.Count, errors.Count, taps.Count, twice / 2, offset);
        }
    }

    /// <summary>ずれ測定の結果。</summary>
    public readonly struct Measurement
    {
        public Measurement(int clicks, int matched, int taps, long median, int? offset)
        {
            Clicks = clicks;
            Matched = matched;
            Taps = taps;
            Median = median;
            Offset = offset;
        }

        /// <summary>クリック（対象）の数。</summary>
        public int Clicks { get; }

        /// <summary>クリックに対応した押下の数。</summary>
        public int Matched { get; }

        /// <summary>押した数。</summary>
        public int Taps { get; }

        /// <summary>ずれの中央値（サンプル、遅く押したら正）。</summary>
        public long Median { get; }

        /// <summary>求めた補正値（ms）。測れなければ null。</summary>
        public int? Offset { get; }
    }
}
