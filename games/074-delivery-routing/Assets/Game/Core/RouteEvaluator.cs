using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>出発できない理由の種類。</summary>
    public enum PlanProblem
    {
        /// <summary>どの車両にも割り当てていない注文。</summary>
        Unassigned,

        /// <summary>積んだが届けていない注文。</summary>
        NotDelivered,

        /// <summary>作業の後の積載が容量を超える。</summary>
        OverCapacity,

        /// <summary>車両の走行距離が上限を超える。</summary>
        OverRange,

        /// <summary>通行止めで次の場所へ届かない。</summary>
        Unreachable,
    }

    /// <summary>
    /// 出発できない理由。注文の問題は <see cref="Order"/>、車両の問題は <see cref="Vehicle"/> と <see cref="JobIndex"/>（その作業の後・その作業へ向かう区間。
    /// 走行距離の超過は列の長さ）。<see cref="Value"/> は容量超過なら積載、走行距離の超過なら距離。
    /// </summary>
    public readonly struct PlanIssue
    {
        public PlanIssue(PlanProblem problem, int order, int vehicle, int jobIndex, long value)
        {
            Problem = problem;
            Order = order;
            Vehicle = vehicle;
            JobIndex = jobIndex;
            Value = value;
        }

        public PlanProblem Problem { get; }

        public int Order { get; }

        public int Vehicle { get; }

        /// <summary>作業の位置。所属倉庫へ戻る区間なら列の長さ。</summary>
        public int JobIndex { get; }

        /// <summary>容量超過のときの積載、走行距離の超過のときの距離。</summary>
        public long Value { get; }

        public override string ToString() => $"{Problem}(注文{Order} 車両{Vehicle} 位置{JobIndex} 値{Value})";
    }

    /// <summary>停車：続けて同じ場所で行う作業のまとまり。</summary>
    public readonly struct Visit
    {
        public Visit(int site, int firstJob, int jobCount)
        {
            Site = site;
            FirstJob = firstJob;
            JobCount = jobCount;
        }

        public int Site { get; }

        public int FirstJob { get; }

        public int JobCount { get; }
    }

    /// <summary>1 台の評価。</summary>
    public sealed class VehicleEvaluation
    {
        internal VehicleEvaluation(int vehicle, long distance, int[] loads, Visit[] stops)
        {
            Vehicle = vehicle;
            Distance = distance;
            Loads = Array.AsReadOnly(loads);
            Stops = Array.AsReadOnly(stops);
        }

        public int Vehicle { get; }

        /// <summary>所属倉庫を出て戻るまでの距離（届かない区間は数えない）。</summary>
        public long Distance { get; }

        /// <summary>作業ごとの、その作業の後の積載。</summary>
        public ReadOnlyCollection<int> Loads { get; }

        /// <summary>作業の場所への停車（所属倉庫の出発と帰着は含まない。出発地で積む作業は所属倉庫への停車になる）。</summary>
        public ReadOnlyCollection<Visit> Stops { get; }
    }

    /// <summary>案の評価：総距離・車両ごとの積載と停車・出発できない理由。</summary>
    public sealed class Evaluation
    {
        internal Evaluation(long total, VehicleEvaluation[] vehicles, List<PlanIssue> issues, int deliveredCount)
        {
            TotalDistance = total;
            Vehicles = Array.AsReadOnly(vehicles);
            Issues = issues.AsReadOnly();
            DeliveredCount = deliveredCount;
        }

        public long TotalDistance { get; }

        public ReadOnlyCollection<VehicleEvaluation> Vehicles { get; }

        public ReadOnlyCollection<PlanIssue> Issues { get; }

        /// <summary>案の中で「積む → 届ける」がそろった注文の数（容量・届くかは別に <see cref="Issues"/> が見る）。</summary>
        public int DeliveredCount { get; }

        /// <summary>出発できる（全注文を割り当て、積んで届け、容量と走行距離の上限を超えず、全区間が届く）。</summary>
        public bool IsComplete => Issues.Count == 0;
    }

    /// <summary>
    /// 案の評価。人の案・構築法・局所探索・厳密解の復元・再生の全てがこの規則を通る：
    /// 車両は所属倉庫から出て作業の列の順に場所へ寄り（前と同じ場所なら距離 0）、最後に所属倉庫へ戻る。
    /// 積載は「積む」で注文の量だけ増え、「届ける」で減る。全ての作業の後で積載 ≤ 容量なら容量を超えない（区間の積載は直前の作業の後の積載）。
    /// 車両ごとの距離は走行距離の上限以下でなければならない。
    /// </summary>
    public static class RouteEvaluator
    {
        /// <summary>容量・走行距離の上限を超える・届かない列の <see cref="RouteCost"/>。</summary>
        public const long Infeasible = long.MaxValue;

        public static Evaluation Evaluate(DeliveryRound round, Plan plan)
        {
            if (plan.VehicleCount != round.Vehicles.Count) { throw new ArgumentException("案の車両の数が盤と違います。", nameof(plan)); }
            var issues = new List<PlanIssue>();
            var vehicles = new VehicleEvaluation[plan.VehicleCount];
            var total = 0L;
            var delivered = 0;
            for (var v = 0; v < vehicles.Length; v++)
            {
                var route = plan.Route(v);
                foreach (var job in route)
                {
                    if (job.Order >= round.Orders.Count) { throw new ArgumentException($"注文 {job.Order} は盤にありません。", nameof(plan)); }
                }

                var loads = new int[route.Count];
                var distance = Walk(round, v, route, loads, issues);
                vehicles[v] = new VehicleEvaluation(v, distance, loads, Group(round, route));
                total += distance;
            }

            foreach (var order in round.Orders)
            {
                var owner = plan.VehicleOf(order.Id);
                if (owner < 0) { issues.Add(new PlanIssue(PlanProblem.Unassigned, order.Id, -1, -1, 0)); }
                else if (!plan.Contains(owner, Job.Deliver(order.Id))) { issues.Add(new PlanIssue(PlanProblem.NotDelivered, order.Id, owner, -1, 0)); }
                else { delivered++; }
            }

            return new Evaluation(total, vehicles, issues, delivered);
        }

        /// <summary>
        /// 1 台の列の距離。容量・走行距離の上限を超える・届かない区間があれば <see cref="Infeasible"/>（探索用。割り当ての漏れは見ない）。
        /// 事前条件：<paramref name="route"/> は <see cref="Plan"/> の形の不変条件（注文ごとに「積む」がちょうど 1 つ・「届ける」は高々 1 つでその後ろ）を満たす。
        /// 形は確かめない（積載が負になる列も、別の注文の荷で届ける列も距離を返す）ので、形を保つ近傍だけが呼ぶ（Optimizer の <c>PickupsFirst</c>）。
        /// 外からは形を確かめた <see cref="Plan"/> を <see cref="Evaluate"/> で評価する。
        /// </summary>
        internal static long RouteCost(DeliveryRound round, int vehicle, IReadOnlyList<Job> route) => Walk(round, vehicle, route, null, null);

        /// <summary>
        /// 列をたどって距離を数える。<paramref name="issues"/> が null なら、容量超過・走行距離の超過・届かない区間で <see cref="Infeasible"/> を返して止まる。
        /// null でなければ理由を足して最後までたどる（届かない区間は距離に数えない）。
        /// </summary>
        private static long Walk(DeliveryRound round, int vehicle, IReadOnlyList<Job> route, int[]? loads, List<PlanIssue>? issues)
        {
            var capacity = round.Vehicles[vehicle].Capacity;
            var home = round.Vehicles[vehicle].Home;
            var table = round.Distances;
            var at = home;
            var load = 0;
            var distance = 0L;
            for (var i = 0; i <= route.Count; i++)
            {
                var site = i < route.Count ? route[i].Site(round) : home;
                if (site != at)
                {
                    if (table.Connected(at, site)) { distance += table.Distance(at, site); }
                    else if (issues == null) { return Infeasible; }
                    else { issues.Add(new PlanIssue(PlanProblem.Unreachable, i < route.Count ? route[i].Order : -1, vehicle, i, load)); }
                    at = site;
                }

                if (i == route.Count) { break; }
                var job = route[i];
                load += job.IsPickup ? round.Orders[job.Order].Amount : -round.Orders[job.Order].Amount;
                if (loads != null) { loads[i] = load; }
                if (load > capacity)
                {
                    if (issues == null) { return Infeasible; }
                    issues.Add(new PlanIssue(PlanProblem.OverCapacity, job.Order, vehicle, i, load));
                }
            }

            if (distance > round.Vehicles[vehicle].Range)
            {
                if (issues == null) { return Infeasible; }
                issues.Add(new PlanIssue(PlanProblem.OverRange, -1, vehicle, route.Count, distance));
            }

            return distance;
        }

        private static Visit[] Group(DeliveryRound round, ReadOnlyCollection<Job> route)
        {
            var stops = new List<Visit>();
            var i = 0;
            while (i < route.Count)
            {
                var site = route[i].Site(round);
                var first = i;
                while (i < route.Count && route[i].Site(round) == site) { i++; }
                stops.Add(new Visit(site, first, i - first));
            }

            return stops.ToArray();
        }
    }
}
