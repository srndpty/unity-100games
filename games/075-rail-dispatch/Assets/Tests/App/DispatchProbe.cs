using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 既定値の測定（<c>[Explicit]</c>）：方針を Core に直接当て、シード 1〜200 の結果（勝ち・立ち往生・時間切れ）と遅れの合計の分布を出す。
    /// 検証のシード（<see cref="Playability.Seeds"/>）は使わない。方針の乱数（急ぎ）は試合のシードから派生させ、測定の順序に依らない。
    /// <list type="bullet">
    /// <item>操縦役：<see cref="DispatchPolicy.Decide"/>（開通できるときだけ指示する）。</item>
    /// <item>人の真似は、指示待ちの列車（予定の早い順）の最初の 1 本に、発の時刻（止まる駅なら発の 1 Tick 前。「早い」は着いたらすぐ）に指示する。選び方は <see cref="Pick"/>。</item>
    /// </list>
    /// </summary>
    [Explicit("測定用")]
    public sealed class DispatchProbe
    {
        /// <summary>人の真似の行き先の選び方。</summary>
        private enum Pick
        {
            /// <summary>いつも最初の◆（開けなければ予約）。</summary>
            First,

            /// <summary>緑（今開通できる）の◆を選び、緑がなければ待つ。</summary>
            ClearOrWait,

            /// <summary>緑の◆を選び、緑がなければ最初の橙を予約する。</summary>
            ClearOrBook,

            /// <summary>いつも最初の◆を押し、2 本が予約で待ち合ったら後の列車の予約を取り消して別の◆へ向け直す（画面の案内どおり）。</summary>
            FirstAndUndo,
        }

        private const int PurposeRush = 75;

        [Test]
        public void MeasurePolicies()
        {
            Measure("操縦役", Pilot, new RailConfig());
            foreach (var pick in new[] { Pick.First, Pick.ClearOrWait, Pick.ClearOrBook, Pick.FirstAndUndo })
            {
                Measure($"{pick}", Naive(pick, true, 0), new RailConfig());
                Measure($"{pick}・早い", Naive(pick, false, 0), new RailConfig());
            }

            foreach (var chance in new[] { 10, 50, 100 })
            {
                Measure($"First・急ぎ {chance}%", Naive(Pick.First, true, chance), new RailConfig());
                Measure($"ClearOrWait・急ぎ {chance}%", Naive(Pick.ClearOrWait, true, chance), new RailConfig());
            }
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
                Measure($"乱れ 入線 {entry}・停車 {dwell}：ClearOrWait", Naive(Pick.ClearOrWait, true, 0), config);
            }
        }

        private static IEnumerable<(Order Order, bool Rush)> Pilot(RailRun run, RandomSeries random) => DispatchPolicy.Decide(run).Select(o => (o, false));

        /// <summary>
        /// 指示待ちの列車（予定の早い順）の最初の 1 本に、<paramref name="pick"/> で選んだ行き先を指示する。<paramref name="waitForDeparture"/> なら止まる駅では発の 1 Tick 前まで待つ。
        /// <paramref name="rushChance"/>% で急ぎにする（乱数は試合のシードから派生させた系列）。
        /// </summary>
        private static Func<RailRun, RandomSeries, IEnumerable<(Order Order, bool Rush)>> Naive(Pick pick, bool waitForDeparture, int rushChance)
        {
            // 取り消した行き先（列車 → 取り消したときの前の信号と行程）。列車がその信号にいる間は選び直さない。試合が替わったら捨てる。
            RailRun? last = null;
            var avoid = new Dictionary<int, (int Signal, int Itinerary)>();
            return (run, random) =>
            {
                if (!ReferenceEquals(run, last))
                {
                    last = run;
                    avoid.Clear();
                }

                if (pick == Pick.FirstAndUndo)
                {
                    var (_, second) = Orders.MutualWait(run);
                    if (second >= 0)
                    {
                        avoid[second] = (run.SignalAhead(second), run.BookingOf(second));
                        run.Cancel(second);
                    }
                }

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
                    var clear = destinations.Where(d => run.CheckItinerary(train, d).Result == RouteResult.Set).ToList();
                    int choice;
                    if (pick == Pick.First) { choice = destinations[0]; }
                    else if (pick == Pick.FirstAndUndo)
                    {
                        // 取り消した予約は選び直さない（ほかに行き先がなければ待つ）
                        var others = destinations.Where(d => !avoid.TryGetValue(train, out var a) || a.Signal != run.SignalAhead(train) || a.Itinerary != d).ToList();
                        if (others.Count == 0) { continue; }
                        choice = others[0];
                    }
                    else if (clear.Count > 0) { choice = clear[0]; }
                    else if (pick == Pick.ClearOrWait) { continue; }
                    else { choice = destinations[0]; }

                    return new[] { (new Order(train, choice), random.Chance(rushChance)) };
                }

                return Array.Empty<(Order, bool)>();
            };
        }

        private static void Step(RailRun run, RandomSeries random, Func<RailRun, RandomSeries, IEnumerable<(Order Order, bool Rush)>> decide)
        {
            for (var guard = 0; guard < run.TrainCount; guard++)
            {
                var orders = decide(run, random).ToList();
                if (orders.Count == 0) { break; }
                foreach (var (order, rush) in orders)
                {
                    var answer = run.Dispatch(order.Train, order.Itinerary, rush);
                    if (!answer.Accepted) { throw new InvalidOperationException($"{order} が受け付けられない（{answer.Result}）"); }
                }
            }

            run.Step();
        }

        private static void Measure(string label, Func<RailRun, RandomSeries, IEnumerable<(Order Order, bool Rush)>> decide, RailConfig config)
        {
            var outcomes = new SortedDictionary<RunStatus, int>();
            var delays = new List<long>();
            for (var seed = 1; seed <= 200; seed++)
            {
                var run = new RailRun(config, StandardLayout.Create(), seed);
                var random = RandomSeries.Derive(seed, 0, PurposeRush);
                while (run.Status == RunStatus.Running) { Step(run, random, decide); }
                outcomes[run.Status] = outcomes.TryGetValue(run.Status, out var n) ? n + 1 : 1;
                if (run.Status == RunStatus.Won) { delays.Add(run.TotalDelay()); }
            }

            delays.Sort();
            string P(int p) => delays.Count == 0 ? "-" : delays[Math.Min(delays.Count - 1, delays.Count * p / 100)].ToString(System.Globalization.CultureInfo.InvariantCulture);
            TestContext.WriteLine($"{label}：{string.Join(" ", outcomes.Select(o => $"{o.Key} {o.Value}"))}　遅れ p10 {P(10)}・p50 {P(50)}・p90 {P(90)}・最大 {P(100)}");
        }
    }
}
