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
    /// <item>操縦役：<see cref="DispatchPolicy.Decide"/>（開通できるときだけ指示する）。</item>
    /// <item>素朴な予約：指示待ちの列車に、発の時刻（止まる駅なら発の 1 Tick 前）に最初の行き先を指示する（開けなければ予約）。画面の印の最初を押すだけの人。</item>
    /// <item>早い予約：同じだが、着いたらすぐ指示する（単線を早く予約する誤り）。</item>
    /// <item>緑を選ぶ：同じ時機に、今開通できる（緑の）行き先があればそれを、なければ最初の行き先を予約する。</item>
    /// <item>急ぎ：素朴な予約と同じ時機に、確率で Shift の急ぎを使う。</item>
    /// </list>
    /// </summary>
    [Explicit("測定用")]
    public sealed class DispatchProbe
    {
        [Test]
        public void MeasurePolicies()
        {
            Measure("操縦役", Pilot, new RailConfig());
            Measure("素朴な予約", Naive(true, 0), new RailConfig());
            Measure("早い予約", Naive(false, 0), new RailConfig());
            Measure("緑を選ぶ", Naive(true, 0, true), new RailConfig());
            Measure("緑を選ぶ・早い", Naive(false, 0, true), new RailConfig());
            foreach (var chance in new[] { 10, 50, 100 }) { Measure($"急ぎ {chance}%", Naive(true, chance), new RailConfig()); }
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
                Measure($"乱れ 入線 {entry}・停車 {dwell}：操縦役", Pilot, config);
                Measure($"乱れ 入線 {entry}・停車 {dwell}：素朴な予約", Naive(true, 0), config);
            }
        }

        private static IEnumerable<(Order Order, bool Rush)> Pilot(RailRun run) => DispatchPolicy.Decide(run).Select(o => (o, false));

        /// <summary>
        /// 指示待ちの列車（予定の早い順）の最初の 1 本に、最初の行き先を指示する。<paramref name="waitForDeparture"/> なら止まる駅では発の 1 Tick 前まで待つ。
        /// <paramref name="rushChance"/>% で急ぎにする（乱数は測定の別の系列）。
        /// </summary>
        private static Func<RailRun, IEnumerable<(Order Order, bool Rush)>> Naive(bool waitForDeparture, int rushChance, bool preferClear = false)
        {
            var random = new Random(12345);
            return run =>
            {
                foreach (var train in DispatchPolicy.ByUrgency(run))
                {
                    if (!Orders.NeedsOrder(run, train)) { continue; }
                    var view = run.TrainAt(train);
                    var schedule = run.Schedule(train);
                    var section = run.Layout.SectionAt(view.HeadSection);
                    if (section.Kind == SectionKind.Platform && view.NextStop < schedule.Stops.Length && schedule.Stops[view.NextStop].Station == section.Station
                        && (!view.AtStop || (waitForDeparture && run.Tick + 1 < schedule.Stops[view.NextStop].Depart)))
                    {
                        continue;
                    }

                    var destinations = Orders.Destinations(run, train);
                    var pick = destinations[0];
                    if (preferClear)
                    {
                        foreach (var d in destinations)
                        {
                            if (run.CheckItinerary(train, d).Result == RouteResult.Set) { pick = d; break; }
                        }
                    }

                    return new[] { (new Order(train, pick), random.Next(100) < rushChance) };
                }

                return Array.Empty<(Order, bool)>();
            };
        }

        private static void Step(RailRun run, Func<RailRun, IEnumerable<(Order Order, bool Rush)>> decide)
        {
            for (var guard = 0; guard < run.TrainCount; guard++)
            {
                var orders = decide(run).ToList();
                if (orders.Count == 0) { break; }
                foreach (var (order, rush) in orders)
                {
                    var answer = run.Dispatch(order.Train, order.Itinerary, rush);
                    if (!answer.Accepted) { throw new InvalidOperationException($"{order} が受け付けられない（{answer.Result}）"); }
                }
            }

            run.Step();
        }

        private static void Measure(string label, Func<RailRun, IEnumerable<(Order Order, bool Rush)>> decide, RailConfig config)
        {
            var outcomes = new SortedDictionary<RunStatus, int>();
            var delays = new List<long>();
            for (var seed = 1; seed <= 200; seed++)
            {
                var run = new RailRun(config, StandardLayout.Create(), seed);
                while (run.Status == RunStatus.Running) { Step(run, decide); }
                outcomes[run.Status] = outcomes.TryGetValue(run.Status, out var n) ? n + 1 : 1;
                if (run.Status == RunStatus.Won) { delays.Add(run.TotalDelay()); }
            }

            delays.Sort();
            string P(int p) => delays.Count == 0 ? "-" : delays[Math.Min(delays.Count - 1, delays.Count * p / 100)].ToString(System.Globalization.CultureInfo.InvariantCulture);
            TestContext.WriteLine($"{label}：{string.Join(" ", outcomes.Select(o => $"{o.Key} {o.Value}"))}　遅れ p10 {P(10)}・p50 {P(50)}・p90 {P(90)}・最大 {P(100)}");
        }
    }
}
