using System;
using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>道路網と最短路。</summary>
    public sealed class RoadTests
    {
        [Test]
        public void StandardMapHasTwoDepotsFiveCustomersAndIsConnected()
        {
            var map = StandardMap.Create();
            Assert.That(map.DepotCount, Is.EqualTo(2));
            Assert.That(map.CustomerCount, Is.EqualTo(5));
            var table = new DistanceTable(map, TestKit.Open(map));
            for (var a = 0; a < map.SiteCount; a++)
            {
                for (var b = 0; b < map.SiteCount; b++)
                {
                    Assert.That(table.Distance(a, b), Is.EqualTo(table.Distance(b, a)), $"{a}-{b}");
                    Assert.That(table.Distance(a, b) > 0, Is.EqualTo(a != b));
                }
            }
        }

        [Test]
        public void DijkstraMatchesFloydWarshallOnRandomGraphsWithClosures()
        {
            var random = new RandomSeries(74);
            for (var trial = 0; trial < 200; trial++)
            {
                var count = random.Range(3, 12);
                var nodes = new List<RoadNode>();
                for (var i = 0; i < count; i++)
                {
                    var kind = i == 0 ? NodeKind.Depot : i == 1 ? NodeKind.Customer : NodeKind.Junction;
                    nodes.Add(new RoadNode($"N{i}", kind, Vec2i.Zero));
                }

                // 木で連結にしてから辺を足す。
                var roads = new List<Road>();
                var used = new HashSet<(int, int)>();
                for (var i = 1; i < count; i++)
                {
                    var j = random.Next(i);
                    roads.Add(new Road(j, i, random.Range(1, 20)));
                    used.Add((j, i));
                }

                for (var extra = random.Range(0, count); extra > 0; extra--)
                {
                    var a = random.Next(count);
                    var b = random.Next(count);
                    if (a == b || used.Contains((Math.Min(a, b), Math.Max(a, b)))) { continue; }
                    used.Add((Math.Min(a, b), Math.Max(a, b)));
                    roads.Add(new Road(a, b, random.Range(1, 20)));
                }

                var map = new RoadMap(nodes, roads);
                var closed = new bool[roads.Count];
                for (var r = 0; r < closed.Length; r++) { closed[r] = random.Chance(25); }

                var reference = Floyd(map, closed);
                for (var s = 0; s < count; s++)
                {
                    var paths = ShortestPaths.From(map, s, closed);
                    for (var t = 0; t < count; t++)
                    {
                        Assert.That(paths.DistanceTo(t), Is.EqualTo(reference[s, t]), $"試行 {trial} {s}→{t}");
                        var path = paths.NodePath(t, map);
                        if (reference[s, t] < 0)
                        {
                            Assert.That(path, Is.Empty);
                            continue;
                        }

                        Assert.That(path[0], Is.EqualTo(s));
                        Assert.That(path[path.Length - 1], Is.EqualTo(t));
                        Assert.That(PathLength(map, closed, path), Is.EqualTo(reference[s, t]), "経路の長さが距離と一致");
                    }
                }
            }
        }

        [Test]
        public void ClosedRoadChangesDistanceAndCanDisconnect()
        {
            var map = TestKit.Small();
            var open = new DistanceTable(map, TestKit.Open(map));
            Assert.That(open.Distance(0, 2), Is.EqualTo(15), "A→J→C0");

            var closedJ = new DistanceTable(map, TestKit.Closed(map, 2));
            Assert.That(closedJ.Distance(0, 2), Is.EqualTo(30), "J–C0 が止まると A–C0 の 30");

            var cut = new DistanceTable(map, TestKit.Closed(map, 3));
            Assert.That(cut.Connected(0, 3), Is.False, "J–C1 が止まると C1・C2 へ届かない");
            Assert.That(cut.Distance(0, 4), Is.EqualTo(ShortestPaths.Unreachable));
            Assert.That(cut.Path(0, 4), Is.Empty);
        }

        [Test]
        public void MapRejectsBrokenData()
        {
            var depot = new RoadNode("A", NodeKind.Depot, Vec2i.Zero);
            var customer = new RoadNode("C", NodeKind.Customer, Vec2i.Zero);
            var junction = new RoadNode("J", NodeKind.Junction, Vec2i.Zero);
            Assert.Throws<ArgumentException>(() => new RoadMap(new[] { depot, customer }, new[] { new Road(0, 0, 1) }), "自己ループ");
            Assert.Throws<ArgumentException>(() => new RoadMap(new[] { depot, customer }, new[] { new Road(0, 1, 0) }), "長さ 0");
            Assert.Throws<ArgumentException>(() => new RoadMap(new[] { depot, customer }, new[] { new Road(0, 1, 1), new Road(1, 0, 2) }), "重複");
            Assert.Throws<ArgumentException>(() => new RoadMap(new[] { depot, customer }, new[] { new Road(0, 2, 1) }), "範囲外");
            Assert.Throws<ArgumentException>(() => new RoadMap(new[] { depot, customer, junction }, new[] { new Road(0, 1, 1) }), "つながっていない");
            Assert.Throws<ArgumentException>(() => new RoadMap(new[] { depot, junction }, new[] { new Road(0, 1, 1) }), "配送先がない");
        }

        private static int PathLength(RoadMap map, bool[] closed, int[] path)
        {
            var total = 0;
            for (var i = 0; i + 1 < path.Length; i++)
            {
                var found = false;
                for (var r = 0; r < map.Roads.Count; r++)
                {
                    var road = map.Roads[r];
                    if (closed[r] || !((road.A == path[i] && road.B == path[i + 1]) || (road.B == path[i] && road.A == path[i + 1]))) { continue; }
                    total += road.Length;
                    found = true;
                    break;
                }

                Assert.That(found, Is.True, "経路は開いた道路だけを通る");
            }

            return total;
        }

        private static int[,] Floyd(RoadMap map, bool[] closed)
        {
            var n = map.Nodes.Count;
            const int inf = int.MaxValue / 4;
            var d = new int[n, n];
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++) { d[i, j] = i == j ? 0 : inf; }
            }

            for (var r = 0; r < map.Roads.Count; r++)
            {
                if (closed[r]) { continue; }
                var road = map.Roads[r];
                d[road.A, road.B] = Math.Min(d[road.A, road.B], road.Length);
                d[road.B, road.A] = Math.Min(d[road.B, road.A], road.Length);
            }

            for (var k = 0; k < n; k++)
            {
                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++) { d[i, j] = Math.Min(d[i, j], d[i, k] + d[k, j]); }
                }
            }

            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    if (d[i, j] >= inf) { d[i, j] = -1; }
                }
            }

            return d;
        }
    }
}
