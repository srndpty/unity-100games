using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 既定値の測定（<c>[Explicit]</c>）：方針を Core に直接当て、シード 1〜200 の結果（勝ち・立ち往生・時間切れ）と遅れの合計の分布を出す。
    /// 検証のシード（<see cref="Playability.Seeds"/>）は使わない。
    /// <list type="bullet">
    /// <item>操縦役：<see cref="DispatchPolicy.Decide"/>。</item>
    /// <item>先取り：向かっている信号から設定できる最初の進路をすぐ設定する（予約した先の信号からも続けて設定する）。</item>
    /// <item>1 本ずつ：道筋の終わりのセクションに着いた列車にだけ、設定できる最初の進路を設定する（止まる駅では発の 1 Tick 前から）。先を見ない人の操作に近い。</item>
    /// <item>1 本ずつ・発を待たない：同じだが、駅に着いたらすぐ次の進路を設定する（単線を早く取る誤り）。</item>
    /// </list>
    /// </summary>
    [Explicit("測定用")]
    public sealed class DispatchProbe
    {
        [Test]
        public void MeasurePolicies()
        {
            Measure("操縦役", DispatchPolicy.Decide, new RailConfig());
            Measure("先取り", Grab, new RailConfig());
            Measure("1 本ずつ", OneAtATime, new RailConfig());
            Measure("1 本ずつ・発を待たない", r => OneAtATimeCore(r, false), new RailConfig());
            foreach (var chance in new[] { 25, 50, 100 })
            {
                Measure($"無作為 {chance}%", Careless(chance, false), new RailConfig());
                Measure($"無作為 {chance}%・先頭の信号だけ", Careless(chance, true), new RailConfig());
            }
        }

        /// <summary>
        /// 不注意な操作（<paramref name="headOnly"/> なら先頭のいるセクションの信号でだけ）：毎 Tick、列車ごとに確率 <paramref name="chance"/>% で、向かっている信号から設定できる進路を無作為に 1 つ設定する（発の時刻も先も見ない）。
        /// 乱数は測定のための別の系列（試合の乱数は使わない）。
        /// </summary>
        private static Func<RailRun, IReadOnlyList<int>> Careless(int chance, bool headOnly)
        {
            var random = new Random(12345);
            return run =>
            {
                foreach (var train in DispatchPolicy.ByUrgency(run))
                {
                    var signal = run.SignalAhead(train);
                    if (signal < 0 || run.Layout.SignalAt(signal).IsBoundary || run.RouteSetAt(signal) >= 0 || random.Next(100) >= chance) { continue; }
                    if (headOnly && run.TrainAt(train).HeadSection != run.Layout.SignalAt(signal).Section) { continue; }
                    var settable = run.Layout.RoutesFrom(signal).Where(r => run.CheckRoute(r).Result == RouteResult.Set).ToList();
                    if (settable.Count > 0) { return new[] { settable[random.Next(settable.Count)] }; }
                }

                return Array.Empty<int>();
            };
        }

        /// <summary>検証のシードを Flow を通して操縦役に遊ばせた結果（Playability と同じ経路）。</summary>
        [Test]
        public void PilotThroughFlow()
        {
            foreach (var seed in Playability.Seeds) { TestContext.WriteLine(Playability.Play(new RailConfig(), new ClockConfig(), seed).ToString()); }
        }

        [Test]
        public void MeasureDisturbance()
        {
            foreach (var (entry, dwell) in new[] { (0, 0), (30, 20), (60, 40), (120, 60) })
            {
                var config = new RailConfig { EntryDelayMax = entry, DwellExtraMax = dwell };
                Measure($"乱れ 入線 {entry}・停車 {dwell}：操縦役", DispatchPolicy.Decide, config);
                Measure($"乱れ 入線 {entry}・停車 {dwell}：1 本ずつ", OneAtATime, config);
            }
        }

        /// <summary>1 本ずつの方針が最初に立ち往生するシードの経過（進路の設定と発着）。</summary>
        [Test]
        public void TraceFirstDeadlock()
        {
            var seed = 1;
            for (; seed <= 200; seed++)
            {
                var probe = new RailRun(new RailConfig(), StandardLayout.Create(), seed);
                while (probe.Status == RunStatus.Running) { DispatchPolicy.StepWith(probe, OneAtATime); }
                if (probe.Status == RunStatus.Deadlock) { break; }
            }

            TestContext.WriteLine($"シード {seed}");
            var run = new RailRun(new RailConfig(), StandardLayout.Create(), seed);
            while (run.Status == RunStatus.Running)
            {
                var decided = OneAtATime(run);
                if (decided.Count > 0) { TestContext.WriteLine($"{run.Tick} 設定 {string.Join(" ", decided.Select(r => run.Layout.RouteAt(r).Name))}"); }
                DispatchPolicy.StepWith(run, OneAtATime);
                foreach (var e in run.Events)
                {
                    if (e.Kind is RailEventKind.Arrived or RailEventKind.Departed or RailEventKind.Entered or RailEventKind.Exited)
                    {
                        TestContext.WriteLine($"{run.Tick} 列車{e.Train} {e.Kind} {e.Value}");
                    }
                }
            }

            TestContext.WriteLine($"{run.Status} Tick {run.Tick} 立ち往生 {string.Join(" ", run.StuckTrains)}");
            for (var t = 0; t < run.TrainCount; t++)
            {
                var v = run.TrainAt(t);
                TestContext.WriteLine($"列車{t} {v.Phase} 先頭 {(v.HeadSection >= 0 ? run.Layout.SectionAt(v.HeadSection).Name : "-")} 向き {v.Heading} 次の停車 {v.NextStop}");
            }
        }

        private static IReadOnlyList<int> Grab(RailRun run)
        {
            foreach (var train in DispatchPolicy.ByUrgency(run))
            {
                var signal = run.SignalAhead(train);
                if (signal < 0 || run.Layout.SignalAt(signal).IsBoundary || run.RouteSetAt(signal) >= 0) { continue; }
                var route = FirstSettable(run, signal);
                if (route >= 0) { return new[] { route }; }
            }

            return Array.Empty<int>();
        }

        private static IReadOnlyList<int> OneAtATime(RailRun run) => OneAtATimeCore(run, true);

        private static int[] OneAtATimeCore(RailRun run, bool waitForDeparture)
        {
            foreach (var train in DispatchPolicy.ByUrgency(run))
            {
                var signal = run.SignalAhead(train);
                if (signal < 0) { continue; }
                var at = run.Layout.SignalAt(signal);
                var view = run.TrainAt(train);
                if (at.IsBoundary || run.RouteSetAt(signal) >= 0 || view.HeadSection != at.Section) { continue; }
                var schedule = run.Schedule(train);
                var section = run.Layout.SectionAt(at.Section);
                if (waitForDeparture && section.Kind == SectionKind.Platform && view.NextStop < schedule.Stops.Length && schedule.Stops[view.NextStop].Station == section.Station
                    && (!view.AtStop || run.Tick + 1 < schedule.Stops[view.NextStop].Depart))
                {
                    continue;
                }

                var route = FirstSettable(run, signal);
                if (route >= 0) { return new[] { route }; }
            }

            return Array.Empty<int>();
        }

        private static int FirstSettable(RailRun run, int signal)
        {
            foreach (var route in run.Layout.RoutesFrom(signal))
            {
                if (run.CheckRoute(route).Result == RouteResult.Set) { return route; }
            }

            return -1;
        }

        private static void Measure(string label, Func<RailRun, IReadOnlyList<int>> decide, RailConfig config)
        {
            var outcomes = new SortedDictionary<RunStatus, int>();
            var delays = new List<long>();
            for (var seed = 1; seed <= 200; seed++)
            {
                var run = new RailRun(config, StandardLayout.Create(), seed);
                while (run.Status == RunStatus.Running) { DispatchPolicy.StepWith(run, decide); }
                outcomes[run.Status] = outcomes.TryGetValue(run.Status, out var n) ? n + 1 : 1;
                if (run.Status == RunStatus.Won) { delays.Add(run.TotalDelay()); }
            }

            delays.Sort();
            string P(int p) => delays.Count == 0 ? "-" : delays[Math.Min(delays.Count - 1, delays.Count * p / 100)].ToString(System.Globalization.CultureInfo.InvariantCulture);
            TestContext.WriteLine($"{label}：{string.Join(" ", outcomes.Select(o => $"{o.Key} {o.Value}"))}　遅れ p10 {P(10)}・p50 {P(50)}・p90 {P(90)}・最大 {P(100)}");
        }
    }
}
