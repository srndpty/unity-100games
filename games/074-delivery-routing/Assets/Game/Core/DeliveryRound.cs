using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>注文：出荷倉庫（サイト）から配送先（サイト）へ量を運ぶ。番号はラウンドの中の並び（0 始まり）。</summary>
    public readonly struct Order
    {
        public Order(int id, int depot, int customer, int amount)
        {
            Id = id;
            Depot = depot;
            Customer = customer;
            Amount = amount;
        }

        public int Id { get; }

        public int Depot { get; }

        public int Customer { get; }

        public int Amount { get; }
    }

    /// <summary>車両：所属倉庫（サイト）から出て所属倉庫へ戻る。1 日に走れる距離は <see cref="Range"/> まで。</summary>
    public readonly struct Vehicle
    {
        public Vehicle(int id, int home, int capacity, int range)
        {
            Id = id;
            Home = home;
            Capacity = capacity;
            Range = range;
        }

        public int Id { get; }

        public int Home { get; }

        public int Capacity { get; }

        /// <summary>走行距離の上限（所属倉庫を出て戻るまで）。</summary>
        public int Range { get; }
    }

    /// <summary>
    /// 1 ラウンドの盤：道路網・通行止め・距離表・注文・車両。作るときに値の範囲だけを検証する（届くか・積めるかは
    /// <see cref="Feasibility"/> が別に調べる。手で壊した盤を作って検出を確かめられるように）。
    /// </summary>
    public sealed class DeliveryRound
    {
        private readonly bool[] _closed;
        private readonly Order[] _orders;
        private readonly Vehicle[] _vehicles;

        public DeliveryRound(RoadMap map, IReadOnlyList<bool> closed, IReadOnlyList<Order> orders, IReadOnlyList<Vehicle> vehicles, int seed)
        {
            if (closed.Count != map.Roads.Count) { throw new ArgumentException("通行止めの数が道路の数と違います。", nameof(closed)); }
            if (orders.Count < 1 || orders.Count > RoutingConfig.MaxOrders)
            {
                throw new ArgumentException($"注文は 1〜{RoutingConfig.MaxOrders} 件です（{orders.Count}）。", nameof(orders));
            }

            if (vehicles.Count < 1 || vehicles.Count > RoutingConfig.MaxVehicles)
            {
                throw new ArgumentException($"車両は 1〜{RoutingConfig.MaxVehicles} 台です（{vehicles.Count}）。", nameof(vehicles));
            }

            _closed = new bool[closed.Count];
            for (var i = 0; i < closed.Count; i++) { _closed[i] = closed[i]; }

            _orders = new Order[orders.Count];
            for (var i = 0; i < orders.Count; i++)
            {
                var o = orders[i];
                if (o.Id != i) { throw new ArgumentException($"注文 {i} の番号が並びと違います。", nameof(orders)); }
                if (!map.IsDepot(o.Depot)) { throw new ArgumentException($"注文 {i} の出荷倉庫が倉庫ではありません。", nameof(orders)); }
                if (o.Customer < map.DepotCount || o.Customer >= map.SiteCount)
                {
                    throw new ArgumentException($"注文 {i} の配送先が配送先ではありません。", nameof(orders));
                }

                RoutingConfig.Require(o.Amount, 1, RoutingConfig.MaxCapacity, $"注文 {i} の量");
                _orders[i] = o;
            }

            _vehicles = new Vehicle[vehicles.Count];
            for (var i = 0; i < vehicles.Count; i++)
            {
                var v = vehicles[i];
                if (v.Id != i) { throw new ArgumentException($"車両 {i} の番号が並びと違います。", nameof(vehicles)); }
                if (!map.IsDepot(v.Home)) { throw new ArgumentException($"車両 {i} の所属が倉庫ではありません。", nameof(vehicles)); }
                RoutingConfig.Require(v.Capacity, 1, RoutingConfig.MaxCapacity, $"車両 {i} の容量");
                RoutingConfig.Require(v.Range, 1, RoutingConfig.MaxRange, $"車両 {i} の走行距離の上限");
                _vehicles[i] = v;
            }

            Map = map;
            Seed = seed;
            Closed = Array.AsReadOnly(_closed);
            Orders = Array.AsReadOnly(_orders);
            Vehicles = Array.AsReadOnly(_vehicles);
            Distances = new DistanceTable(map, _closed);
        }

        public RoadMap Map { get; }

        public int Seed { get; }

        /// <summary>道路ごとの通行止め。</summary>
        public ReadOnlyCollection<bool> Closed { get; }

        public ReadOnlyCollection<Order> Orders { get; }

        public ReadOnlyCollection<Vehicle> Vehicles { get; }

        public DistanceTable Distances { get; }

        /// <summary>盤の指紋（道路の長さ・通行止め・注文・車両）。</summary>
        public uint Fingerprint()
        {
            var hash = StateHash.Start();
            foreach (var road in Map.Roads)
            {
                hash.Mix(road.A);
                hash.Mix(road.B);
                hash.Mix(road.Length);
            }

            foreach (var c in _closed) { hash.Mix(c); }
            foreach (var o in _orders)
            {
                hash.Mix(o.Depot);
                hash.Mix(o.Customer);
                hash.Mix(o.Amount);
            }

            foreach (var v in _vehicles)
            {
                hash.Mix(v.Home);
                hash.Mix(v.Capacity);
                hash.Mix(v.Range);
            }

            return hash.Value;
        }
    }

    /// <summary>乱数の用途（<see cref="RandomSeries.Derive"/> の purpose）。</summary>
    public static class RandomPurpose
    {
        public const int Closures = 1;
        public const int Orders = 2;
        public const int Optimize = 3;
    }

    /// <summary>
    /// シードから盤を作る。通行止めと注文を引き、<see cref="Feasibility"/> に掛かった盤は同じシードの次の試行（番号を進めた系列）で引き直す。
    /// 上限回数で作れなければ例外（fail-closed）。さらに構築法（最安挿入）で出発できる初期ルートが作れることを確かめるので、
    /// 出てくる盤は全注文が配送可能で、初期ルートとの比較も必ずできる（走行距離の上限は注文ごとの検出だけでは保証できないため）。
    /// </summary>
    public static class RoundGenerator
    {
        public static DeliveryRound Generate(RoutingConfig config, RoadMap map, int seed)
        {
            config.Validate(map);
            var vehicles = new Vehicle[config.VehicleCount];
            for (var v = 0; v < vehicles.Length; v++) { vehicles[v] = new Vehicle(v, config.VehicleHomes[v], config.VehicleCapacities[v], config.VehicleRanges[v]); }

            for (var attempt = 0; attempt < config.GenerationAttempts; attempt++)
            {
                var round = Draw(config, map, vehicles, seed, attempt);
                if (Feasibility.Check(round).Count == 0 && Optimizer.TryConstruct(round) != null) { return round; }
            }

            throw new InvalidOperationException($"シード {seed} で {config.GenerationAttempts} 回引いても全注文が配送可能な盤を作れませんでした。");
        }

        internal static DeliveryRound Draw(RoutingConfig config, RoadMap map, Vehicle[] vehicles, int seed, int attempt)
        {
            var closures = RandomSeries.Derive(seed, attempt, RandomPurpose.Closures);
            var closed = new bool[map.Roads.Count];
            var closureCount = closures.Range(config.ClosuresMin, config.ClosuresMax);
            for (var placed = 0; placed < closureCount;)
            {
                var r = closures.Next(closed.Length);
                if (closed[r]) { continue; }
                closed[r] = true;
                placed++;
            }

            var draw = RandomSeries.Derive(seed, attempt, RandomPurpose.Orders);
            var count = draw.Range(config.OrderCountMin, config.OrderCountMax);

            // 配送先を一巡させてから残りを引く（全ての配送先に 1 件以上、件数が足りる限り）。
            var customers = new int[map.CustomerCount];
            for (var i = 0; i < customers.Length; i++) { customers[i] = i; }
            for (var i = customers.Length - 1; i > 0; i--)
            {
                var j = draw.Next(i + 1);
                (customers[i], customers[j]) = (customers[j], customers[i]);
            }

            var orders = new Order[count];
            for (var i = 0; i < count; i++)
            {
                var customer = i < customers.Length ? customers[i] : draw.Next(map.CustomerCount);
                var depot = draw.Next(map.DepotCount);
                var amount = draw.Range(config.AmountMin, config.AmountMax);
                orders[i] = new Order(i, depot, map.CustomerSite(customer), amount);
            }

            return new DeliveryRound(map, closed, orders, vehicles, seed);
        }
    }
}
