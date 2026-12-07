using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>測定（手で流す）：既定値を決めるための分布。結果は README の「既定値の測定」に写す。</summary>
    [Explicit("測定用")]
    public sealed class RoutingProbe
    {
        [Test]
        public void GapDistribution()
        {
            var config = new RoutingConfig();
            var map = StandardMap.Create();
            var initial = new List<long>();
            var local = new List<long>();
            var multi = new List<long>();
            var used = new List<int>();
            var exactMs = new List<double>();
            var optimizeMs = new List<double>();
            for (var seed = 1; seed <= 200; seed++)
            {
                var round = RoundGenerator.Generate(config, map, seed);
                var watch = Stopwatch.StartNew();
                var exact = ExactSolver.Solve(round);
                exactMs.Add(watch.Elapsed.TotalMilliseconds);
                watch.Restart();
                var result = Optimizer.Run(round, config.Restarts);
                optimizeMs.Add(watch.Elapsed.TotalMilliseconds);
                var single = Optimizer.Run(round, 0);
                initial.Add(Grade.Of(result.InitialTotal, exact.Total, config).OverPermille);
                local.Add(Grade.Of(single.OptimizedTotal, exact.Total, config).OverPermille);
                multi.Add(Grade.Of(result.OptimizedTotal, exact.Total, config).OverPermille);
                used.Add(Enumerable.Range(0, round.Vehicles.Count).Count(v => exact.Plan.JobCount(v) > 0));
            }

            TestContext.WriteLine("上乗せ（‰）の p10 / p50 / p90 / 最大、最適と同じ割合");
            Line("初期ルート（最安挿入）", initial);
            Line("局所探索（多点なし）", local);
            Line("局所探索（多点 8）", multi);
            TestContext.WriteLine($"最適解で使う車両の数：{string.Join(" ", used.GroupBy(u => u).OrderBy(g => g.Key).Select(g => $"{g.Key}台={g.Count()}"))}");
            TestContext.WriteLine($"厳密解 ms p50 {Pct(exactMs, 50):F1} 最大 {exactMs.Max():F1}、最適化 ms p50 {Pct(optimizeMs, 50):F1} 最大 {optimizeMs.Max():F1}");
            foreach (var p in new[] { 50, 100, 150, 300 })
            {
                TestContext.WriteLine($"上乗せ {p / 10}% 以内：初期 {initial.Count(x => x <= p)}・多点なし {local.Count(x => x <= p)}・多点 8 {multi.Count(x => x <= p)}（/200）");
            }
        }

        /// <summary>撮影の盤の候補：初期ルートが敗北（+30% 超）で、最適化が何段か縮み、最適化後と最適値も違い、通行止めがある盤。</summary>
        [Test]
        public void CaptureCandidates()
        {
            var config = new RoutingConfig();
            var map = StandardMap.Create();
            for (var seed = 1; seed <= 400; seed++)
            {
                var round = RoundGenerator.Generate(config, map, seed);
                var exact = ExactSolver.Solve(round);
                var result = Optimizer.Run(round, config.Restarts);
                var initial = Grade.Of(result.InitialTotal, exact.Total, config).OverPermille;
                var closed = round.Closed.Count(c => c);
                if (initial <= 300 || result.Trace.Count < 3 || result.OptimizedTotal == exact.Total || closed == 0) { continue; }
                TestContext.WriteLine($"seed {seed}: 注文 {round.Orders.Count} 通行止め {closed} 初期 {result.InitialTotal}（+{initial}‰） 段 {result.Trace.Count} 最適化後 {result.OptimizedTotal} 最適 {exact.Total}");
            }
        }

        [Test]
        public void RangeSweep()
        {
            var map = StandardMap.Create();
            foreach (var range in new[] { 240, 260, 280, 300, 320, 340, 360, 400, 999 })
            {
                var config = new RoutingConfig { VehicleRanges = new[] { range, range, range } };
                var vehicles = new Vehicle[config.VehicleCount];
                for (var v = 0; v < vehicles.Length; v++) { vehicles[v] = new Vehicle(v, config.VehicleHomes[v], config.VehicleCapacities[v], range); }
                int failed = 0, rangeRedraws = 0, draws = 0;
                var used = new int[config.VehicleCount + 1];
                var initial = new List<long>();
                var multi = new List<long>();
                for (var seed = 1; seed <= 200; seed++)
                {
                    DeliveryRound? round = null;
                    for (var attempt = 0; attempt < config.GenerationAttempts && round == null; attempt++)
                    {
                        draws++;
                        var drawn = RoundGenerator.Draw(config, map, vehicles, seed, attempt);
                        if (Feasibility.Check(drawn).Count > 0) { continue; }
                        if (Optimizer.TryConstruct(drawn) == null) { rangeRedraws++; continue; }
                        round = drawn;
                    }

                    if (round == null) { failed++; continue; }
                    var exact = ExactSolver.Solve(round);
                    var result = Optimizer.Run(round, config.Restarts);
                    used[Enumerable.Range(0, round.Vehicles.Count).Count(v => exact.Plan.JobCount(v) > 0)]++;
                    initial.Add(Grade.Of(result.InitialTotal, exact.Total, config).OverPermille);
                    multi.Add(Grade.Of(result.OptimizedTotal, exact.Total, config).OverPermille);
                }

                TestContext.WriteLine($"上限 {range}: 生成失敗 {failed}/200、引き直し（上限）{rangeRedraws}/{draws} 回、最適の台数 {string.Join(" ", used.Select((c, k) => $"{k}台={c}"))}");
                if (initial.Count > 0)
                {
                    Line("  初期", initial);
                    Line("  多点 8", multi);
                }
            }
        }

        private static void Line(string label, List<long> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            TestContext.WriteLine($"{label}: {sorted[sorted.Count / 10]} / {sorted[sorted.Count / 2]} / {sorted[sorted.Count * 9 / 10]} / {sorted[sorted.Count - 1]}、最適 {values.Count(v => v == 0)}/{values.Count}");
        }

        private static double Pct(List<double> values, int percent)
        {
            var sorted = values.OrderBy(v => v).ToList();
            return sorted[Math.Min(sorted.Count - 1, sorted.Count * percent / 100)];
        }
    }
}
