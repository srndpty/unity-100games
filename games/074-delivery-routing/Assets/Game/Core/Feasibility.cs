using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>注文が配送できない理由。</summary>
    public enum OrderProblem
    {
        /// <summary>通行止めで出荷倉庫から配送先へ届かない。</summary>
        CustomerUnreachable,

        /// <summary>どの車両の所属倉庫からも出荷倉庫へ届かない。</summary>
        NoVehicleReaches,

        /// <summary>出荷倉庫へ届く車両のどれも、量を積めない。</summary>
        TooHeavy,

        /// <summary>届いて積める車両のどれも、この注文だけを運ぶ往復（所属倉庫 → 出荷倉庫 → 配送先 → 所属倉庫）でさえ走行距離の上限を超える。</summary>
        TooFar,
    }

    /// <summary>注文の問題（注文の番号と理由）。</summary>
    public readonly struct OrderIssue
    {
        public OrderIssue(int order, OrderProblem problem)
        {
            Order = order;
            Problem = problem;
        }

        public int Order { get; }

        public OrderProblem Problem { get; }

        public override string ToString() => $"注文{Order}:{Problem}";
    }

    /// <summary>
    /// 注文ごとに配送できない理由の検出（道路は無向なので、届くことは同じ連結成分にあること）。
    /// 走行距離の上限は車両に載せる注文の組み合わせで決まるので、ここで問題がなくても全注文を配送できるとは限らない。
    /// 盤の生成は、さらに構築法で出発できる案が作れることを確かめる（<see cref="RoundGenerator"/>）。
    /// </summary>
    public static class Feasibility
    {
        public static IReadOnlyList<OrderIssue> Check(DeliveryRound round)
        {
            var issues = new List<OrderIssue>();
            var table = round.Distances;
            foreach (var order in round.Orders)
            {
                if (!table.Connected(order.Depot, order.Customer)) { issues.Add(new OrderIssue(order.Id, OrderProblem.CustomerUnreachable)); }

                var reaches = false;
                var fits = false;
                var near = false;
                foreach (var v in round.Vehicles)
                {
                    if (!table.Connected(v.Home, order.Depot)) { continue; }
                    reaches = true;
                    if (v.Capacity < order.Amount) { continue; }
                    fits = true;
                    near |= table.Connected(order.Depot, order.Customer)
                        && (long)table.Distance(v.Home, order.Depot) + table.Distance(order.Depot, order.Customer) + table.Distance(order.Customer, v.Home) <= v.Range;
                }

                if (!reaches) { issues.Add(new OrderIssue(order.Id, OrderProblem.NoVehicleReaches)); }
                else if (!fits) { issues.Add(new OrderIssue(order.Id, OrderProblem.TooHeavy)); }
                else if (!near && table.Connected(order.Depot, order.Customer)) { issues.Add(new OrderIssue(order.Id, OrderProblem.TooFar)); }
            }

            return issues.AsReadOnly();
        }
    }
}
