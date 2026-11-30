using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>店の配置・来店予定・設定の検証。</summary>
    public sealed class SetupTests
    {
        [Test]
        public void LayoutRoutesFollowEdgesAndAreShortest()
        {
            var l = DinerLayout.Default();
            var n = l.Nodes.Count;
            for (var a = 0; a < n; a++)
            {
                for (var b = 0; b < n; b++)
                {
                    var route = l.Route(a, b);
                    var length = 0;
                    var cur = a;
                    foreach (var next in route)
                    {
                        Assert.That(l.Edges.Any(e => (e.A == cur && e.B == next) || (e.A == next && e.B == cur)), $"{cur}-{next} は辺");
                        length += DinerLayout.Manhattan(l.Nodes[cur], l.Nodes[next]);
                        cur = next;
                    }

                    Assert.That(cur, Is.EqualTo(b));
                    Assert.That(length, Is.EqualTo(l.Distance(a, b)));
                    Assert.That(l.Distance(a, b), Is.GreaterThanOrEqualTo(DinerLayout.Manhattan(l.Nodes[a], l.Nodes[b])), "直線より短くならない");
                }
            }
        }

        [Test]
        public void ClickAreasDoNotOverlapAndStayOnScreen()
        {
            var l = DinerLayout.Default();
            var areas = new List<IntGeometry.Rect>();
            for (var i = 0; i < l.Tables.Count; i++) { areas.Add(l.TableArea(i)); }
            for (var i = 0; i < l.QueueSlots.Count; i++) { areas.Add(l.QueueArea(i)); }
            for (var i = 0; i < l.PassSlots.Count; i++) { areas.Add(l.PassArea(i)); }
            for (var i = 0; i < areas.Count; i++)
            {
                var a = areas[i];
                Assert.That(a.MinX >= 0 && a.MinY >= 0 && a.MaxX <= DinerLayout.Columns * DinerLayout.Cell && a.MaxY <= DinerLayout.Rows * DinerLayout.Cell, a.ToString());
                for (var j = i + 1; j < areas.Count; j++)
                {
                    var b = areas[j];
                    var overlap = a.MinX <= b.MaxX && b.MinX <= a.MaxX && a.MinY <= b.MaxY && b.MinY <= a.MaxY;
                    Assert.That(overlap, Is.False, $"{a} と {b}");
                }
            }

            Assert.That(l.MaxSeats, Is.EqualTo(4));
            Assert.That(l.Tables.Count(t => t.Seats == 4), Is.EqualTo(3));
            Assert.That(l.Tables.Count(t => t.Seats == 2), Is.EqualTo(3));
        }

        [Test]
        public void ArrivalPlanIsReproducibleAndBusiestAtMidday()
        {
            var c = new DinerConfig();
            var a = ArrivalPlan.Create(c, 7);
            var b = ArrivalPlan.Create(c, 7);
            Assert.That(a.Select(x => (x.Tick, x.Kind, x.Size)), Is.EqualTo(b.Select(x => (x.Tick, x.Kind, x.Size))));
            Assert.That(ArrivalPlan.Create(c, 8).Select(x => x.Tick), Is.Not.EqualTo(a.Select(x => x.Tick)));

            var last = -1;
            foreach (var x in a)
            {
                Assert.That(x.Tick, Is.GreaterThan(last));
                Assert.That(x.Tick, Is.LessThan(c.OpenTicks));
                var t = c.Type(x.Kind);
                Assert.That(x.Size, Is.InRange(t.MinSize, t.MaxSize));
                last = x.Tick;
            }

            Assert.That(ArrivalPlan.IntervalAt(c, c.OpenTicks / 2), Is.EqualTo(c.PeakIntervalTicks));
            Assert.That(ArrivalPlan.IntervalAt(c, 0), Is.EqualTo(c.BaseIntervalTicks));
            Assert.That(ArrivalPlan.IntervalAt(c, c.OpenTicks / 4), Is.InRange(c.PeakIntervalTicks + 1, c.BaseIntervalTicks - 1));

            // 20 シードを合わせて、真ん中の 3 分の 1 に来る組は端の 3 分の 1 より多い
            int mid = 0, edge = 0;
            for (var s = 1; s <= 20; s++)
            {
                foreach (var x in ArrivalPlan.Create(c, s))
                {
                    if (x.Tick >= c.OpenTicks / 3 && x.Tick < c.OpenTicks * 2 / 3) { mid++; }
                    if (x.Tick < c.OpenTicks / 3) { edge++; }
                }
            }

            Assert.That(mid, Is.GreaterThan(edge));
        }

        [Test]
        public void ArrivalTimesDoNotDependOnTypeWeights()
        {
            var c = new DinerConfig();
            var d = new DinerConfig();
            d.Types[0].Weight = 90;
            var a = ArrivalPlan.Create(c, 3).Select(x => x.Tick);
            var b = ArrivalPlan.Create(d, 3).Select(x => x.Tick);
            Assert.That(b, Is.EqualTo(a));
        }

        [Test]
        public void AllFiveTypesAppearAcrossADay()
        {
            var kinds = new HashSet<CustomerKind>();
            for (var s = 1; s <= 3; s++)
            {
                foreach (var x in ArrivalPlan.Create(new DinerConfig(), s)) { kinds.Add(x.Kind); }
            }

            Assert.That(kinds.Count, Is.EqualTo(5));
        }

        [Test]
        public void DefaultConfigIsValid()
        {
            Assert.That(new DinerConfig().Validate(DinerLayout.Default()), Is.Empty);
        }

        private static IEnumerable<TestCaseData> InvalidConfigs()
        {
            TestCaseData Case(string name, System.Action<DinerConfig> edit, string expect) => new TestCaseData(edit, expect).SetName($"Invalid_{name}");
            yield return Case("Open0", c => c.OpenTicks = 0, nameof(DinerConfig.OpenTicks));
            yield return Case("Speed0", c => c.WaiterSpeed = 0, nameof(DinerConfig.WaiterSpeed));
            yield return Case("QueueOverSlots", c => c.QueueCapacity = 6, nameof(DinerConfig.QueueCapacity));
            yield return Case("PassOverSlots", c => c.PassCapacity = 5, nameof(DinerConfig.PassCapacity));
            yield return Case("TaskCap0", c => c.TaskCapacity = 0, nameof(DinerConfig.TaskCapacity));
            yield return Case("PeakOverBase", c => c.PeakIntervalTicks = c.BaseIntervalTicks + 1, nameof(DinerConfig.PeakIntervalTicks));
            yield return Case("JitterTooWide", c => c.JitterTicks = c.PeakIntervalTicks, nameof(DinerConfig.JitterTicks));
            yield return Case("NoTypes", c => c.Types = new CustomerTypeConfig[4], nameof(DinerConfig.Types));
            yield return Case("NullType", c => c.Types[2] = null!, "Couple");
            yield return Case("TooLargeParty", c => c.Types[3].MaxSize = 5, "Family");
            yield return Case("MinOverMax", c => c.Types[0].MinSize = 3, "Student");
            yield return Case("ZeroWeights", c =>
            {
                foreach (var t in c.Types) { t.Weight = 0; }
            }, "重み");
            yield return Case("Drain0", c => c.Types[1].DrainIntervalTicks = 0, "Worker");
            yield return Case("NegativePrice", c => c.Types[4].Price = -1, "Elder");
            yield return Case("TargetOrder", c => c.TwoStarSales = c.TargetSales - 1, "閾値");
            yield return Case("Target0", c => c.TargetSales = 0, nameof(DinerConfig.TargetSales));
        }

        [TestCaseSource(nameof(InvalidConfigs))]
        public void InvalidConfigIsRejectedWithReason(System.Action<DinerConfig> edit, string expect)
        {
            var c = new DinerConfig();
            edit(c);
            var errors = c.Validate(DinerLayout.Default());
            Assert.That(errors.Any(e => e.Contains(expect, System.StringComparison.Ordinal)), Is.True, string.Join(" / ", errors));
            Assert.Throws<System.ArgumentException>(() => Day.Create(c, 1));
        }

        [Test]
        public void ScriptedArrivalsAreValidated()
        {
            var c = new DinerConfig();
            Assert.Throws<System.ArgumentException>(() => Day.Scripted(c, new[] { new Arrival(5, CustomerKind.Couple, 2), new Arrival(4, CustomerKind.Couple, 2) }));
            Assert.Throws<System.ArgumentException>(() => Day.Scripted(c, new[] { new Arrival(c.OpenTicks, CustomerKind.Couple, 2) }));
            Assert.Throws<System.ArgumentException>(() => Day.Scripted(c, new[] { new Arrival(0, CustomerKind.Couple, 5) }));
            Assert.Throws<System.ArgumentException>(() => Day.Scripted(c, new[] { new Arrival(0, (CustomerKind)9, 1) }));
        }

        [Test]
        public void DayKeepsItsOwnCopyOfTheConfig()
        {
            var c = new DinerConfig();
            var day = Day.Create(c, 1);
            c.Types[0].Price = 999;
            c.WaiterSpeed = 1;
            Assert.That(day.TypeOf(CustomerKind.Student).Price, Is.Not.EqualTo(999));
            Assert.That(day.Config.WaiterSpeed, Is.Not.EqualTo(1));
            day.Config.Types[0].Price = 555;
            Assert.That(day.TypeOf(CustomerKind.Student).Price, Is.Not.EqualTo(555));
        }
    }
}
