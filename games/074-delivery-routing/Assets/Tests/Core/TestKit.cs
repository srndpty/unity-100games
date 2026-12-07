using System;
using System.Collections.Generic;
using System.Globalization;
using IntGeometry;

namespace Game.Core.Tests
{
    /// <summary>テストの道具：小さな道路網と、手で組む盤。</summary>
    internal static class TestKit
    {
        /// <summary>
        /// 小さな道路網：倉庫 A(0)・B(1)、配送先 C0(2)・C1(3)・C2(4)、交差点 J(5)。
        /// 道路：A–J 10、B–J 10、J–C0 5、J–C1 7、C1–C2 4、A–C0 30（番号 0〜5）。
        /// </summary>
        public static RoadMap Small()
        {
            var nodes = new List<RoadNode>
            {
                new("A", NodeKind.Depot, new Vec2i(0, 0)),
                new("B", NodeKind.Depot, new Vec2i(20, 0)),
                new("C0", NodeKind.Customer, new Vec2i(10, 10)),
                new("C1", NodeKind.Customer, new Vec2i(10, -10)),
                new("C2", NodeKind.Customer, new Vec2i(10, -20)),
                new("J", NodeKind.Junction, new Vec2i(10, 0)),
            };
            var roads = new List<Road>
            {
                new(0, 5, 10), new(1, 5, 10), new(5, 2, 5), new(5, 3, 7), new(3, 4, 4), new(0, 2, 30),
            };
            return new RoadMap(nodes, roads);
        }

        public static bool[] Open(RoadMap map) => new bool[map.Roads.Count];

        public static bool[] Closed(RoadMap map, params int[] roads)
        {
            var closed = Open(map);
            foreach (var r in roads) { closed[r] = true; }
            return closed;
        }

        /// <summary>
        /// 文字列で書いた盤。注文は「A-C0:3」（倉庫 A から配送先 0 へ量 3）を空白で区切って並べ、車両は「A:10」（所属倉庫 A・容量 10・走行距離の上限なし）
        /// か「A:10:50」（上限 50）。
        /// </summary>
        public static DeliveryRound Round(RoadMap map, bool[] closed, string orders, string vehicles)
        {
            var orderList = new List<(int, int, int)>();
            foreach (var item in orders.Split(' '))
            {
                var parts = item.Split('-', ':');
                orderList.Add((parts[0][0] - 'A', parts[1][1] - '0', int.Parse(parts[2], CultureInfo.InvariantCulture)));
            }

            var fleet = new List<(int, int, int)>();
            foreach (var item in vehicles.Split(' '))
            {
                var parts = item.Split(':');
                var range = parts.Length > 2 ? int.Parse(parts[2], CultureInfo.InvariantCulture) : RoutingConfig.MaxRange;
                fleet.Add((parts[0][0] - 'A', int.Parse(parts[1], CultureInfo.InvariantCulture), range));
            }

            return Round(map, closed, orderList.ToArray(), fleet.ToArray());
        }

        /// <summary>注文を（倉庫, 配送先の番号, 量）で並べた盤。車両は（所属倉庫, 容量, 走行距離の上限）。</summary>
        public static DeliveryRound Round(RoadMap map, bool[] closed, (int Depot, int Customer, int Amount)[] orders, (int Home, int Capacity, int Range)[] vehicles)
        {
            var list = new Order[orders.Length];
            for (var i = 0; i < orders.Length; i++) { list[i] = new Order(i, orders[i].Depot, map.CustomerSite(orders[i].Customer), orders[i].Amount); }
            var fleet = new Vehicle[vehicles.Length];
            for (var v = 0; v < vehicles.Length; v++) { fleet[v] = new Vehicle(v, vehicles[v].Home, vehicles[v].Capacity, vehicles[v].Range); }
            return new DeliveryRound(map, closed, list, fleet, 1);
        }

        /// <summary>
        /// 乱数の盤（小さな道路網、注文 <paramref name="orders"/> 件、車両 2〜3 台、半分の盤は走行距離の上限 40〜120）。
        /// 構築法で出発できる案が作れるまで引き直す（生成と同じ条件）。
        /// </summary>
        public static DeliveryRound RandomRound(RandomSeries random, int orders, int maxCapacity)
        {
            var map = Small();
            while (true)
            {
                var limited = random.Chance(50);
                var vehicles = new (int, int, int)[random.Range(2, 3)];
                for (var v = 0; v < vehicles.Length; v++) { vehicles[v] = (random.Next(2), random.Range(3, maxCapacity), limited ? random.Range(40, 120) : RoutingConfig.MaxRange); }
                var list = new (int, int, int)[orders];
                for (var i = 0; i < orders; i++) { list[i] = (random.Next(2), random.Next(3), random.Range(1, 5)); }
                var round = Round(map, Open(map), list, vehicles);
                if (Feasibility.Check(round).Count == 0 && Optimizer.TryConstruct(round) != null) { return round; }
            }
        }

