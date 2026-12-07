using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>
    /// 1 つのノードからの最短路（Dijkstra）。ノードは 64 個以下なので、毎回「未確定で距離が最小、同じなら番号が小さい」ノードを線形に選ぶ。
    /// 距離が厳密に縮むときだけ前のノードを書き換えるので、同じ長さの経路が複数あっても結果は 1 つに決まる。
    /// </summary>
    public sealed class ShortestPaths
    {
        /// <summary>届かないノードの距離。</summary>
        public const int Unreachable = -1;

        private readonly int[] _distance;
        private readonly int[] _viaRoad;

        private ShortestPaths(int source, int[] distance, int[] viaRoad)
        {
            Source = source;
            _distance = distance;
            _viaRoad = viaRoad;
        }

        public int Source { get; }

        /// <summary>通行止め（<paramref name="closed"/> が true の道路）を除いて最短路を求める。</summary>
        public static ShortestPaths From(RoadMap map, int source, IReadOnlyList<bool> closed)
        {
            var count = map.Nodes.Count;
            var distance = new int[count];
            var viaRoad = new int[count];
            var done = new bool[count];
            for (var i = 0; i < count; i++)
            {
                distance[i] = Unreachable;
                viaRoad[i] = -1;
            }

            distance[source] = 0;
            while (true)
            {
                var next = -1;
                for (var i = 0; i < count; i++)
                {
                    if (done[i] || distance[i] == Unreachable) { continue; }
                    if (next < 0 || distance[i] < distance[next]) { next = i; }
                }

                if (next < 0) { break; }

                done[next] = true;
                foreach (var r in map.IncidentRoads(next))
                {
                    if (closed[r]) { continue; }
                    var road = map.Roads[r];
                    var to = road.Other(next);
                    if (done[to]) { continue; }
                    var candidate = distance[next] + road.Length;
                    if (distance[to] == Unreachable || candidate < distance[to])
                    {
                        distance[to] = candidate;
                        viaRoad[to] = r;
                    }
                }
            }

            return new ShortestPaths(source, distance, viaRoad);
        }

        public bool Reaches(int node) => _distance[node] != Unreachable;

        /// <summary>距離。届かなければ <see cref="Unreachable"/>。</summary>
        public int DistanceTo(int node) => _distance[node];

        /// <summary>始点から <paramref name="node"/> までに通るノードの列（両端を含む）。届かなければ空。</summary>
        public int[] NodePath(int node, RoadMap map)
        {
            if (!Reaches(node)) { return Array.Empty<int>(); }
            var path = new List<int> { node };
            var at = node;
            while (at != Source)
            {
                at = map.Roads[_viaRoad[at]].Other(at);
                path.Add(at);
            }

            path.Reverse();
            return path.ToArray();
        }
    }

    /// <summary>
    /// 拠点（サイト）どうしの距離と経路の表。評価・探索・厳密解はこの表の距離だけを読み、描画と再生は経路のノードの列を使う。
    /// 道路は無向なので距離は対称だが、経路は「a から b」の向きで持つ（b から a は逆順と同じとは限らないので別に求める）。
    /// </summary>
    public sealed class DistanceTable
    {
        private readonly int[,] _distance;
        private readonly ReadOnlyCollection<int>[,] _paths;

        public DistanceTable(RoadMap map, IReadOnlyList<bool> closed)
        {
            var sites = map.SiteCount;
            _distance = new int[sites, sites];
            _paths = new ReadOnlyCollection<int>[sites, sites];
            for (var a = 0; a < sites; a++)
            {
                var from = ShortestPaths.From(map, map.NodeOfSite(a), closed);
                for (var b = 0; b < sites; b++)
                {
                    var node = map.NodeOfSite(b);
                    _distance[a, b] = from.DistanceTo(node);
                    _paths[a, b] = Array.AsReadOnly(from.NodePath(node, map));
                }
            }

            SiteCount = sites;
        }

        public int SiteCount { get; }

        /// <summary>距離。届かなければ <see cref="ShortestPaths.Unreachable"/>。</summary>
        public int Distance(int from, int to) => _distance[from, to];

        public bool Connected(int from, int to) => _distance[from, to] != ShortestPaths.Unreachable;

        /// <summary>経路のノードの列（両端を含む）。同じサイトなら 1 個、届かなければ空。</summary>
        public ReadOnlyCollection<int> Path(int from, int to) => _paths[from, to];
    }
}
