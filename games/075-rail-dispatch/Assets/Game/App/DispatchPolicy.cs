using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>列車への 1 つの指示（列車と行程）。</summary>
    public readonly struct Order : IEquatable<Order>
    {
        public Order(int train, int itinerary)
        {
            Train = train;
            Itinerary = itinerary;
        }

        public int Train { get; }

        public int Itinerary { get; }

        public bool Equals(Order other) => Train == other.Train && Itinerary == other.Itinerary;

        public override bool Equals(object? obj) => obj is Order other && Equals(other);

        public override int GetHashCode() => unchecked((Train * 397) ^ Itinerary);

        public override string ToString() => $"列車 {Train} → 行程 {Itinerary}";

        public static bool operator ==(Order left, Order right) => left.Equals(right);

        public static bool operator !=(Order left, Order right) => !left.Equals(right);
    }

    /// <summary>
    /// 操縦役の運転の方針（画面の入力に直す前の、どの列車にどの行き先をいつ指示するか）。
    /// <list type="bullet">
    /// <item>番線に止まる列車は、発の予定の 1 Tick 前まで指示しない（早く単線を取って対向列車を待たせない）。着く前にも指示しない。</item>
    /// <item>行き先は画面の印（<see cref="Orders.Destinations"/>）の順に、今すぐ全てを開通できる最初のもの。予約・急ぎは使わない。</item>
    /// <item>行き先が最後の停車駅（その先は退場だけ）なら、その番線から出口までも空いているときだけ選び、続けて出口を指示する
    /// （終端の駅で出口をふさがれて立ち往生しない）。</item>
    /// <item>列車は次の予定の早い順に見る（遅れている列車から）。1 回に 1 列車だけ決める（後の列車は前の指示の結果を見てから）。</item>
    /// </list>
    /// </summary>
    public static class DispatchPolicy
    {
        /// <summary>今出す指示の列（出す順。同じ列車の行き先と、続けて出口）。</summary>
        public static IReadOnlyList<Order> Decide(RailRun run) => Decide(run, null);

        /// <summary>
        /// <paramref name="allow"/> が true を返す列車だけを見て決める（null なら全ての列車）。
        /// 撮影の負けの場面とテストで「ある列車を発たせ忘れる」人を作る。
        /// </summary>
        public static IReadOnlyList<Order> Decide(RailRun run, Func<RailRun, int, bool>? allow)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var decided = new List<Order>();
            if (run.Status != RunStatus.Running) { return decided.AsReadOnly(); }
            foreach (var train in ByUrgency(run))
            {
                if (allow != null && !allow(run, train)) { continue; }
                if (OrdersFor(run, train, decided)) { break; }
            }

            return decided.AsReadOnly();
        }

        /// <summary>方針を Core に直接当てて 1 Tick 進める（測定とテスト）。</summary>
        public static void StepWith(RailRun run, Func<RailRun, IReadOnlyList<Order>> decide)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            if (decide == null) { throw new ArgumentNullException(nameof(decide)); }
            for (var guard = 0; guard < run.TrainCount; guard++)
            {
                var orders = decide(run);
                if (orders.Count == 0) { break; }
                foreach (var order in orders)
                {
                    var answer = run.Dispatch(order.Train, order.Itinerary);
                    if (answer.Result != RouteResult.Set) { throw new InvalidOperationException($"方針の指示 {order} が開通しなかった（{answer.Result}）"); }
                }
            }

            run.Step();
        }

        /// <summary>列車を次の予定の早い順（同じなら番号順）に並べる。</summary>
        public static IReadOnlyList<int> ByUrgency(RailRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var trains = new List<int>();
            for (var t = 0; t < run.TrainCount; t++) { trains.Add(t); }
            trains.Sort((a, b) =>
            {
                var order = NextDue(run, a).CompareTo(NextDue(run, b));
                return order != 0 ? order : a.CompareTo(b);
            });
            return trains.AsReadOnly();
        }

        private static int NextDue(RailRun run, int train)
        {
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            if (view.NextStop >= schedule.Stops.Length) { return schedule.ExitTime; }
            var stop = schedule.Stops[view.NextStop];
            return view.AtStop ? stop.Depart : stop.Arrive;
        }

        /// <summary>この列車に今出す指示を足す。足したら true。</summary>
        private static bool OrdersFor(RailRun run, int train, List<Order> orders)
        {
            if (!Orders.NeedsOrder(run, train)) { return false; }
            var layout = run.Layout;
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            var section = layout.SectionAt(view.HeadSection);
            if (section.Kind == SectionKind.Platform && view.NextStop < schedule.Stops.Length && schedule.Stops[view.NextStop].Station == section.Station)
            {
                // 止まる駅：着いて、発の予定の 1 Tick 前になってから。
                if (!view.AtStop || run.Tick + 1 < schedule.Stops[view.NextStop].Depart) { return false; }
            }

            var lastStation = LastStopAhead(run, train);
            foreach (var itinerary in Orders.Destinations(run, train))
            {
                if (run.CheckItinerary(train, itinerary).Result != RouteResult.Set) { continue; }
                var at = layout.ItineraryAt(itinerary);
                if (!at.IsExit && at.Station == lastStation)
                {
                    var exit = ExitFrom(run, train, at);
                    if (exit < 0) { continue; }
                    orders.Add(new Order(train, itinerary));
                    orders.Add(new Order(train, exit));
                    return true;
                }

                orders.Add(new Order(train, itinerary));
                return true;
            }

            return false;
        }

        /// <summary>行程の行き先の番線から出口への行程が、その列車にとって今空いていれば、その行程。なければ -1。</summary>
        private static int ExitFrom(RailRun run, int train, Itinerary into)
        {
            var layout = run.Layout;
            var signal = layout.SignalAt(into.End, into.Heading);
            if (signal < 0) { return -1; }
            foreach (var id in layout.ItinerariesFrom(signal))
            {
                var exit = layout.ItineraryAt(id);
                if (!exit.IsExit) { continue; }
                var free = true;
                foreach (var route in exit.Routes)
                {
                    if (run.ConflictFor(route, train).Result != RouteResult.Set) { free = false; }
                }

                if (free) { return id; }
            }

            return -1;
        }

        /// <summary>次の停車駅（今止まっていればその次）が最後の停車駅で、折り返さない（その先は退場だけ）なら、その駅。そうでなければ -1。</summary>
        private static int LastStopAhead(RailRun run, int train)
        {
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            var next = view.AtStop ? view.NextStop + 1 : view.NextStop;
            if (next != schedule.Stops.Length - 1 || schedule.Stops[next].Reverse) { return -1; }
            return schedule.Stops[next].Station;
        }
    }
}