        /// <summary>
        /// 自明な案：注文ごとに、番号の小さい「届いて積める」車両へ「積む → 届ける」を足す（1 度に 1 件しか積まないので容量を超えない）。
        /// 走行距離の上限は見ないので、上限のない盤でだけ出発できるとは限らない比較の基準に使う。
        /// </summary>
        public static Plan TrivialPlan(DeliveryRound round)
        {
            var plan = Plan.Empty(round.Vehicles.Count);
            foreach (var order in round.Orders)
            {
                foreach (var v in round.Vehicles)
                {
                    if (!round.Distances.Connected(v.Home, order.Depot) || v.Capacity < order.Amount) { continue; }
                    plan = plan.Append(v.Id, Job.Pickup(order.Id)).Append(v.Id, Job.Deliver(order.Id));
                    break;
                }
            }

            return plan;
        }

        public static RoutingConfig Config() => new();

        /// <summary>案の 1 台の作業の列を「積0 届0」の形で。</summary>
        public static string Jobs(Plan plan, int vehicle) => string.Join(" ", plan.Route(vehicle));

        /// <summary>問題の一覧を空白区切りの文字列で。</summary>
        public static string Issues(IEnumerable<OrderIssue> issues) => string.Join(" ", issues);

        public static DeliveryRound Standard(int seed) => RoundGenerator.Generate(Config(), StandardMap.Create(), seed);

        /// <summary>案の全ての車両で、全ての作業の後の積載が容量以下か。</summary>
        public static bool WithinCapacity(DeliveryRound round, Plan plan)
        {
            var evaluation = RouteEvaluator.Evaluate(round, plan);
            for (var v = 0; v < plan.VehicleCount; v++)
            {
                foreach (var load in evaluation.Vehicles[v].Loads)
                {
                    if (load > round.Vehicles[v].Capacity || load < 0) { return false; }
                }
            }

            return true;
        }

        /// <summary>素朴な参照の最適値：割り当てを総当たりし、各車両の作業の全ての並び（積む → 届けるの順のもの）の最小を足す。</summary>
        public static long BruteForceOptimum(DeliveryRound round)
        {
            var n = round.Orders.Count;
            var vehicles = round.Vehicles.Count;
            var combinations = (int)Math.Pow(vehicles, n);
            var best = long.MaxValue;
            for (var k = 0; k < combinations; k++)
            {
                var groups = new List<int>[vehicles];
                for (var v = 0; v < vehicles; v++) { groups[v] = new List<int>(); }
                var rest = k;
                for (var i = 0; i < n; i++)
                {
                    groups[rest % vehicles].Add(i);
                    rest /= vehicles;
                }

                var total = 0L;
                for (var v = 0; v < vehicles && total != long.MaxValue; v++)
                {
                    var cost = BestOrdering(round, v, groups[v]);
                    total = cost == long.MaxValue ? long.MaxValue : total + cost;
                }

                best = Math.Min(best, total);
            }

            return best;
        }

        private static long BestOrdering(DeliveryRound round, int vehicle, List<int> orders)
        {
            var jobs = new List<Job>();
            foreach (var o in orders)
            {
                jobs.Add(Job.Pickup(o));
                jobs.Add(Job.Deliver(o));
            }

            var best = long.MaxValue;
            Permute(jobs, 0, permutation =>
            {
                for (var i = 0; i < permutation.Count; i++)
                {
                    if (permutation[i].IsPickup) { continue; }
                    if (permutation.IndexOf(Job.Pickup(permutation[i].Order)) > i) { return; }
                }

                best = Math.Min(best, RouteEvaluator.RouteCost(round, vehicle, permutation));
            });
            return best;
        }

        private static void Permute(List<Job> jobs, int k, Action<List<Job>> visit)
        {
            if (k == jobs.Count)
            {
                visit(jobs);
                return;
            }

            for (var i = k; i < jobs.Count; i++)
            {
                (jobs[k], jobs[i]) = (jobs[i], jobs[k]);
                Permute(jobs, k + 1, visit);
                (jobs[k], jobs[i]) = (jobs[i], jobs[k]);
            }
        }
    }
}
