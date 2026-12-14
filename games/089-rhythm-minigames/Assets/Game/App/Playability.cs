using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// ビルド前の「遊べるか」の検証。実際のプレイと同じ経路（Flow に時刻付きのキーを送る操縦役）で、5 種それぞれについて確かめる。
    /// ちょうどで押せば見事で全て良・人のぶれ（±<see cref="JitterMs"/> ms）でも合格・連打や押さないでは合格しない・
    /// 遅れて押す人も、測ったずれを補正に反映すれば全て良になる。
    /// </summary>
    public static class Playability
    {
        public const int JitterMs = 35;
        public const int CalibrationLateMs = 60;

        private static readonly int[] _seeds = { 1, 2, 3 };
        private static readonly int[] _spams = { 1, 2, 4 };

        public static List<string> Check(ChartBook book, RhythmRules rules, FlowSettings settings)
        {
            if (book == null) { throw new ArgumentNullException(nameof(book)); }

            var problems = new List<string>();
            foreach (GameKind kind in Enum.GetValues(typeof(GameKind)))
            {
                var count = 0;
                foreach (var chart in book.Charts) { count += chart.Kind == kind ? 1 : 0; }
                if (count != 1) { problems.Add($"{ChartBookName(kind)} の譜面が {count} 個あります（1 個ずつ必要）。"); }
            }

            for (var game = 0; game < book.Charts.Count; game++)
            {
                var title = book.Charts[game].Title;
                var exact = Run(book, rules, settings, game, PilotStyle.Exact());
                if (exact.Rank != Rank.Superb || exact.Percent != 100 || exact.Mismatches != 0)
                {
                    problems.Add($"{title}：ちょうどで押して {exact.Percent} 点・照合の食い違い {exact.Mismatches}（100 点・0 が必要）。");
                }

                foreach (var seed in _seeds)
                {
                    var human = Run(book, rules, settings, game, PilotStyle.Human(JitterMs, seed));
                    if (human.Rank < Rank.Pass) { problems.Add($"{title}：±{JitterMs} ms のぶれ（シード {seed}）で {human.Percent} 点（合格が必要）。"); }
                }

                foreach (var steps in _spams)
                {
                    var spam = Run(book, rules, settings, game, PilotStyle.Spam(steps));
                    if (spam.Rank != Rank.Retry) { problems.Add($"{title}：{steps} ステップごとの連打で {spam.Percent} 点（合格してはいけない）。"); }
                }

                var silent = Run(book, rules, settings, game, PilotStyle.Silent());
                if (silent.Percent != 0) { problems.Add($"{title}：押さないで {silent.Percent} 点。"); }

                var calibrated = Calibrated(book, rules, settings, game);
                if (calibrated != null) { problems.Add($"{title}：{calibrated}"); }
            }

            var measured = Measured(book, rules, settings);
            if (measured != null) { problems.Add("ずれ測定：" + measured); }

            return problems;
        }

        /// <summary>
        /// ずれ測定：60 ms 遅れて押す人は補正が +60 ms になり、その補正のままゲームを 60 ms 遅れて押すと全て良になる。
        /// 押さない人は測れず、補正を変えない。なれば null。
        /// </summary>
        private static string? Measured(ChartBook book, RhythmRules rules, FlowSettings settings)
        {
            var flow = new RhythmFlow(book, rules, settings, 0);
            var now = 0.0;
            var late = PilotStyle.Exact(CalibrationLateMs);
            var measurement = Pilot.Measure(flow, late, ref now);
            if (measurement.Matched != measurement.Clicks || flow.Offset != CalibrationLateMs)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0} ms 遅れて押した後の補正値が {1} ms（対応した押下 {2} / {3}）。",
                    CalibrationLateMs, flow.Offset, measurement.Matched, measurement.Clicks);
            }

            for (var game = 0; game < book.Charts.Count; game++)
            {
                var report = Pilot.Play(flow, game, late, ref now);
                if (report.Mismatches != 0 || report.Percent != 100) { return $"測った補正で {book.Charts[game].Title} が全て良になりません（{report.Percent} 点）。"; }
            }

            var silent = Pilot.Measure(flow, PilotStyle.Silent(), ref now);
            return silent.Offset == null && flow.Offset == CalibrationLateMs ? null : "押さないで測ると補正が変わります。";
        }

        /// <summary>遅れて押す人が、測ったずれを反映した後に全て良になるか。なれば null。</summary>
        private static string? Calibrated(ChartBook book, RhythmRules rules, FlowSettings settings, int game)
        {
            var flow = new RhythmFlow(book, rules, settings, 0);
            var now = 0.0;
            var late = PilotStyle.Exact(CalibrationLateMs);
            Pilot.Play(flow, game, late, ref now);
            if (!flow.CanApply) { return "遅れて押した後に、補正に反映できません。"; }

            Pilot.Tap(flow, FlowKey.Apply, ref now);
            if (flow.Offset != CalibrationLateMs)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0} ms 遅れて押した後の補正値が {1} ms です。", CalibrationLateMs, flow.Offset);
            }

            var again = Pilot.Play(flow, game, late, ref now);
            return again.Mismatches == 0 && again.Percent == 100 ? null : $"補正の後も全て良になりません（{again.Percent} 点）。";
        }

        private static PilotReport Run(ChartBook book, RhythmRules rules, FlowSettings settings, int game, PilotStyle style)
        {
            var flow = new RhythmFlow(book, rules, settings, 0);
            var now = 0.0;
            return Pilot.Play(flow, game, style, ref now);
        }

        private static string ChartBookName(GameKind kind) => kind.ToString().ToLowerInvariant();
    }
}
