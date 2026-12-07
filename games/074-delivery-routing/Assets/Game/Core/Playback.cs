using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>道路の上の位置：ノード <see cref="From"/> から <see cref="To"/> へ <see cref="Numerator"/>/<see cref="Denominator"/> 進んだ点。止まっているときは From ＝ To。</summary>
    public readonly struct RoadPoint
    {
        public RoadPoint(int from, int to, long numerator, long denominator)
        {
            From = from;
            To = to;
            Numerator = numerator;
            Denominator = denominator;
        }

        public int From { get; }

        public int To { get; }

        public long Numerator { get; }

        public long Denominator { get; }
    }

    /// <summary>区間：サイト間の移動（経路のノードの列と、出発・到着の Tick）。</summary>
    public readonly struct Leg
    {
        public Leg(int fromSite, int toSite, ReadOnlyCollection<int> path, int startTick, int arriveTick)
        {
            FromSite = fromSite;
            ToSite = toSite;
            Path = path;
            StartTick = startTick;
            ArriveTick = arriveTick;
        }

        public int FromSite { get; }

        public int ToSite { get; }

        public ReadOnlyCollection<int> Path { get; }

        public int StartTick { get; }

        public int ArriveTick { get; }
    }

    /// <summary>
    /// 確定した案の再生。評価と同じ作業の列から時刻表を作るだけで、規則は増やさない：区間は道路の長さを速さで割った Tick（切り上げ）で走り、
    /// 停車に着いた Tick にその停車の作業（積む・届ける）が起き、<see cref="RoutingConfig.DwellTicks"/> だけ止まる。
    /// 配達済みは「届ける」の Tick 以降だけ。出発できない案（評価に理由がある）は再生しない。
    /// 最初の停車が所属倉庫なら、その積み込みは Tick 0（作った時点）に済み、最初の区間はその停車の後に始まる。Tick 0 の作業は Tick の差分では見えない。
    /// </summary>
    public sealed class Playback
    {
        private readonly DeliveryRound _round;
        private readonly int _speed;
        private readonly Leg[][] _legs;
        private readonly int[] _pickupTick;
        private readonly int[] _deliverTick;
        private readonly int[] _vehicleOf;
        private readonly int[] _endTick;

        public Playback(DeliveryRound round, Plan plan, RoutingConfig config)
        {
            var evaluation = RouteEvaluator.Evaluate(round, plan);
            if (!evaluation.IsComplete) { throw new ArgumentException("出発できない案は再生できません。", nameof(plan)); }

            _round = round;
            _speed = config.PlaybackSpeed;
            var vehicles = round.Vehicles.Count;
            _legs = new Leg[vehicles][];
            _endTick = new int[vehicles];
            _pickupTick = new int[round.Orders.Count];
            _deliverTick = new int[round.Orders.Count];
            _vehicleOf = new int[round.Orders.Count];
            for (var v = 0; v < vehicles; v++)
            {
                var legs = new List<Leg>();
                var at = round.Vehicles[v].Home;
                var tick = 0;
                foreach (var stop in evaluation.Vehicles[v].Stops)
                {
                    if (stop.Site != at)
                    {
                        tick = Travel(legs, at, stop.Site, tick);
                        at = stop.Site;
                    }

                    for (var k = 0; k < stop.JobCount; k++)
                    {
                        var job = plan.JobAt(v, stop.FirstJob + k);
                        if (job.IsPickup) { _pickupTick[job.Order] = tick; }
                        else { _deliverTick[job.Order] = tick; }
                        _vehicleOf[job.Order] = v;
                    }

                    tick += config.DwellTicks;
                }

                if (at != round.Vehicles[v].Home) { tick = Travel(legs, at, round.Vehicles[v].Home, tick); }
                _legs[v] = legs.ToArray();
                _endTick[v] = evaluation.Vehicles[v].Stops.Count == 0 ? 0 : tick;
            }

            foreach (var t in _endTick) { EndTick = Math.Max(EndTick, t); }
        }

        public int Tick { get; private set; }

        /// <summary>全ての車両が所属倉庫へ戻る Tick。</summary>
        public int EndTick { get; }

        public bool IsFinished => Tick >= EndTick;

        public ReadOnlyCollection<Leg> Legs(int vehicle) => Array.AsReadOnly(_legs[vehicle]);

        public int PickupTick(int order) => _pickupTick[order];

        public int DeliverTick(int order) => _deliverTick[order];

        /// <summary>1 Tick 進める。終わっていたら何もしない（false）。</summary>
        public bool Step()
        {
            if (IsFinished) { return false; }
            Tick++;
            return true;
        }

        /// <summary>最後まで進める。</summary>
        public void SkipToEnd() => Tick = Math.Max(Tick, EndTick);

        public bool IsDelivered(int order) => Tick >= _deliverTick[order];

        public bool IsLoaded(int order) => Tick >= _pickupTick[order] && Tick < _deliverTick[order];

        public int DeliveredCount
        {
            get
            {
                var count = 0;
                for (var o = 0; o < _deliverTick.Length; o++)
                {
                    if (IsDelivered(o)) { count++; }
                }

                return count;
            }
        }

        /// <summary>今の積載。</summary>
        public int Load(int vehicle)
        {
            var load = 0;
            for (var o = 0; o < _vehicleOf.Length; o++)
            {
                if (_vehicleOf[o] == vehicle && IsLoaded(o)) { load += _round.Orders[o].Amount; }
            }

            return load;
        }

        /// <summary>今の位置。区間の途中なら道路の上、それ以外は最後に着いたサイト（出発前は所属倉庫）。</summary>
        public RoadPoint Locate(int vehicle)
        {
            var map = _round.Map;
            var site = _round.Vehicles[vehicle].Home;
            foreach (var leg in _legs[vehicle])
            {
                if (Tick < leg.StartTick) { break; }
                if (Tick >= leg.ArriveTick)
                {
                    site = leg.ToSite;
                    continue;
                }

                var traveled = (long)(Tick - leg.StartTick) * _speed;
                for (var i = 0; i + 1 < leg.Path.Count; i++)
                {
                    var length = (long)RoadLength(leg.Path[i], leg.Path[i + 1]) * RoutingConfig.PlaybackScale;
                    if (traveled < length) { return new RoadPoint(leg.Path[i], leg.Path[i + 1], traveled, length); }
                    traveled -= length;
                }

                var end = leg.Path[leg.Path.Count - 1];
                return new RoadPoint(end, end, 0, 1);
            }

            var node = map.NodeOfSite(site);
            return new RoadPoint(node, node, 0, 1);
        }

        private int Travel(List<Leg> legs, int from, int to, int tick)
        {
            var length = (long)_round.Distances.Distance(from, to) * RoutingConfig.PlaybackScale;
            var ticks = (int)((length + _speed - 1) / _speed);
            legs.Add(new Leg(from, to, _round.Distances.Path(from, to), tick, tick + ticks));
            return tick + ticks;
        }

        private int RoadLength(int a, int b)
        {
            foreach (var r in _round.Map.IncidentRoads(a))
            {
                var road = _round.Map.Roads[r];
                if (road.Other(a) == b) { return road.Length; }
            }

            throw new InvalidOperationException($"ノード {a} と {b} を結ぶ道路がありません。");
        }
    }
}
