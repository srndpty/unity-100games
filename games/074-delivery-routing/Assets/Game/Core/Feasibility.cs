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
    /// 無到達・積めない注文の検出。問題がなければ全注文が配送可能：注文ごとに、出荷倉庫へ届いて量を積める車両で
    /// 「積む → 届ける」を順に並べた案（<see cref="TrivialPlan"/>）が評価を通る（道路は無向なので、届くことは同じ連結成分にあること）。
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
                foreach (var v in round.Vehicles)
                {
                    if (!table.Connected(v.Home, order.Depot)) { continue; }
                    reaches = true;
                    fits |= v.Capacity >= order.Amount;
                }

                if (!reaches) { issues.Add(new OrderIssue(order.Id, OrderProblem.NoVehicleReaches)); }
                else if (!fits) { issues.Add(new OrderIssue(order.Id, OrderProblem.TooHeavy)); }
            }

            return issues.AsReadOnly();
        }

        /// <summary>
        /// 問題のない盤で、注文ごとに番号の小さい「届いて積める」車両へ「積む → 届ける」を足した案。
        /// 1 度に 1 件しか積まないので容量を超えない。問題のある盤では null。
        /// </summary>
        public static Plan? TrivialPlan(DeliveryRound round)
        {
            if (Check(round).Count > 0) { return null; }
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
    }
}
