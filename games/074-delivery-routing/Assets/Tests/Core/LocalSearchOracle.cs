using System;
using System.Collections.Generic;

namespace Game.Core.Tests
{
    /// <summary>
    /// 局所探索の独立した照合（素朴な全列挙）。Optimizer の 3 つの近傍と、それに含まれる作業の移動を、探索の実装を使わずに定義どおり全て並べ、
    /// 形の不変条件を満たす候補を <see cref="Plan"/> にして <see cref="RouteEvaluator.Evaluate"/> だけで出発できるか・総距離を比べる。
    /// <list type="bullet">
    /// <item>入れ直し：注文 1 件の「積む」「届ける」を外し、どれかの車両（元の車両を含む）の任意の位置 i &lt; j に入れ直す。</item>
    /// <item>作業の移動：1 台の列の作業 1 つを別の位置へ動かす（入れ直しの候補に含まれる。探索の近傍からは外した）。</item>
    /// <item>区間の反転：1 台の列の区間 [i, j]（i &lt; j）を逆順にする。</item>
    /// <item>入れ替え：別の車両の注文 a・b を外し、b を a の車両の任意の位置に、a を b の車両の任意の位置に入れる。</item>
    /// </list>
    /// </summary>
    public static class LocalSearchOracle
    {
        /// <summary>総距離が真に減って出発できる近傍の案を 1 つ返す（なければ null）。</summary>
        public static (ImprovementKind Kind, Plan Plan)? FindImprovement(DeliveryRound round, Plan plan)
        {
            var current = RouteEvaluator.Evaluate(round, plan);
            if (!current.IsComplete) { throw new ArgumentException("出発できる案から調べる。", nameof(plan)); }
            var total = current.TotalDistance;
            var routes = Routes(plan);
            Plan? found = null;

            bool Try(List<Job>[] candidate)
            {
                if (!WellFormed(candidate)) { return false; }
                var p = Plan.FromRoutes(candidate);
                var e = RouteEvaluator.Evaluate(round, p);
                if (!e.IsComplete || e.TotalDistance >= total) { return false; }
                found = p;
                return true;
            }

            // 入れ直し
            for (var order = 0; order < round.Orders.Count; order++)
            {
                var owner = plan.VehicleOf(order);
                var reduced = Copy(routes);
                reduced[owner].RemoveAll(j => j.Order == order);
                for (var v = 0; v < routes.Length; v++)
                {
                    foreach (var route in Insertions(reduced[v], order))
                    {
                        var candidate = Copy(reduced);
                        candidate[v] = route;
                        if (Try(candidate)) { return (ImprovementKind.Relocate, found!); }
                    }
                }
            }

            // 作業の移動（1 作業を別の位置へ。結果は必ず入れ直しの候補に含まれるので、入れ直しに改善がなければここも見つからない。探索は持たない）
            for (var v = 0; v < routes.Length; v++)
            {
                for (var from = 0; from < routes[v].Count; from++)
                {
                    for (var to = 0; to < routes[v].Count; to++)
                    {
                        if (to == from) { continue; }
                        var candidate = Copy(routes);
                        var job = candidate[v][from];
                        candidate[v].RemoveAt(from);
                        candidate[v].Insert(to, job);
                        if (Try(candidate)) { return (ImprovementKind.Relocate, found!); }
                    }
                }
            }

            // 区間の反転
            for (var v = 0; v < routes.Length; v++)
            {
                for (var i = 0; i < routes[v].Count; i++)
                {
                    for (var j = i + 1; j < routes[v].Count; j++)
                    {
                        var candidate = Copy(routes);
                        candidate[v].Reverse(i, j - i + 1);
                        if (Try(candidate)) { return (ImprovementKind.TwoOpt, found!); }
                    }
                }
            }

            // 入れ替え
            for (var a = 0; a < round.Orders.Count; a++)
            {
                for (var b = a + 1; b < round.Orders.Count; b++)
                {
                    var va = plan.VehicleOf(a);
                    var vb = plan.VehicleOf(b);
                    if (va == vb) { continue; }
                    var reduced = Copy(routes);
                    reduced[va].RemoveAll(j => j.Order == a);
                    reduced[vb].RemoveAll(j => j.Order == b);
                    foreach (var intoA in Insertions(reduced[va], b))
                    {
                        foreach (var intoB in Insertions(reduced[vb], a))
                        {
                            var candidate = Copy(reduced);
                            candidate[va] = intoA;
                            candidate[vb] = intoB;
                            if (Try(candidate)) { return (ImprovementKind.Swap, found!); }
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>注文の「積む」を i に、「届ける」を j（i &lt; j、積む を入れた後の位置）に入れた全ての列。</summary>
        private static IEnumerable<List<Job>> Insertions(List<Job> route, int order)
        {
            for (var i = 0; i <= route.Count; i++)
            {
                for (var j = i + 1; j <= route.Count + 1; j++)
                {
                    var r = new List<Job>(route);
                    r.Insert(i, Job.Pickup(order));
                    r.Insert(j, Job.Deliver(order));
                    yield return r;
                }
            }
        }

        /// <summary>各注文が 1 台に「積む → 届ける」の順で 1 回ずつ（Plan が受け付ける形）。</summary>
        private static bool WellFormed(List<Job>[] routes)
        {
            foreach (var route in routes)
            {
                var picked = new HashSet<int>();
                foreach (var job in route)
                {
                    if (job.IsPickup) { picked.Add(job.Order); }
                    else if (!picked.Contains(job.Order)) { return false; }
                }
            }

            return true;
        }

        private static List<Job>[] Routes(Plan plan)
        {
            var routes = new List<Job>[plan.VehicleCount];
            for (var v = 0; v < routes.Length; v++) { routes[v] = new List<Job>(plan.Route(v)); }
            return routes;
        }

        private static List<Job>[] Copy(List<Job>[] routes)
        {
            var copy = new List<Job>[routes.Length];
            for (var v = 0; v < routes.Length; v++) { copy[v] = new List<Job>(routes[v]); }
            return copy;
        }
    }
}
