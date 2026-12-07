using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>道路網のノードの種類。拠点（倉庫・配送先）だけが作業（積む・届ける）の場所になる。</summary>
    public enum NodeKind
    {
        Junction,
        Depot,
        Customer,
    }

    /// <summary>道路網のノード。位置は描画用で、距離には使わない（距離は道路の長さだけで決まる）。</summary>
    public readonly struct RoadNode
    {
        public RoadNode(string name, NodeKind kind, Vec2i position)
        {
            Name = name;
            Kind = kind;
            Position = position;
        }

        public string Name { get; }

        public NodeKind Kind { get; }

        public Vec2i Position { get; }
    }

    /// <summary>無向の道路。長さは正の整数。</summary>
    public readonly struct Road
    {
        public Road(int a, int b, int length)
        {
            A = a;
            B = b;
            Length = length;
        }

        public int A { get; }

        public int B { get; }

        public int Length { get; }

        /// <summary>片方の端から見た反対の端。</summary>
        public int Other(int node) => node == A ? B : A;
    }

    /// <summary>
    /// 固定の道路網。拠点の番号（サイト）は倉庫を先に、配送先を後に並べる：サイト 0..倉庫数-1 が倉庫、残りが配送先。
    /// 作るときに検証する（端の範囲・自己ループ・重複・長さ・連結・拠点の数）。
    /// </summary>
    public sealed class RoadMap
    {
        public const int MaxNodes = 64;

        public const int MaxRoadLength = 9999;

        private readonly RoadNode[] _nodes;
        private readonly Road[] _roads;
        private readonly int[] _siteNodes;
        private readonly int[][] _incident;

        public RoadMap(IReadOnlyList<RoadNode> nodes, IReadOnlyList<Road> roads)
        {
            if (nodes.Count < 2 || nodes.Count > MaxNodes)
            {
                throw new ArgumentException($"ノードは 2〜{MaxNodes} 個です（{nodes.Count}）。", nameof(nodes));
            }

            _nodes = new RoadNode[nodes.Count];
            for (var i = 0; i < nodes.Count; i++) { _nodes[i] = nodes[i]; }

            _roads = new Road[roads.Count];
            var seen = new HashSet<long>();
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road.A < 0 || road.A >= _nodes.Length || road.B < 0 || road.B >= _nodes.Length)
                {
                    throw new ArgumentException($"道路 {i} の端が範囲外です。", nameof(roads));
                }

                if (road.A == road.B) { throw new ArgumentException($"道路 {i} が同じノードを結んでいます。", nameof(roads)); }

                if (road.Length < 1 || road.Length > MaxRoadLength)
                {
                    throw new ArgumentException($"道路 {i} の長さは 1〜{MaxRoadLength} です（{road.Length}）。", nameof(roads));
                }

                var key = ((long)Math.Min(road.A, road.B) * MaxNodes) + Math.Max(road.A, road.B);
                if (!seen.Add(key)) { throw new ArgumentException($"道路 {i} が重複しています。", nameof(roads)); }

                _roads[i] = road;
            }

            var depots = new List<int>();
            var customers = new List<int>();
            for (var i = 0; i < _nodes.Length; i++)
            {
                if (_nodes[i].Kind == NodeKind.Depot) { depots.Add(i); }
                else if (_nodes[i].Kind == NodeKind.Customer) { customers.Add(i); }
            }

            if (depots.Count < 1 || customers.Count < 1)
            {
                throw new ArgumentException("倉庫と配送先が 1 つ以上必要です。", nameof(nodes));
            }

            DepotCount = depots.Count;
            CustomerCount = customers.Count;
            depots.AddRange(customers);
            _siteNodes = depots.ToArray();

            var incident = new List<int>[_nodes.Length];
            for (var i = 0; i < incident.Length; i++) { incident[i] = new List<int>(); }
            for (var i = 0; i < _roads.Length; i++)
            {
                incident[_roads[i].A].Add(i);
                incident[_roads[i].B].Add(i);
            }

            _incident = new int[_nodes.Length][];
            for (var i = 0; i < incident.Length; i++) { _incident[i] = incident[i].ToArray(); }

            Nodes = Array.AsReadOnly(_nodes);
            Roads = Array.AsReadOnly(_roads);
            var reached = ShortestPaths.From(this, 0, new bool[_roads.Length]);
            for (var i = 0; i < _nodes.Length; i++)
            {
                if (!reached.Reaches(i)) { throw new ArgumentException($"ノード {_nodes[i].Name} に道路がつながっていません。", nameof(roads)); }
            }
        }

        public ReadOnlyCollection<RoadNode> Nodes { get; }

        public ReadOnlyCollection<Road> Roads { get; }

        public int DepotCount { get; }

        public int CustomerCount { get; }

        /// <summary>拠点（倉庫＋配送先）の数。</summary>
        public int SiteCount => _siteNodes.Length;

        public bool IsDepot(int site) => site >= 0 && site < DepotCount;

        /// <summary>配送先の番号（0 始まり）からサイトの番号。</summary>
        public int CustomerSite(int customer) => DepotCount + customer;

        /// <summary>サイトのノードの番号。</summary>
        public int NodeOfSite(int site) => _siteNodes[site];

        /// <summary>サイトの名前。</summary>
        public string SiteName(int site) => _nodes[_siteNodes[site]].Name;

        internal int[] IncidentRoads(int node) => _incident[node];
    }
}
