using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>改善の 1 段の種類。</summary>
    public enum ImprovementKind
    {
        /// <summary>構築法（最安挿入）の初期ルート。</summary>
        Initial,

        /// <summary>注文を外して、一番安い車両・位置へ入れ直す（別の車両への移動を含む）。</summary>
        Relocate,

        /// <summary>1 台の中で作業を 1 つ別の位置へ移す（Or-opt）。</summary>
        MoveJob,

        /// <summary>1 台の中で作業の区間を逆順にする（2-opt）。</summary>
        TwoOpt,

        /// <summary>2 台の注文を 1 件ずつ入れ替える。</summary>
        Swap,

        /// <summary>乱択の挿入順から始めた別の探索が、それまでの最良より短かった。</summary>
        Restart,
    }

    /// <summary>改善の 1 段：種類と、その段の後の総距離。</summary>
    public readonly struct Improvement
    {
        public Improvement(ImprovementKind kind, long total)
        {
            Kind = kind;
            Total = total;
        }

        public ImprovementKind Kind { get; }

        public long Total { get; }
    }

    /// <summary>最適化の結果：初期ルート・最適化後・改善の推移（総距離は真に減っていく）。</summary>
    public sealed class OptimizationResult
    {
        internal OptimizationResult(Plan initial, long initialTotal, Plan optimized, long optimizedTotal, List<Improvement> trace)
        {
            Initial = initial;
            InitialTotal = initialTotal;
            Optimized = optimized;
            OptimizedTotal = optimizedTotal;
            Trace = trace.AsReadOnly();
        }

        public Plan Initial { get; }

        public long InitialTotal { get; }

        public Plan Optimized { get; }

        public long OptimizedTotal { get; }

        public ReadOnlyCollection<Improvement> Trace { get; }
    }

    /// <summary>
    /// ヒューリスティック経路最適化。初期ルートは最安挿入（量の多い注文から、距離の増分が最小で容量に収まる車両・位置へ「積む」「届ける」を入れる）。
    /// 局所探索は 4 つの近傍（入れ直し・作業の移動・区間の反転・2 台の入れ替え）を決まった順に走査し、総距離が減る最初の手を採る（最初の改善）。
    /// 減る手がなくなったら止める（総距離は 0 以上の整数で真に減るので必ず止まる）。多点スタートは乱択の挿入順の初期ルートから同じ探索を行い、最良を残す。
    /// </summary>
    public static class Optimizer
    {
        public static OptimizationResult Run(DeliveryRound round, int restarts)
        {
            if (restarts < 0 || restarts > RoutingConfig.MaxRestarts) { throw new ArgumentOutOfRangeException(nameof(restarts)); }
            var initial = Construct(round);
            var initialTotal = Total(round, initial);
            var trace = new List<Improvement> { new(ImprovementKind.Initial, initialTotal) };
            var best = Improve(round, initial, trace);
            var bestTotal = Total(round, best);

            var random = RandomSeries.Derive(round.Seed, 0, RandomPurpose.Optimize);
            for (var r = 0; r < restarts; r++)
            {
                var order = ByAmount(round);
                for (var i = order.Length - 1; i > 0; i--)
                {
                    var j = random.Next(i + 1);
                    (order[i], order[j]) = (order[j], order[i]);
                }

                var start = TryConstruct(round, order);
                if (start == null) { continue; }
                var candidate = Improve(round, start, null);
                var total = Total(round, candidate);
                if (total < bestTotal)
                {
                    best = candidate;
                    bestTotal = total;
                    trace.Add(new Improvement(ImprovementKind.Restart, total));
                }
            }

            return new OptimizationResult(initial, initialTotal, best, bestTotal, trace);
        }

        /// <summary>構築法の初期ルート（量の多い順、同じなら番号の小さい順）。作れない盤では例外（生成された盤では必ず作れる）。</summary>
        public static Plan Construct(DeliveryRound round) =>
            TryConstruct(round) ?? throw new InvalidOperationException("構築法で全注文を入れられません（容量・走行距離の上限・通行止め）。");

        /// <summary>構築法の初期ルート。どこかで注文を入れられる車両・位置がなくなったら null（貪欲なので、解があっても失敗しうる）。</summary>
        public static Plan? TryConstruct(DeliveryRound round) => TryConstruct(round, ByAmount(round));

        internal static Plan? TryConstruct(DeliveryRound round, int[] orders)
        {
            var routes = NewRoutes(round.Vehicles.Count);
            var costs = new long[routes.Length];
            foreach (var order in orders)
            {
                var insertion = BestInsertion(round, routes, costs, order, -1);
                if (insertion.Vehicle < 0) { return null; }
                Apply(routes, costs, insertion);
            }

            return ToPlan(routes);
        }

        /// <summary>局所探索。<paramref name="trace"/> があれば改善の段を足す。</summary>
        public static Plan Improve(DeliveryRound round, Plan start, List<Improvement>? trace)
        {
            var routes = NewRoutes(start.VehicleCount);
            var costs = new long[routes.Length];
            for (var v = 0; v < routes.Length; v++)
            {
                routes[v].AddRange(start.Route(v));
                costs[v] = RouteEvaluator.RouteCost(round, v, routes[v]);
                if (costs[v] == RouteEvaluator.Infeasible) { throw new ArgumentException($"車両 {v} の列が容量・走行距離の上限を超えるか届きません。", nameof(start)); }
            }

            while (true)
            {
                ImprovementKind kind;
                if (TryRelocate(round, routes, costs)) { kind = ImprovementKind.Relocate; }
                else if (TryMoveJob(round, routes, costs)) { kind = ImprovementKind.MoveJob; }
                else if (TryTwoOpt(round, routes, costs)) { kind = ImprovementKind.TwoOpt; }
                else if (TrySwap(round, routes, costs)) { kind = ImprovementKind.Swap; }
                else { break; }

                trace?.Add(new Improvement(kind, Sum(costs)));
            }

            return ToPlan(routes);
        }

        /// <summary>案の総距離（容量を超える・届かない列があれば <see cref="RouteEvaluator.Infeasible"/>）。</summary>
        public static long Total(DeliveryRound round, Plan plan)
        {
            var total = 0L;
            for (var v = 0; v < plan.VehicleCount; v++)
            {
                var cost = RouteEvaluator.RouteCost(round, v, plan.Route(v));
                if (cost == RouteEvaluator.Infeasible) { return RouteEvaluator.Infeasible; }
                total += cost;
            }

            return total;
        }

        private static int[] ByAmount(DeliveryRound round)
        {
            var orders = new int[round.Orders.Count];
            for (var i = 0; i < orders.Length; i++) { orders[i] = i; }
            Array.Sort(orders, (x, y) =>
            {
                var byAmount = round.Orders[y].Amount.CompareTo(round.Orders[x].Amount);
                return byAmount != 0 ? byAmount : x.CompareTo(y);
            });
            return orders;
        }

        private readonly struct Insertion
        {
            public Insertion(int vehicle, int order, int pickupAt, int deliverAt, long cost)
            {
                Vehicle = vehicle;
                Order = order;
                PickupAt = pickupAt;
                DeliverAt = deliverAt;
                Cost = cost;
            }

            public int Vehicle { get; }

            public int Order { get; }

            /// <summary>「積む」を入れる位置（元の列の位置）。</summary>
            public int PickupAt { get; }

            /// <summary>「届ける」を入れる位置（「積む」を入れた後の列の位置）。</summary>
            public int DeliverAt { get; }

            /// <summary>入れた後のその車両の距離。</summary>
            public long Cost { get; }

            public static Insertion None => new(-1, -1, -1, -1, RouteEvaluator.Infeasible);
        }

        /// <summary>
        /// 注文を入れて距離の増分が最小になる車両・位置（同じなら車両・積む位置・届ける位置の小さい順）。
        /// <paramref name="onlyVehicle"/> が 0 以上ならその車両だけ。入れられなければ <see cref="Insertion.None"/>。
        /// </summary>
        private static Insertion BestInsertion(DeliveryRound round, List<Job>[] routes, long[] costs, int order, int onlyVehicle)
        {
            var best = Insertion.None;
            var bestDelta = long.MaxValue;
            var buffer = new List<Job>();
            for (var v = 0; v < routes.Length; v++)
            {
                if (onlyVehicle >= 0 && v != onlyVehicle) { continue; }
                var route = routes[v];
                for (var i = 0; i <= route.Count; i++)
                {
                    for (var j = i + 1; j <= route.Count + 1; j++)
                    {
                        buffer.Clear();
                        buffer.AddRange(route);
                        buffer.Insert(i, Job.Pickup(order));
                        buffer.Insert(j, Job.Deliver(order));
                        var cost = RouteEvaluator.RouteCost(round, v, buffer);
                        if (cost == RouteEvaluator.Infeasible) { continue; }
                        var delta = cost - costs[v];
                        if (delta < bestDelta)
                        {
                            bestDelta = delta;
                            best = new Insertion(v, order, i, j, cost);
                        }
                    }
                }
            }

            return best;
        }

        private static void Apply(List<Job>[] routes, long[] costs, Insertion insertion)
        {
            var route = routes[insertion.Vehicle];
            route.Insert(insertion.PickupAt, Job.Pickup(insertion.Order));
            route.Insert(insertion.DeliverAt, Job.Deliver(insertion.Order));
            costs[insertion.Vehicle] = insertion.Cost;
        }

        private static bool TryRelocate(DeliveryRound round, List<Job>[] routes, long[] costs)
        {
            for (var order = 0; order < round.Orders.Count; order++)
            {
                var owner = Owner(routes, order);
                var reduced = routes[owner].FindAll(j => j.Order != order);
                var reducedCost = RouteEvaluator.RouteCost(round, owner, reduced);
                var trial = (List<Job>[])routes.Clone();
                trial[owner] = reduced;
                var trialCosts = (long[])costs.Clone();
                trialCosts[owner] = reducedCost;
                var insertion = BestInsertion(round, trial, trialCosts, order, -1);
                if (insertion.Vehicle < 0) { continue; }
                var after = Sum(trialCosts) - trialCosts[insertion.Vehicle] + insertion.Cost;
                if (after >= Sum(costs)) { continue; }
                trial[insertion.Vehicle] = new List<Job>(trial[insertion.Vehicle]);
                Apply(trial, trialCosts, insertion);
                Array.Copy(trial, routes, routes.Length);
                Array.Copy(trialCosts, costs, costs.Length);
                return true;
            }

            return false;
        }

        private static bool TryMoveJob(DeliveryRound round, List<Job>[] routes, long[] costs)
        {
            var buffer = new List<Job>();
            for (var v = 0; v < routes.Length; v++)
            {
                var route = routes[v];
                for (var from = 0; from < route.Count; from++)
                {
                    for (var to = 0; to < route.Count; to++)
                    {
                        if (to == from) { continue; }
                        buffer.Clear();
                        buffer.AddRange(route);
                        var job = buffer[from];
                        buffer.RemoveAt(from);
                        buffer.Insert(to, job);
                        if (TryAccept(round, routes, costs, v, buffer)) { return true; }
                    }
                }
            }

            return false;
        }

        private static bool TryTwoOpt(DeliveryRound round, List<Job>[] routes, long[] costs)
        {
            var buffer = new List<Job>();
            for (var v = 0; v < routes.Length; v++)
            {
                var route = routes[v];
                for (var i = 0; i < route.Count; i++)
                {
                    for (var j = i + 1; j < route.Count; j++)
                    {
                        buffer.Clear();
                        buffer.AddRange(route);
                        buffer.Reverse(i, j - i + 1);
                        if (TryAccept(round, routes, costs, v, buffer)) { return true; }
                    }
                }
            }

            return false;
        }

        private static bool TrySwap(DeliveryRound round, List<Job>[] routes, long[] costs)
        {
            for (var a = 0; a < round.Orders.Count; a++)
            {
                var va = Owner(routes, a);
                for (var b = a + 1; b < round.Orders.Count; b++)
                {
                    var vb = Owner(routes, b);
                    if (va == vb) { continue; }
                    var trial = (List<Job>[])routes.Clone();
                    var trialCosts = (long[])costs.Clone();
                    trial[va] = routes[va].FindAll(j => j.Order != a);
                    trial[vb] = routes[vb].FindAll(j => j.Order != b);
                    trialCosts[va] = RouteEvaluator.RouteCost(round, va, trial[va]);
                    trialCosts[vb] = RouteEvaluator.RouteCost(round, vb, trial[vb]);
                    var intoA = BestInsertion(round, trial, trialCosts, b, va);
                    if (intoA.Vehicle < 0) { continue; }
                    Apply(trial, trialCosts, intoA);
                    var intoB = BestInsertion(round, trial, trialCosts, a, vb);
                    if (intoB.Vehicle < 0) { continue; }
                    Apply(trial, trialCosts, intoB);
                    if (Sum(trialCosts) >= Sum(costs)) { continue; }
                    Array.Copy(trial, routes, routes.Length);
                    Array.Copy(trialCosts, costs, costs.Length);
                    return true;
                }
            }

            return false;
        }

        /// <summary>1 台の列を差し替える候補：形（積む → 届ける の順）が保たれ、距離が真に減るなら採る。</summary>
        private static bool TryAccept(DeliveryRound round, List<Job>[] routes, long[] costs, int vehicle, List<Job> candidate)
        {
            if (!PickupsFirst(candidate)) { return false; }
            var cost = RouteEvaluator.RouteCost(round, vehicle, candidate);
            if (cost >= costs[vehicle]) { return false; }
            routes[vehicle] = new List<Job>(candidate);
            costs[vehicle] = cost;
            return true;
        }

        private static bool PickupsFirst(List<Job> route)
        {
            for (var i = 0; i < route.Count; i++)
            {
                if (route[i].IsPickup) { continue; }
                var picked = false;
                for (var k = 0; k < i; k++)
                {
                    if (route[k].IsPickup && route[k].Order == route[i].Order) { picked = true; }
                }

                if (!picked) { return false; }
            }

            return true;
        }

        private static int Owner(List<Job>[] routes, int order)
        {
            for (var v = 0; v < routes.Length; v++)
            {
                if (routes[v].Exists(j => j.Order == order)) { return v; }
            }

            throw new InvalidOperationException($"注文 {order} がどの車両にもありません。");
        }

        private static long Sum(long[] costs)
        {
            var total = 0L;
            foreach (var c in costs) { total += c; }
            return total;
        }

        private static List<Job>[] NewRoutes(int vehicles)
        {
            var routes = new List<Job>[vehicles];
            for (var v = 0; v < vehicles; v++) { routes[v] = new List<Job>(); }
            return routes;
        }

        private static Plan ToPlan(List<Job>[] routes)
        {
            var lists = new IReadOnlyList<Job>[routes.Length];
            for (var v = 0; v < routes.Length; v++) { lists[v] = routes[v]; }
            return Plan.FromRoutes(lists);
        }
    }
}
