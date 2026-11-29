using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>経路探索：A* を素朴なダイクストラ法と照合し、角抜け・届かない目標・見通しの間引きを確かめる。</summary>
    public sealed class PathTests
    {
        private static readonly int[] _dx = { 1, 0, -1, 0, 1, -1, -1, 1 };
        private static readonly int[] _dy = { 0, 1, 0, -1, 1, 1, -1, -1 };

        /// <summary>乱数で岩を置いた格子。</summary>
        private static NavGrid RandomGrid(int seed, int width = 20, int height = 14, int percent = 28)
        {
            var r = new SeededRandom(seed);
            var marks = new List<(int, int, char)>();
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (r.Next(100) < percent) { marks.Add((x, y, '#')); }
                }
            }

            return new NavGrid(Lab.Field(width, height, marks.ToArray()));
        }

        /// <summary>素朴なダイクストラ法（全てのマスへの最短の費用、届かなければ int.MaxValue）。角抜けの規則は A* と同じ。</summary>
        private static int[] Dijkstra(NavGrid g, int sx, int sy)
        {
            var dist = new int[g.Count];
            var done = new bool[g.Count];
            for (var i = 0; i < dist.Length; i++) { dist[i] = int.MaxValue; }
            dist[g.Index(sx, sy)] = 0;
            while (true)
            {
                var best = -1;
                for (var i = 0; i < dist.Length; i++)
                {
                    if (!done[i] && dist[i] != int.MaxValue && (best < 0 || dist[i] < dist[best])) { best = i; }
                }

                if (best < 0) { return dist; }
                done[best] = true;
                var x = best % g.Width;
                var y = best / g.Width;
                for (var d = 0; d < 8; d++)
                {
                    var nx = x + _dx[d];
                    var ny = y + _dy[d];
                    if (!g.Passable(nx, ny)) { continue; }
                    if (d >= 4 && (!g.Passable(x + _dx[d], y) || !g.Passable(x, y + _dy[d]))) { continue; }
                    var nd = dist[best] + (d >= 4 ? 14 : 10);
                    var n = g.Index(nx, ny);
                    if (nd < dist[n]) { dist[n] = nd; }
                }
            }
        }

        private static int CostOf(NavGrid g, int sx, int sy, List<int> cells)
        {
            var cost = 0;
            var px = sx;
            var py = sy;
            foreach (var c in cells)
            {
                var x = c % g.Width;
                var y = c / g.Width;
                var dx = Math.Abs(x - px);
                var dy = Math.Abs(y - py);
                Assert.That(Math.Max(dx, dy), Is.EqualTo(1), "隣のマスへ 1 歩ずつ");
                Assert.That(g.Passable(x, y), Is.True, "通れないマスを通らない");
                if (dx == 1 && dy == 1)
                {
                    Assert.That(g.Passable(x, py) && g.Passable(px, y), Is.True, $"角抜け ({px}, {py}) → ({x}, {y})");
                    cost += 14;
                }
                else
                {
                    cost += 10;
                }

                px = x;
                py = y;
            }

            return cost;
        }

        [Test]
        public void AStarCostMatchesDijkstraOnRandomGrids()
        {
            var finder = new PathFinder();
            var cells = new List<int>();
            var checkedPairs = 0;
            var unreachable = 0;
            for (var seed = 1; seed <= 25; seed++)
            {
                var g = RandomGrid(seed);
                var r = new SeededRandom(seed * 31);
                for (var k = 0; k < 12; k++)
                {
                    var sx = r.Next(g.Width);
                    var sy = r.Next(g.Height);
                    var gx = r.Next(g.Width);
                    var gy = r.Next(g.Height);
                    if (!g.Passable(sx, sy)) { continue; }
                    var dist = Dijkstra(g, sx, sy);
                    var reached = finder.Find(g, sx, sy, PathGoal.Cell(gx, gy), cells, out var cost);
                    Assert.That(CostOf(g, sx, sy, cells), Is.EqualTo(cost), "列の費用");
                    var goal = g.Index(gx, gy);
                    Assert.That(reached, Is.EqualTo(dist[goal] != int.MaxValue), $"届くか（{seed}: ({sx}, {sy}) → ({gx}, {gy})）");
                    if (reached)
                    {
                        Assert.That(cost, Is.EqualTo(dist[goal]), $"最短の費用（{seed}: ({sx}, {sy}) → ({gx}, {gy})）");
                    }
                    else
                    {
                        // 届かない：届く中で目標に最も近いマス（距離 → 費用）。
                        unreachable++;
                        var bestD = int.MaxValue;
                        var bestG = int.MaxValue;
                        for (var i = 0; i < dist.Length; i++)
                        {
                            if (dist[i] == int.MaxValue) { continue; }
                            var d = PathGoal.Cell(gx, gy).Distance(i % g.Width, i / g.Width);
                            if (d < bestD || (d == bestD && dist[i] < bestG))
                            {
                                bestD = d;
                                bestG = dist[i];
                            }
                        }

                        var end = cells.Count > 0 ? cells[cells.Count - 1] : g.Index(sx, sy);
                        Assert.That(PathGoal.Cell(gx, gy).Distance(end % g.Width, end / g.Width), Is.EqualTo(bestD), "最も近い届くマス");
                        Assert.That(cost, Is.EqualTo(bestG), "そのマスへの最短の費用");
                    }

                    checkedPairs++;
                }
            }

            Assert.That(checkedPairs, Is.GreaterThan(200));
            Assert.That(unreachable, Is.GreaterThan(5), "届かない組も確かめる");
        }

        [Test]
        public void RectGoalEndsBesideTheRectWithTheShortestCost()
        {
            var finder = new PathFinder();
            var cells = new List<int>();
            for (var seed = 1; seed <= 20; seed++)
            {
                var g = RandomGrid(seed + 100, percent: 20);
                var r = new SeededRandom(seed);
                var rect = new CellRect(r.Range(2, 15), r.Range(2, 9), 3, 3);
                var sx = r.Next(g.Width);
                var sy = r.Next(g.Height);
                if (!g.Passable(sx, sy) || rect.Contains(sx, sy)) { continue; }
                var dist = Dijkstra(g, sx, sy);
                var best = int.MaxValue;
                for (var i = 0; i < dist.Length; i++)
                {
                    if (dist[i] != int.MaxValue && rect.Chebyshev(i % g.Width, i / g.Width) == 1) { best = Math.Min(best, dist[i]); }
                }

                var reached = finder.Find(g, sx, sy, PathGoal.Beside(rect), cells, out var cost);
                Assert.That(reached, Is.EqualTo(best != int.MaxValue));
                if (!reached) { continue; }
                Assert.That(cost, Is.EqualTo(best), $"{seed}");
                var end = cells.Count > 0 ? cells[cells.Count - 1] : g.Index(sx, sy);
                Assert.That(rect.Chebyshev(end % g.Width, end / g.Width), Is.EqualTo(1));
            }
        }

        [Test]
        public void DiagonalsDoNotCutCorners()
        {
            // . #
            // S .   S から右上へは、右と上の両方が通れないと斜めに進めない。
            var g = new NavGrid(Lab.Field(6, 6, (2, 2, '#')));
            var finder = new PathFinder();
            var cells = new List<int>();
            Assert.That(finder.Find(g, 1, 1, PathGoal.Cell(3, 3), cells, out var cost), Is.True);
            CostOf(g, 1, 1, cells);
            Assert.That(cost, Is.EqualTo(40), "岩の角を斜めに抜けず、右へ 2・上へ 2");

            var wall = new NavGrid(Lab.Field(6, 6, (2, 1, '#'), (1, 2, '#')));
            Assert.That(finder.Find(wall, 1, 1, PathGoal.Cell(2, 2), cells, out var around), Is.True);
            CostOf(wall, 1, 1, cells);
            Assert.That(around, Is.GreaterThan(14), "両側が岩の角は斜めに抜けられず、回り込む");
        }

        [Test]
        public void SmoothedPathHasClearSightBetweenEveryPair()
        {
            var finder = new PathFinder();
            var cells = new List<int>();
            var points = new List<Vec2i>();
            for (var seed = 1; seed <= 20; seed++)
            {
                var g = RandomGrid(seed + 300, percent: 18);
                var r = new SeededRandom(seed);
                var sx = r.Next(g.Width);
                var sy = r.Next(g.Height);
                var gx = r.Next(g.Width);
                var gy = r.Next(g.Height);
                if (!g.Passable(sx, sy) || !g.Passable(gx, gy)) { continue; }
                if (!finder.Find(g, sx, sy, PathGoal.Cell(gx, gy), cells, out _)) { continue; }
                var start = Space.Center(sx, sy);
                var final = Space.Center(gx, gy);
                PathSmoother.Build(g, start, cells, final, 192, points);
                Assert.That(points[points.Count - 1], Is.EqualTo(final));
                Assert.That(points.Count, Is.LessThanOrEqualTo(cells.Count + 1));
                var prev = start;
                foreach (var p in points)
                {
                    Assert.That(PathSmoother.Clear(g, prev, p, 192) || Space.Distance(prev, p) <= Space.Cell * 3 / 2, Is.True, $"{seed}: {prev} → {p}");
                    prev = p;
                }
            }
        }

        [Test]
        public void ChangingTheGridAdvancesTheVersionAndAUnitRepathsAroundTheNewBuilding()
        {
            var setup = Lab.Setup();
            setup.Units.Add((0, UnitKind.Infantry, Lab.At(6, 7)));
            setup.Units.Add((0, UnitKind.Worker, Lab.At(5, 12)));
            var m = Lab.Make(setup);
            var u = Lab.UnitOf(m, 0, UnitKind.Infantry);
            var w = Lab.UnitOf(m, 0, UnitKind.Worker);
            Lab.Ok(m, 0, Command.Move(new[] { u.Id }, Lab.At(17, 7)));
            m.Step();
            var version = m.Grid.Version;
            Lab.Ok(m, 0, Command.Build(w.Id, BuildingKind.Barracks, 10, 6));
            Lab.RunUntil(m, x => x.Grid.Version != version, 200, "基礎で格子が変わる");
            var violations = "";
            Lab.RunUntil(m, x =>
            {
                violations += Lab.WallViolations(x);
                return u.Order.Kind == OrderKind.Idle;
            }, 600, "到着");
            Assert.That(violations, Is.Empty);
            Assert.That(Space.Distance(u.Position, Lab.At(17, 7)), Is.LessThan(Space.Cell));
        }
    }
}
