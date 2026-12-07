using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>厳密解：最小の総距離と、それを実現する案。</summary>
    public sealed class ExactSolution
    {
        internal ExactSolution(long total, Plan plan)
        {
            Total = total;
            Plan = plan;
        }

        public long Total { get; }

        public Plan Plan { get; }
    }

    /// <summary>
    /// 厳密な最適値。注文ごとの状態（0 ＝ 未積載・1 ＝ 積載中・2 ＝ 配達済み）を 3 進数にまとめ、車両ごとに
    /// 「今の場所 × 状態 → 残りを全て片付けて所属倉庫へ戻る最小距離」の表を作る。作業 1 つで状態のどれかの桁が必ず増えるので、
    /// 状態を桁の和の大きい順に埋めれば 1 回の走査で決まる（3^n × サイト数 × n）。
    /// 車両に割り当てない注文は「配達済み」から始めれば、同じ表が全ての割り当てに使える。最後に割り当て（車両数^n）を総当たりする。
    /// 作業の列は評価器（<see cref="RouteEvaluator"/>）と同じ規則で数えるので、復元した案の評価は最適値と一致する。
    /// 走行距離の上限は、車両ごとの注文の集合の最小距離が上限を超える割り当てを除くだけでよい（最小で超えるなら、その集合はどう回っても超える）。
    /// </summary>
    public static class ExactSolver
    {
        private const long None = long.MaxValue;

        public static ExactSolution Solve(DeliveryRound round)
        {
            var n = round.Orders.Count;
            var states = Pow3(n);
            var vehicles = round.Vehicles.Count;
            var tables = new Table[vehicles];
            var costByMask = new long[vehicles][];
            for (var v = 0; v < vehicles; v++)
            {
                tables[v] = Build(round, v, states);
                costByMask[v] = new long[1 << n];
                for (var mask = 0; mask < costByMask[v].Length; mask++)
                {
                    var cost = tables[v].Cost(StartState(mask, n), round.Vehicles[v].Home);
                    costByMask[v][mask] = cost > round.Vehicles[v].Range ? None : cost;
                }
            }

            // 割り当ての総当たり：注文 i を車両 assign[i] へ。車両ごとの注文の集合（ビット）を数え上げ、真に小さいときだけ更新する。
            var assign = new int[n];
            var masks = new int[vehicles];
            var best = None;
            var bestMasks = new int[vehicles];
            var combinations = 1L;
            for (var i = 0; i < n; i++) { combinations *= vehicles; }
            for (var k = 0L; k < combinations; k++)
            {
                Array.Clear(masks, 0, vehicles);
                var rest = k;
                for (var i = 0; i < n; i++)
                {
                    assign[i] = (int)(rest % vehicles);
                    rest /= vehicles;
                    masks[assign[i]] |= 1 << i;
                }

                var total = 0L;
                for (var v = 0; v < vehicles && total != None; v++)
                {
                    var cost = costByMask[v][masks[v]];
                    total = cost == None ? None : total + cost;
                }

                if (total < best)
                {
                    best = total;
                    Array.Copy(masks, bestMasks, vehicles);
                }
            }

            if (best == None) { throw new InvalidOperationException("全注文を配送できる案がありません（盤を Feasibility で確かめてください）。"); }

            var routes = new IReadOnlyList<Job>[vehicles];
            for (var v = 0; v < vehicles; v++) { routes[v] = tables[v].Route(StartState(bestMasks[v], n), round.Vehicles[v].Home); }
            return new ExactSolution(best, Plan.FromRoutes(routes));
        }

        /// <summary>集合（ビット）の注文を未積載、それ以外を配達済みにした状態。</summary>
        private static int StartState(int mask, int n)
        {
            var state = 0;
            var digit = 1;
            for (var i = 0; i < n; i++)
            {
                if ((mask & (1 << i)) == 0) { state += 2 * digit; }
                digit *= 3;
            }

            return state;
        }

        private static int Pow3(int n)
        {
            var value = 1;
            for (var i = 0; i < n; i++) { value *= 3; }
            return value;
        }

        private static Table Build(DeliveryRound round, int vehicle, int states)
        {
            var n = round.Orders.Count;
            var sites = round.Distances.SiteCount;
            var home = round.Vehicles[vehicle].Home;
            var capacity = round.Vehicles[vehicle].Capacity;
            var table = round.Distances;
            var cost = new long[states * sites];
            var choice = new int[states * sites];

            // 桁の和の大きい順に並べる（作業 1 つで和が 1 増えるので、後続の状態は先に埋まる）。
            var digitSum = new int[states];
            var load = new int[states];
            var order = new int[states];
            for (var s = 0; s < states; s++)
            {
                order[s] = s;
                var rest = s;
                for (var i = 0; i < n; i++)
                {
                    var d = rest % 3;
                    rest /= 3;
                    digitSum[s] += d;
                    if (d == 1) { load[s] += round.Orders[i].Amount; }
                }
            }

            Array.Sort(order, (x, y) => digitSum[y] != digitSum[x] ? digitSum[y].CompareTo(digitSum[x]) : x.CompareTo(y));
            var finished = states - 1;
            foreach (var s in order)
            {
                for (var at = 0; at < sites; at++)
                {
                    var index = (s * sites) + at;
                    choice[index] = -1;
                    if (s == finished)
                    {
                        cost[index] = at == home ? 0 : table.Connected(at, home) ? table.Distance(at, home) : None;
                        continue;
                    }

                    var best = None;
                    var digit = 1;
                    for (var i = 0; i < n; i++, digit *= 3)
                    {
                        var d = s / digit % 3;
                        if (d == 2) { continue; }
                        var o = round.Orders[i];
                        if (d == 0 && load[s] + o.Amount > capacity) { continue; }
                        var to = d == 0 ? o.Depot : o.Customer;
                        var step = at == to ? 0 : table.Connected(at, to) ? table.Distance(at, to) : None;
                        if (step == None) { continue; }
                        var rest = cost[((s + digit) * sites) + to];
                        if (rest == None) { continue; }
                        if (step + rest < best)
                        {
                            best = step + rest;
                            choice[index] = i;
                        }
                    }

                    cost[index] = best;
                }
            }

            return new Table(round, sites, cost, choice);
        }

        private sealed class Table
        {
            private readonly DeliveryRound _round;
            private readonly int _sites;
            private readonly long[] _cost;
            private readonly int[] _choice;

            public Table(DeliveryRound round, int sites, long[] cost, int[] choice)
            {
                _round = round;
                _sites = sites;
                _cost = cost;
                _choice = choice;
            }

            public long Cost(int state, int at) => _cost[(state * _sites) + at];

            public List<Job> Route(int state, int at)
            {
                var route = new List<Job>();
                while (true)
                {
                    var i = _choice[(state * _sites) + at];
                    if (i < 0) { return route; }
                    var digit = 1;
                    for (var k = 0; k < i; k++) { digit *= 3; }
                    var pickup = state / digit % 3 == 0;
                    route.Add(pickup ? Job.Pickup(i) : Job.Deliver(i));
                    var o = _round.Orders[i];
                    at = pickup ? o.Depot : o.Customer;
                    state += digit;
                }
            }
        }
    }
}
