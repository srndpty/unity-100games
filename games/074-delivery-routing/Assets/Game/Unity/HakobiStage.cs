#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 地図の描画（Prefab）。地面・道路（LineRenderer）・通行止めの印・拠点（倉庫と配送先）・経路の線（車両ごと）・トラック・荷物を、
    /// 描画順を分けた部品で持つ。道路と拠点は固定の道路網の位置に Prefab で置いてあり（プレイ前から Scene ビューで見える）、照合（<see cref="Mismatch"/>）で確かめる。
    /// 毎フレーム Flow の状態をそのまま描く（補間しない）。経路は評価（<see cref="RouteEvaluator"/>）の停車を最短路の道路でつなぎ、
    /// 同じ道路を通る車両は道路の向きに依らない法線で色ごとに横へずらす（066）。部品の数は道路・拠点・車両・注文の上限で決まり、実行時に作らない。
    /// </summary>
    public sealed class HakobiStage : MonoBehaviour
    {
        public const int GroundOrder = 0;
        public const int RoadOrder = 1;
        public const int ClosureOrder = 2;
        public const int RouteOrder = 3;
        public const int SiteOrder = 4;
        public const int ParcelOrder = 5;
        public const int TruckOrder = 6;

        public const float RoadWidth = 0.16f;
        public const float RouteWidth = 0.09f;
        public const float RouteGap = 0.12f;
        public const int MaxPoints = 1024;

        /// <summary>車両の色（赤・青・緑・橙）。HUD の札と同じ。</summary>
        public static readonly Color[] VehicleColors =
        {
            new(0.88f, 0.28f, 0.24f, 1f), new(0.20f, 0.48f, 0.88f, 1f), new(0.22f, 0.66f, 0.34f, 1f), new(0.92f, 0.58f, 0.12f, 1f),
        };

        public static readonly Color RoadColor = new(0.62f, 0.60f, 0.56f, 1f);
        public static readonly Color ClosedRoadColor = new(0.86f, 0.30f, 0.26f, 0.45f);
        public static readonly Color UnassignedParcel = new(0.55f, 0.52f, 0.48f, 1f);

        [SerializeField] private SpriteRenderer? _ground;
        [SerializeField] private LineRenderer[] _roads = Array.Empty<LineRenderer>();
        [SerializeField] private SpriteRenderer[] _closures = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _sites = Array.Empty<SpriteRenderer>();
        [SerializeField] private Sprite? _depotSprite;
        [SerializeField] private Sprite? _customerSprite;
        [SerializeField] private LineRenderer[] _routes = Array.Empty<LineRenderer>();
        [SerializeField] private SpriteRenderer[] _trucks = Array.Empty<SpriteRenderer>();
        [SerializeField] private SpriteRenderer[] _parcels = Array.Empty<SpriteRenderer>();

        private readonly Vector3[] _points = new Vector3[MaxPoints];
        private readonly List<int> _nodes = new();
        private readonly int[] _stack = new int[16];
        private readonly int[] _truckLoad = new int[RoutingConfig.MaxVehicles];
        private Evaluation? _shownEvaluation;
        private Plan? _shownPlan;
        private DeliveryRound? _shownRound;

        public LineRenderer[] Roads => _roads;

        public SpriteRenderer[] Closures => _closures;

        public SpriteRenderer[] Sites => _sites;

        public LineRenderer[] Routes => _routes;

        public SpriteRenderer[] Trucks => _trucks;

        public SpriteRenderer[] Parcels => _parcels;

        private void Awake()
        {
            // Sprites/Default は SpriteRenderer が渡す色（_RendererColor）と反転（_Flip）を掛ける。LineRenderer は渡さないので明示的に渡す（030）
            var block = new MaterialPropertyBlock();
            block.SetColor("_RendererColor", Color.white);
            block.SetVector("_Flip", Vector4.one);
            foreach (var lr in _roads) { lr.SetPropertyBlock(block); }
            foreach (var lr in _routes) { lr.SetPropertyBlock(block); }
        }

        /// <summary>Prefab の参照と配置の検査（生成と同じ値で照合する、027）。合っていれば null。</summary>
        public string? Mismatch()
        {
            var map = StandardMap.Create();
            if (_ground == null || _ground.sprite == null || _ground.sortingOrder != GroundOrder) { return "地面がありません"; }
            var b = _ground.sprite.bounds;
            if (_ground.transform.position.sqrMagnitude > 1e-6f || Mathf.Abs(b.min.x) > 0.01f || Mathf.Abs(b.min.y) > 0.01f
                || Mathf.Abs(b.max.x - HakobiLayout.FieldWidth) > 0.01f || Mathf.Abs(b.max.y - HakobiLayout.FieldHeight) > 0.01f)
            {
                return $"地面は地図の全体（0, 0）〜（{HakobiLayout.FieldWidth}, {HakobiLayout.FieldHeight}）を覆う（{b.min}〜{b.max}）";
            }

            if (_roads.Length != map.Roads.Count || _closures.Length != map.Roads.Count) { return $"道路の部品は {map.Roads.Count} 本ぶん"; }
            for (var r = 0; r < map.Roads.Count; r++)
            {
                var lr = _roads[r];
                if (lr == null || lr.sortingOrder != RoadOrder || lr.positionCount != 2 || !lr.useWorldSpace) { return $"道路 {r} の線がありません"; }
                var road = map.Roads[r];
                if ((lr.GetPosition(0) - NodeWorld(map, road.A)).sqrMagnitude > 1e-6f || (lr.GetPosition(1) - NodeWorld(map, road.B)).sqrMagnitude > 1e-6f) { return $"道路 {r} の端が道路網と違います"; }
                var c = _closures[r];
                if (c == null || c.sortingOrder != ClosureOrder || (c.transform.position - RoadMiddle(map, r)).sqrMagnitude > 1e-6f) { return $"道路 {r} の通行止めの印が中点にありません"; }
            }

            if (_depotSprite == null || _customerSprite == null) { return "拠点のスプライトがありません"; }
            if (_sites.Length != map.SiteCount) { return $"拠点の部品は {map.SiteCount} 個"; }
            for (var s = 0; s < map.SiteCount; s++)
            {
                var sr = _sites[s];
                if (sr == null || sr.sortingOrder != SiteOrder || sr.sprite != (map.IsDepot(s) ? _depotSprite : _customerSprite)) { return $"拠点 {s} の絵・描画順が違います"; }
                if ((sr.transform.position - NodeWorld(map, map.NodeOfSite(s))).sqrMagnitude > 1e-6f) { return $"拠点 {s} の位置が道路網と違います"; }
            }

            if (_routes.Length != RoutingConfig.MaxVehicles || _trucks.Length != RoutingConfig.MaxVehicles) { return $"車両の部品は {RoutingConfig.MaxVehicles} 台ぶん"; }
            for (var v = 0; v < RoutingConfig.MaxVehicles; v++)
            {
                if (_routes[v] == null || _routes[v].sortingOrder != RouteOrder || !_routes[v].useWorldSpace) { return $"経路 {v} の線がありません"; }
                if (_trucks[v] == null || _trucks[v].sortingOrder != TruckOrder) { return $"トラック {v} がありません"; }
            }

            if (_parcels.Length != RoutingConfig.MaxOrders) { return $"荷物の部品は {RoutingConfig.MaxOrders} 個"; }
            foreach (var p in _parcels)
            {
                if (p == null || p.sortingOrder != ParcelOrder) { return "荷物の部品が欠けています"; }
            }

            return null;
        }

        public static Vector3 NodeWorld(RoadMap map, int node) => HakobiLayout.ToWorld(map.Nodes[node].Position);

        public static Vector3 RoadMiddle(RoadMap map, int road) => (NodeWorld(map, map.Roads[road].A) + NodeWorld(map, map.Roads[road].B)) / 2f;

        /// <summary>今の Flow を描く。</summary>
        public void Show(RoutingFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var round = flow.Screen is FlowScreen.Title or FlowScreen.HowTo ? null : flow.Round;
            for (var r = 0; r < _roads.Length; r++)
            {
                var closed = round != null && round.Closed[r];
                var color = closed ? ClosedRoadColor : RoadColor;
                _roads[r].startColor = color;
                _roads[r].endColor = color;
                _closures[r].enabled = closed;
            }

            Plan? plan = null;
            if (round != null) { plan = flow.Screen == FlowScreen.Result ? flow.PlanOf(flow.Shown) : flow.Plan; }
            var evaluation = plan == null ? null : EvaluationOf(round!, plan, flow);
            for (var v = 0; v < _routes.Length; v++)
            {
                var lr = _routes[v];
                if (round == null || v >= round.Vehicles.Count || evaluation!.Vehicles[v].Stops.Count == 0)
                {
                    lr.enabled = false;
                    continue;
                }

                var count = RoutePoints(round, evaluation.Vehicles[v], v, _points, _nodes);
                lr.positionCount = count;
                lr.SetPositions(_points);
                var c = VehicleColors[v];
                c.a = flow.Screen == FlowScreen.Playback ? 0.45f : (flow.Screen == FlowScreen.Planning && v != flow.SelectedVehicle ? 0.55f : 0.95f);
                lr.startColor = c;
                lr.endColor = c;
                var width = flow.Screen == FlowScreen.Planning && v == flow.SelectedVehicle ? RouteWidth * 1.5f : RouteWidth;
                lr.startWidth = width;
                lr.endWidth = width;
                lr.enabled = true;
            }

            ShowTrucks(flow, round);
            ShowParcels(flow, round, plan);
        }

        /// <summary>案の評価（同じ案なら作り直さない）。</summary>
        private Evaluation EvaluationOf(DeliveryRound round, Plan plan, RoutingFlow flow)
        {
            if (flow.Screen != FlowScreen.Result && ReferenceEquals(plan, flow.Plan) && flow.Evaluation != null) { return flow.Evaluation; }
            if (_shownEvaluation == null || !ReferenceEquals(_shownPlan, plan) || !ReferenceEquals(_shownRound, round))
            {
                _shownEvaluation = RouteEvaluator.Evaluate(round, plan);
                _shownPlan = plan;
                _shownRound = round;
            }

            return _shownEvaluation;
        }

        /// <summary>車両 <paramref name="vehicle"/> を横へずらす量（車両の並びの中央が 0）。</summary>
        public static float Shift(int vehicle, int vehicles) => (vehicle - ((vehicles - 1) / 2f)) * RouteGap;

        /// <summary>道路の法線。ノードの番号の小さい方から大きい方への向きで決め、引数の順に依らない（066）。</summary>
        public static Vector2 Normal(RoadMap map, int a, int b)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var pa = map.Nodes[Math.Min(a, b)].Position;
            var pb = map.Nodes[Math.Max(a, b)].Position;
            var d = new Vector2(pb.X - pa.X, pb.Y - pa.Y).normalized;
            return new Vector2(-d.y, d.x);
        }

        /// <summary>
        /// 1 台の経路が通るノードの列：所属倉庫 → 停車の場所 → 所属倉庫を、拠点間の最短路（再生と同じ道路）でつなぐ。
        /// 通行止めで届かない区間は直線（評価が理由を出す）。続けて同じノードは 1 つにまとめる。
        /// </summary>
        public static void RouteNodes(DeliveryRound round, VehicleEvaluation evaluation, int vehicle, List<int> nodes)
        {
            if (round == null) { throw new ArgumentNullException(nameof(round)); }
            if (evaluation == null) { throw new ArgumentNullException(nameof(evaluation)); }
            if (nodes == null) { throw new ArgumentNullException(nameof(nodes)); }
            nodes.Clear();
            var map = round.Map;
            var home = round.Vehicles[vehicle].Home;
            var at = home;
            Add(nodes, map.NodeOfSite(home));
            void Go(int to)
            {
                if (to == at) { return; }
                if (round.Distances.Connected(at, to))
                {
                    foreach (var n in round.Distances.Path(at, to)) { Add(nodes, n); }
                }
                else
                {
                    Add(nodes, map.NodeOfSite(to));
                }

                at = to;
            }

            foreach (var stop in evaluation.Stops) { Go(stop.Site); }
            Go(home);
        }

        private static void Add(List<int> nodes, int node)
        {
            if (nodes.Count == 0 || nodes[nodes.Count - 1] != node) { nodes.Add(node); }
        }

        /// <summary>
        /// 経路の折れ線の点を <paramref name="points"/> に書き、点の数を返す。ノードごとに、両側の道路を車両ぶんずらした線の交点（角の継ぎ目）。
        /// 両側の法線の向きが逆（番号の並びが折り返す）なら、それぞれの道路のずれた線の上に 1 点ずつ置く（066）。
        /// </summary>
        public static int RoutePoints(DeliveryRound round, VehicleEvaluation evaluation, int vehicle, Vector3[] points, List<int> nodes)
        {
            if (round == null) { throw new ArgumentNullException(nameof(round)); }
            if (points == null) { throw new ArgumentNullException(nameof(points)); }
            RouteNodes(round, evaluation, vehicle, nodes);
            var map = round.Map;
            var shift = Shift(vehicle, round.Vehicles.Count);
            var n = 0;
            for (var i = 0; i < nodes.Count && n < points.Length - 1; i++)
            {
                var p = NodeWorld(map, nodes[i]);
                var has1 = i > 0;
                var has2 = i < nodes.Count - 1;
                var n1 = has1 ? Normal(map, nodes[i - 1], nodes[i]) : Vector2.zero;
                var n2 = has2 ? Normal(map, nodes[i], nodes[i + 1]) : Vector2.zero;
                if (!has1) { n1 = n2; }
                if (!has2) { n2 = n1; }
                if (Vector2.Dot(n1, n2) < 0f)
                {
                    points[n++] = p + (Vector3)(n1 * shift);
                    points[n++] = p + (Vector3)(n2 * shift);
                    continue;
                }

                var mid = (n1 + n2).normalized;
                var cos = Mathf.Max(0.5f, Vector2.Dot(mid, n1));
                points[n++] = p + (Vector3)(mid * (shift / cos));
            }

            return n;
        }

        private void ShowTrucks(RoutingFlow flow, DeliveryRound? round)
        {
            for (var v = 0; v < _trucks.Length; v++)
            {
                var t = _trucks[v];
                if (round == null || v >= round.Vehicles.Count)
                {
                    t.enabled = false;
                    continue;
                }

                var map = round.Map;
                var shift = Shift(v, round.Vehicles.Count);
                Vector3 p;
                var playback = flow.Screen is FlowScreen.Playback or FlowScreen.Paused or FlowScreen.Result ? flow.Playback : null;
                if (playback != null && flow.Screen != FlowScreen.Result)
                {
                    var at = playback.Locate(v);
                    var a = NodeWorld(map, at.From);
                    var b = NodeWorld(map, at.To);
                    if (at.From == at.To)
                    {
                        p = a + new Vector3(shift * 2.5f, -0.38f, 0f);
                    }
                    else
                    {
                        var f = (float)((double)at.Numerator / at.Denominator);
                        p = Vector3.Lerp(a, b, f) + (Vector3)(Normal(map, at.From, at.To) * shift);
                    }
                }
                else
                {
                    // 計画・結果では所属倉庫の下に並べる
                    p = NodeWorld(map, map.NodeOfSite(round.Vehicles[v].Home)) + new Vector3(shift * 2.5f, -0.38f, 0f);
                }

                t.transform.position = p;
                t.color = VehicleColors[v];
                t.enabled = true;
            }
        }

        private void ShowParcels(RoutingFlow flow, DeliveryRound? round, Plan? plan)
        {
            Array.Clear(_stack, 0, _stack.Length);
            Array.Clear(_truckLoad, 0, _truckLoad.Length);
            for (var o = 0; o < _parcels.Length; o++)
            {
                var parcel = _parcels[o];
                if (round == null || plan == null || o >= round.Orders.Count)
                {
                    parcel.enabled = false;
                    continue;
                }

                var order = round.Orders[o];
                var owner = plan.VehicleOf(order.Id);
                var color = owner >= 0 ? VehicleColors[owner] : UnassignedParcel;
                var playback = flow.Screen is FlowScreen.Playback or FlowScreen.Paused ? flow.Playback : null;
                Vector3 p;
                if (flow.Screen == FlowScreen.Result || (playback != null && playback.IsDelivered(o)))
                {
                    p = Stacked(round, order.Customer, 1f);
                }
                else if (playback != null && playback.IsLoaded(o))
                {
                    p = _trucks[owner].transform.position + new Vector3(-0.18f + (_truckLoad[owner] * 0.14f), 0.22f, 0f);
                    _truckLoad[owner]++;
                }
                else
                {
                    p = Stacked(round, order.Depot, 1f);
                }

                parcel.transform.position = p;
                parcel.color = color;
                parcel.enabled = true;
            }
        }

        /// <summary>拠点の右上に、来た順に 4 個ずつ並べる。</summary>
        private Vector3 Stacked(DeliveryRound round, int site, float scale)
        {
            var k = _stack[site]++;
            return NodeWorld(round.Map, round.Map.NodeOfSite(site)) + (new Vector3(0.42f + ((k % 4) * 0.22f), 0.30f + ((k / 4) * 0.22f), 0f) * scale);
        }
    }
}
