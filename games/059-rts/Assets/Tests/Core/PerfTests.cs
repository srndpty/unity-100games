using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// 負荷の場面ごとの Step の時間（p50・p95・p99・最大）と、経路の探索の回数・閉じたマスの数。
    /// 局所的な密集・経路の無効化（資源の消滅・建物の完成と破壊）・同じ資源に集まる作業員を、草地の衝突とは別に測る。
    /// </summary>
    public sealed class PerfTests
    {
        private sealed class Report
        {
            public readonly List<double> Ms = new();
            public long Searches;
            public long Expanded;
            public int MaxSearches;

            public string Line(string name)
            {
                var s = Ms.OrderBy(x => x).ToList();
                string P(int q) => s[(s.Count - 1) * q / 100].ToString("F3", CultureInfo.InvariantCulture);
                return $"{name}：p50 {P(50)} ms・p95 {P(95)} ms・p99 {P(99)} ms・最大 {s[s.Count - 1].ToString("F3", CultureInfo.InvariantCulture)} ms（{s.Count} Tick）、経路の探索 {Searches} 回（1 Tick 最大 {MaxSearches}）・閉じたマス {Expanded}";
            }

            public double P95 => Ms.OrderBy(x => x).ElementAt((Ms.Count - 1) * 95 / 100);
        }

        private static Report Measure(Match m, int ticks, System.Action<Match>? each = null)
        {
            var r = new Report();
            var sw = new Stopwatch();
            for (var t = 0; t < ticks && !m.IsOver; t++)
            {
                each?.Invoke(m);
                sw.Restart();
                m.Step();
                sw.Stop();
                r.Ms.Add(sw.Elapsed.TotalMilliseconds);
                r.Searches += m.PathSearches;
                r.Expanded += m.PathExpanded;
                r.MaxSearches = System.Math.Max(r.MaxSearches, m.PathSearches);
            }

            return r;
        }

        /// <summary>中央に幅 2 マスの通路 1 つだけの壁がある 40 × 22 の面。</summary>
        private static MapData Wall()
        {
            var marks = new List<(int, int, char)>();
            for (var y = 0; y < 22; y++)
            {
                if (y is 10 or 11) { continue; }
                marks.Add((19, y, '#'));
                marks.Add((20, y, '#'));
            }

            return Lab.Field(40, 22, marks.ToArray());
        }

        private static MatchSetup Bases(MapData map)
        {
            var s = Lab.Setup(map, ore: 0, wood: 0);
            s.Buildings.Clear();
            s.Buildings.Add((0, BuildingKind.Base, 1, 1, true));
            s.Buildings.Add((1, BuildingKind.Base, 36, 18, true));
            return s;
        }

        [Test]
        public void ArmiesMeetingInANarrowCorridor()
        {
            var setup = Bases(Wall());
            for (var i = 0; i < 50; i++)
            {
                var kind = (UnitKind)(1 + (i % 3));
                setup.Units.Add((0, kind, Lab.At(8 + (i % 10), 6 + (i / 10))));
                setup.Units.Add((1, kind, Lab.At(31 - (i % 10), 15 - (i / 10))));
            }

            var m = Lab.Make(setup);
            Lab.Ok(m, 0, Command.AttackMove(m.Units.Where(u => u.Side == 0).Select(u => u.Id), Lab.At(32, 12)));
            Lab.Ok(m, 1, Command.AttackMove(m.Units.Where(u => u.Side == 1).Select(u => u.Id), Lab.At(7, 9)));
            var r = Measure(m, 1200);
            TestContext.WriteLine(r.Line("通路で 100 体がぶつかる"));
            Assert.That(r.P95, Is.LessThan(50.0));
            Assert.That(Lab.WallViolations(m), Is.Empty);
        }

        [Test]
        public void ManyWorkersOnOneNodeAndMassDepletion()
        {
            var c = Lab.Config();
            c.OrePerNode = 40;
            var marks = new List<(int, int, char)>();
            for (var x = 6; x <= 30; x += 2) { marks.Add((x, 12, 'o')); }
            var setup = Bases(Lab.Field(40, 22, marks.ToArray()));
            for (var i = 0; i < 30; i++) { setup.Units.Add((0, UnitKind.Worker, Lab.At(4 + (i % 6), 6 + (i / 6)))); }
            var m = Lab.Make(setup, c);
            var ids = m.Units.Select(u => u.Id).ToArray();
            Lab.Ok(m, 0, Command.Gather(ids, m.Nodes.OrderBy(n => n.X).First().Id));
            var r = Measure(m, 2400);
            TestContext.WriteLine(r.Line($"30 人が同じ資源へ集まり、資源が次々に尽きる（残り {m.Nodes.Count} マス）"));
            Assert.That(r.P95, Is.LessThan(50.0));
            Assert.That(m.Nodes.Count, Is.LessThan(13), "資源が尽きて次の資源へ移る");
            Assert.That(m.TreasuryOf(0).IncomeOre, Is.GreaterThan(0));
        }

        [Test]
        public void BuildingsCompletingAndFallingInvalidatePaths()
        {
            var c = Lab.Config();
            c.Depot.BuildTicks = 40;
            c.Depot.MaxHp = 60;
            var setup = Bases(Lab.Field(40, 22));
            setup.Ore = Enumerable.Repeat(100000, 2).ToArray();
            setup.Wood = Enumerable.Repeat(100000, 2).ToArray();
            for (var i = 0; i < 40; i++) { setup.Units.Add((0, UnitKind.Infantry, Lab.At(5 + (i % 8), 14 + (i / 8)))); }
            for (var i = 0; i < 10; i++) { setup.Units.Add((0, UnitKind.Worker, Lab.At(5 + i, 12))); }
            for (var i = 0; i < 20; i++) { setup.Units.Add((1, UnitKind.Siege, Lab.At(14 + (i % 10), 3 + (i / 10)))); }
            var m = Lab.Make(setup, c);
            var army = m.Units.Where(u => u.Side == 0 && u.Kind == UnitKind.Infantry).Select(u => u.Id).ToArray();
            var workers = m.Units.Where(u => u.Kind == UnitKind.Worker).ToArray();
            var next = 0;
            var r = Measure(m, 1200, x =>
            {
                // 兵は面を往復し、作業員は補給所を次々に建て、相手の攻城がそれを壊す（格子の版が何度も変わる）。
                if (x.Tick % 200 == 0) { x.Issue(0, Command.Move(army, Lab.At(x.Tick % 400 == 0 ? 33 : 6, 16))); }
                var w = workers[next % workers.Length];
                next++;
                if (x.UnitById(w.Id) != null && w.Order.Kind == OrderKind.Idle) { x.Issue(0, Command.Build(w.Id, BuildingKind.Depot, 6 + ((next * 3) % 26), 7 + (next % 4))); }
            });
            TestContext.WriteLine(r.Line($"建物の完成と破壊で格子の版が変わる（版 {m.Grid.Version}）"));
            Assert.That(m.Grid.Version, Is.GreaterThan(10));
            Assert.That(r.P95, Is.LessThan(50.0));
        }
    }
}
