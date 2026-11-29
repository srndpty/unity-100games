using System.Collections.Generic;
using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>ローカル回避：壁からの押し出し・押し合い・狭い通路・すれ違い・一様グリッド。</summary>
    public sealed class SteeringTests
    {
        [Test]
        public void ResolveWallsLeavesNoOverlapWithBlockedCells()
        {
            var g = new NavGrid(Lab.Field(12, 10, (5, 5, '#'), (6, 5, '#'), (5, 6, '#'), (2, 2, '#')));
            var r = new SeededRandom(5);
            for (var k = 0; k < 3000; k++)
            {
                var radius = r.Range(64, 480);
                var p = new Vec2i(r.Next(12 * Space.Cell), r.Next(10 * Space.Cell));

                // 前提：中心は通れないマスの外。
                if (!g.Passable(Space.CellOf(p.X), Space.CellOf(p.Y))) { continue; }
                var q = Steering.ResolveWalls(g, p, radius);
                Assert.That(g.Passable(Space.CellOf(q.X), Space.CellOf(q.Y)), Is.True, $"{p} r={radius} → {q}");
                Assert.That(q.X, Is.InRange(radius, (12 * Space.Cell) - radius));
                Assert.That(q.Y, Is.InRange(radius, (10 * Space.Cell) - radius));
                for (var y = 0; y < 10; y++)
                {
                    for (var x = 0; x < 12; x++)
                    {
                        if (g.Passable(x, y)) { continue; }
                        var d = (long)radius - 2;
                        Assert.That(new CellRect(x, y, 1, 1).DistanceSquared(q), Is.GreaterThanOrEqualTo(d * d), $"{p} r={radius} → {q} が ({x}, {y}) に重なる");
                    }
                }
            }
        }

        [Test]
        public void SpatialGridFindsTheSameNeighborsAsBruteForce()
        {
            var r = new SeededRandom(9);
            var grid = new SpatialGrid(10, 8);
            var points = new Vec2i[300];
            for (var i = 0; i < points.Length; i++)
            {
                // 範囲外の点も混ぜる（端のマスへ寄せる）。
                points[i] = new Vec2i(r.Range(-2000, (10 * Space.Cell) + 2000), r.Range(-2000, (8 * Space.Cell) + 2000));
            }

            grid.Build(points, points.Length);
            for (var k = 0; k < 200; k++)
            {
                var c = new Vec2i(r.Range(-1000, 11 * Space.Cell), r.Range(-1000, 9 * Space.Cell));
                var range = r.Range(0, 3 * Space.Cell);
                var found = new HashSet<int>();
                grid.Range(c, range, out var x0, out var x1, out var y0, out var y1);
                for (var y = y0; y <= y1; y++)
                {
                    for (var x = x0; x <= x1; x++)
                    {
                        for (var i = grid.First(x, y); i >= 0; i = grid.Next(i))
                        {
                            Assert.That(found.Add(i), Is.True, "同じ点を 2 回返さない");
                        }
                    }
                }

                for (var i = 0; i < points.Length; i++)
                {
                    var inside = System.Math.Abs(points[i].X - c.X) <= range && System.Math.Abs(points[i].Y - c.Y) <= range;
                    if (inside) { Assert.That(found.Contains(i), Is.True, $"見逃し {points[i]}（中心 {c}、半辺 {range}）"); }
                }
            }
        }

        [Test]
        public void StackedUnitsSpreadApart()
        {
            var setup = Lab.Setup();
            for (var i = 0; i < 10; i++) { setup.Units.Add((0, UnitKind.Infantry, Lab.At(10, 7))); }
            var m = Lab.Make(setup);
            long Overlap()
            {
                long sum = 0;
                for (var i = 0; i < m.Units.Count; i++)
                {
                    for (var j = i + 1; j < m.Units.Count; j++)
                    {
                        var a = m.Units[i];
                        var b = m.Units[j];
                        var s = m.Rules.Radius(a.Kind) + m.Rules.Radius(b.Kind);
                        sum += System.Math.Max(0, s - Space.Distance(a.Position, b.Position));
                    }
                }

                return sum;
            }

            var before = Overlap();
            Lab.Run(m, 60);
            var after = Overlap();
            Assert.That(after, Is.LessThan(before / 10), $"重なり {before} → {after}");
            Assert.That(Lab.WallViolations(m), Is.Empty);
        }

        /// <summary>真ん中に縦の壁があり、幅 2 マスの通路が 1 つだけある面。</summary>
        private static MapData Corridor()
        {
            var marks = new List<(int, int, char)>();
            for (var y = 0; y < 14; y++)
            {
                if (y is 6 or 7) { continue; }
                marks.Add((11, y, '#'));
                marks.Add((12, y, '#'));
            }

            return Lab.Field(24, 14, marks.ToArray());
        }

        [Test]
        public void TwentyUnitsSqueezeThroughANarrowCorridor()
        {
            var setup = Lab.Setup(Corridor());
            for (var i = 0; i < 20; i++) { setup.Units.Add((0, UnitKind.Infantry, Lab.At(4 + (i % 5), 4 + (i / 5)))); }
            var m = Lab.Make(setup);
            var ids = m.Units.Where(u => u.Kind == UnitKind.Infantry).Select(u => u.Id).ToArray();
            Lab.Ok(m, 0, Command.Move(ids, Lab.At(18, 7)));
            var violations = "";
            Lab.RunUntil(m, x =>
            {
                violations += Lab.WallViolations(x);
                return ids.All(id => x.UnitById(id)!.Order.Kind == OrderKind.Idle);
            }, 1500, "全員の到着");
            Assert.That(violations, Is.Empty);
            foreach (var id in ids)
            {
                Assert.That(Space.CellOf(m.UnitById(id)!.Position.X), Is.GreaterThan(12), $"{id} が通路を抜けた");
            }
        }

        [Test]
        public void TwoGroupsPassEachOtherInTheCorridor()
        {
            var setup = Lab.Setup(Corridor());
            for (var i = 0; i < 8; i++)
            {
                setup.Units.Add((0, UnitKind.Infantry, Lab.At(5 + (i % 4), 5 + (i / 4))));
                setup.Units.Add((0, UnitKind.Archer, Lab.At(16 + (i % 4), 7 + (i / 4))));
            }

            var m = Lab.Make(setup);
            var left = m.Units.Where(u => u.Kind == UnitKind.Infantry).Select(u => u.Id).ToArray();
            var right = m.Units.Where(u => u.Kind == UnitKind.Archer).Select(u => u.Id).ToArray();
            Lab.Ok(m, 0, Command.Move(left, Lab.At(18, 4)));
            Lab.Ok(m, 0, Command.Move(right, Lab.At(5, 10)));
            var violations = "";
            Lab.RunUntil(m, x =>
            {
                violations += Lab.WallViolations(x);
                return x.Units.All(u => u.Order.Kind == OrderKind.Idle);
            }, 2000, "両方の到着");
            Assert.That(violations, Is.Empty);
            Assert.That(left.All(id => Space.CellOf(m.UnitById(id)!.Position.X) > 12), Is.True, "左の組が右へ抜けた");
            Assert.That(right.All(id => Space.CellOf(m.UnitById(id)!.Position.X) < 11), Is.True, "右の組が左へ抜けた");
        }

        [Test]
        public void AGroupMoveSpreadsGoalsOverPassableCells()
        {
            var setup = Lab.Setup(Corridor());
            for (var i = 0; i < 12; i++) { setup.Units.Add((0, UnitKind.Infantry, Lab.At(4 + (i % 4), 4 + (i / 4)))); }
            var m = Lab.Make(setup);
            var ids = m.Units.Select(u => u.Id).ToArray();
            var goals = Formation.Assign(m, ids, Lab.At(10, 7));
            Assert.That(goals.Distinct().Count(), Is.EqualTo(ids.Length), "目標の点が重ならない");
            foreach (var g in goals) { Assert.That(m.Grid.Passable(Space.CellOf(g.X), Space.CellOf(g.Y)), Is.True, $"{g}"); }
        }

        [Test]
        public void AnUnreachableGoalStopsAtTheNearestReachablePlace()
        {
            // 岩で囲まれた所を目標にする。
            var marks = new List<(int, int, char)>();
            for (var x = 14; x <= 18; x++)
            {
                marks.Add((x, 4, '#'));
                marks.Add((x, 8, '#'));
            }

            for (var y = 5; y <= 7; y++)
            {
                marks.Add((14, y, '#'));
                marks.Add((18, y, '#'));
            }

            var setup = Lab.Setup(Lab.Field(24, 14, marks.ToArray()));
            setup.Units.Add((0, UnitKind.Infantry, Lab.At(5, 6)));
            var m = Lab.Make(setup);
            var u = Lab.UnitOf(m, 0, UnitKind.Infantry);
            Lab.Ok(m, 0, Command.Move(new[] { u.Id }, Lab.At(16, 6)));
            Lab.RunUntil(m, x => u.Order.Kind == OrderKind.Idle, 600, "止まる");
            Assert.That(Space.CellOf(u.Position.X), Is.EqualTo(13), "囲いの手前で止まる");
        }
    }
}
