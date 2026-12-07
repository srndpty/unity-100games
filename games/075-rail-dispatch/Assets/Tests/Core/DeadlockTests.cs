using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：対向列車のデッドロックを検出（実際の運転の場面と、探索の参照実装との照合）。</summary>
    public sealed class DeadlockTests
    {
        private static readonly int[] _allThree = { 0, 1, 2 };

        /// <summary>
        /// 列車 2・3（西行き）を C1・C2 に入れ、列車 1（東行き）を B1 まで運ぶ。ここまでは誰も立ち往生していない。
        /// </summary>
        private static RailRun TwoWestboundAtCAndOneEastboundAtB()
        {
            var config = TestKit.Config(TestKit.Eastbound("1"), TestKit.Westbound("2"), TestKit.Westbound("3", 1));
            var run = new RailRun(config, TestKit.Layout, 1);
            var plan = TestKit.Plan(
                (0, "W>-A1 A1E-L1E L1E-B1"),
                (1, "E<-D1 D1W-L3W L3W-C1"),
                (2, "E<-D2 D2W-L3W L3W-C2"));
            Assert.That(TestKit.Drive(run, plan, 3000, r =>
                TestKit.SignalOf(r, 0) == TestKit.Signal("B1E") && r.TrainAt(0).AtStop
                && TestKit.SignalOf(r, 1) == TestKit.Signal("C1W") && r.TrainAt(1).AtStop
                && TestKit.SignalOf(r, 2) == TestKit.Signal("C2W") && r.TrainAt(2).AtStop), Is.True);
            return run;
        }

        [Test]
        public void TrainsThatCanStillMoveAreNotDeadlocked()
        {
            var run = TwoWestboundAtCAndOneEastboundAtB();
            for (var i = 0; i < 300; i++) { run.Step(); }
            Assert.That(run.Status, Is.EqualTo(RunStatus.Running), "全員が待っていても、L2 が空いていれば西行きは出られる");
            Assert.That(run.StuckTrains, Is.Empty);
        }

        /// <summary>
        /// 終端の D で折り返した列車（先頭は番線の途中で止まり、先の進路を待つ）と、D2 で止まった西行きで D が埋まっているのに、
        /// 東行きを L3 の中間の信号まで入れると立ち往生になる。折り返した列車は道筋の終わりに届かないまま待つので、
        /// 「停車して、先のセクションがなく発てない列車」も待っている列車に数える。
        /// </summary>
        [Test]
        public void ReversedTrainAtTheTerminalTakesPartInADeadlock()
        {
            var config = TestKit.Config(
                TestKit.Train("R", Side.West, 0, Side.West, 3000, "3:1:1 0:2:2"),
                TestKit.Train("W", Side.East, 0, Side.West, 3000, "3:1:2000 0:2100:2100"),
                TestKit.Train("E", Side.West, 50, Side.East, 3000, "3:60:60"));
            config.Schedules[0].Stops[0].Reverse = true;
            var run = new RailRun(config, TestKit.Layout, 1);
            var plan = TestKit.Plan(
                (0, "W>-A1 A1E-L1E L1E-B1 B1E-L2E L2E-C1 C1E-L3E L3E-D1"),
                (1, "E<-D2"),
                (2, "W>-A1 A1E-L1E L1E-B1 B1E-L2E L2E-C1 C1E-L3E"));
            Assert.That(TestKit.Drive(run, plan, 3000, r => r.Status != RunStatus.Running), Is.True);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Deadlock));
            Assert.That(run.StuckTrains, Is.EqualTo(_allThree));
            Assert.That(run.TrainAt(0).Heading, Is.EqualTo(Heading.West), "列車 R は D で折り返している");
            Assert.That(TestKit.SignalOf(run, 2), Is.EqualTo(TestKit.Signal("L3E")));
        }

        /// <summary>
        /// 東行きと西行きが同じころ C の両番線へ入ると、先頭は番線に入っても最後尾が反対側の分岐にかかり、互いの出口を塞ぐ。
        /// 進めば分岐は空くので立ち往生ではない（先頭が道筋の最後のセクションに入っただけの列車を待ちに数えない）。
        /// 入線の時刻をずらした全ての組で、互いの最後尾が分岐にかかる Tick が 1 つ以上あり、どの組も止まるまでデッドロックにならない。
        /// </summary>
        [Test]
        public void TrainsStillPullingIntoPlatformsAreNotDeadlocked()
        {
            var crossed = 0;
            for (var offset = 150; offset <= 190; offset++)
            {
                var config = TestKit.Config(
                    TestKit.Train("E", Side.West, 0, Side.East, 2000, "2:1:1000"),
                    TestKit.Train("W", Side.East, offset, Side.West, 2000, $"2:{offset + 1}:1000"));
                var run = new RailRun(config, TestKit.Layout, 1);
                var plan = TestKit.Plan(
                    (0, "W>-A1 A1E-L1E L1E-B1 B1E-L2E L2E-C2"),
                    (1, "E<-D1 D1W-L3W L3W-C1"));
                var seen = false;
                Assert.That(TestKit.Drive(run, plan, 1000, r =>
                {
                    seen |= r.TrainAt(0).HeadSection == TestKit.Section("C2") && r.TrainAt(1).HeadSection == TestKit.Section("C1")
                        && r.OwnerOf(TestKit.Section("C.W")) == 0 && r.OwnerOf(TestKit.Section("C.E")) == 1;
                    return r.Status != RunStatus.Running || (r.TrainAt(0).AtStop && r.TrainAt(1).AtStop);
                }), Is.True);
                Assert.That(run.Status, Is.EqualTo(RunStatus.Running), $"入線のずれ {offset}");
                if (seen) { crossed++; }
            }

            Assert.That(crossed, Is.GreaterThan(0), "互いの最後尾が分岐にかかる場面を作れていない");
        }

        [Test]
        public void OpposingTrainsAroundASingleLineAreDetected()
        {
            var run = TwoWestboundAtCAndOneEastboundAtB();

            // 誤り：C が西行きで埋まっているのに、東行きを L2 へ入れる（中間の信号までの進路は設定できる）。
            Assert.That(run.SetRoute(TestKit.Route("B1E-L2E")).Result, Is.EqualTo(RouteResult.Set));
            var steps = 0;
            while (run.Status == RunStatus.Running && steps++ < 500) { run.Step(); }

            Assert.That(run.Status, Is.EqualTo(RunStatus.Deadlock));
            Assert.That(run.StuckTrains, Is.EqualTo(_allThree));
            Assert.That(run.Events.Any(e => e.Kind == RailEventKind.Deadlock), Is.True);
            Assert.That(TestKit.SignalOf(run, 0), Is.EqualTo(TestKit.Signal("L2E")), "列車 1 は単線の中間の信号で止まった Tick に検出される");
            Assert.That(run.SetRoute(TestKit.Route("C1W-L2W")).Result, Is.EqualTo(RouteResult.NotRunning), "終わった後の命令は拒否");
            Assert.That(run.Cancel(TestKit.Signal("L2E")), Is.EqualTo(CancelResult.NotRunning));
            var tick = run.Tick;
            run.Step();
            Assert.That(run.Tick, Is.EqualTo(tick));
            Assert.That(run.Events, Is.Empty, "終わった後の Tick でも出来事は消える");
        }

        [Test]
        public void TrainEnteringAtAFullTerminalIsDeadlocked()
        {
            // 西行き 2 本が A1・A2 で西の境界へ出るのを待ち、東行きが西の境界に入線して A を待つ。
            var config = TestKit.Config(TestKit.Westbound("2"), TestKit.Westbound("3", 1), TestKit.Eastbound("1", 400));
            var run = new RailRun(config, TestKit.Layout, 1);
            var plan = TestKit.Plan(
                (0, "E<-D1 D1W-L3W L3W-C1 C1W-L2W L2W-B1 B1W-L1W L1W-A1"),
                (1, "E<-D2 D2W-L3W L3W-C2 C2W-L2W L2W-B2 B2W-L1W L1W-A2"));
            Assert.That(TestKit.Drive(run, plan, 5000, r => r.Status != RunStatus.Running), Is.True);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Deadlock));
            Assert.That(run.StuckTrains, Is.EqualTo(_allThree));
        }

        /// <summary>
        /// 参照実装との照合：製品の路線に列車 2・3 本を全ての置き方で置き（全員が信号で待つ、単線の向きは矛盾させない）、
        /// 「どの列車も、空いていて反対向きのいない進路を 1 つ選んでその終わりへ移る（境界なら退場）」を全ての順序で探索する。
        /// 検出した列車はどの到達状態でも動けず、検出しなければ今すぐ動ける列車がいる。
        /// </summary>
        [Test]
        public void DetectorAgreesWithExhaustiveSearch()
        {
            var layout = TestKit.Layout;
            var places = new List<(int Section, Heading Heading)>();
            for (var s = 0; s < layout.SectionCount; s++)
            {
                foreach (var heading in new[] { Heading.East, Heading.West })
                {
                    var signal = layout.SignalAt(s, heading);
                    if (signal >= 0 && !layout.SignalAt(signal).IsBoundary) { places.Add((s, heading)); }
                }
            }

            var deadlocks = 0;
            var free = 0;
            foreach (var trains in Placements(places))
            {
                if (!Consistent(layout, trains)) { continue; }
                var owners = Owners(layout, trains);
                var headings = trains.Select(t => t.Heading).ToArray();
                var waiting = trains.Select(t => layout.SignalAt(t.Section, t.Heading)).ToArray();
                var stuck = DeadlockDetector.Find(layout, owners, headings, waiting);
                var everMoves = Search(layout, trains);
                foreach (var t in stuck) { Assert.That(everMoves[t], Is.False, $"検出した列車 {t} が動ける配置：{Describe(layout, trains)}"); }

                if (stuck.Count > 0)
                {
                    deadlocks++;
                }
                else
                {
                    free++;
                    var anyNow = Enumerable.Range(0, trains.Length).Any(t => Moves(layout, trains, t).Any());
                    Assert.That(anyNow, Is.True, $"検出しないのに誰も動けない配置：{Describe(layout, trains)}");
                }
            }

            TestContext.WriteLine($"立ち往生 {deadlocks}・動ける {free}");
            Assert.That(deadlocks, Is.GreaterThan(0), "立ち往生の配置も照合した（網羅すると 3 本までで 8 通り）");
            Assert.That(free, Is.GreaterThan(10));
        }

        /// <summary>2 本と 3 本の全ての置き方（場所の組み合わせ、同じ場所は使わない）。</summary>
        private static IEnumerable<(int Section, Heading Heading)[]> Placements(List<(int Section, Heading Heading)> places)
        {
            for (var a = 0; a < places.Count; a++)
            {
                for (var b = a + 1; b < places.Count; b++)
                {
                    yield return new[] { places[a], places[b] };
                    for (var c = b + 1; c < places.Count; c++) { yield return new[] { places[a], places[b], places[c] }; }
                }
            }
        }

        private static bool Consistent(TrackLayout layout, (int Section, Heading Heading)[] trains)
        {
            for (var a = 0; a < trains.Length; a++)
            {
                for (var b = a + 1; b < trains.Length; b++)
                {
                    if (trains[a].Section == trains[b].Section) { return false; }
                    var groupA = layout.SectionAt(trains[a].Section).Group;
                    if (groupA >= 0 && groupA == layout.SectionAt(trains[b].Section).Group && trains[a].Heading != trains[b].Heading) { return false; }
                }
            }

            return true;
        }

        private static int[] Owners(TrackLayout layout, (int Section, Heading Heading)[] trains)
        {
            var owners = Enumerable.Repeat(-1, layout.SectionCount).ToArray();
            for (var t = 0; t < trains.Length; t++)
            {
                if (trains[t].Section >= 0) { owners[trains[t].Section] = t; }
            }

            return owners;
        }

        /// <summary>列車 t が今選べる進路（空いていて反対向きの持ち主がいない）。退場した列車（Section −1）は動かない。</summary>
        private static IEnumerable<Route> Moves(TrackLayout layout, (int Section, Heading Heading)[] trains, int t)
        {
            if (trains[t].Section < 0) { yield break; }
            var owners = Owners(layout, trains);
            var signal = layout.SignalAt(trains[t].Section, trains[t].Heading);
            foreach (var id in layout.RoutesFrom(signal))
            {
                var route = layout.RouteAt(id);
                var ok = true;
                foreach (var section in route.Sections)
                {
                    ok &= owners[section] < 0;
                    var group = layout.SectionAt(section).Group;
                    for (var s = 0; s < owners.Length && group >= 0; s++)
                    {
                        if (owners[s] >= 0 && layout.SectionAt(s).Group == group && trains[owners[s]].Heading != route.Heading) { ok = false; }
                    }
                }

                if (ok) { yield return route; }
            }
        }

        /// <summary>全ての到達状態を幅優先でたどり、列車ごとに「いずれ動けるか」を返す。</summary>
        private static bool[] Search(TrackLayout layout, (int Section, Heading Heading)[] start)
        {
            var moved = new bool[start.Length];
            var seen = new HashSet<string> { Key(start) };
            var queue = new Queue<(int Section, Heading Heading)[]>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var state = queue.Dequeue();
                for (var t = 0; t < state.Length; t++)
                {
                    foreach (var route in Moves(layout, state, t).ToList())
                    {
                        moved[t] = true;
                        var next = ((int, Heading)[])state.Clone();
                        var end = layout.SignalAt(route.To);
                        next[t] = end.IsBoundary ? (-1, state[t].Heading) : (end.Section, state[t].Heading);
                        if (seen.Add(Key(next))) { queue.Enqueue(next); }
                    }
                }
            }

            return moved;
        }

        private static string Key((int Section, Heading Heading)[] state) => string.Join(",", state.Select(s => $"{s.Section}{s.Heading}"));

        private static string Describe(TrackLayout layout, (int Section, Heading Heading)[] trains) =>
            string.Join(" / ", trains.Select(t => t.Section < 0 ? "退場" : $"{layout.SectionAt(t.Section).Name} {t.Heading}"));
    }
}
