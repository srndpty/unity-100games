using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：同じ閉塞へ 2 列車を入れない（連動の拒否・停止位置・乱択の長い通しの不変条件）。</summary>
    public sealed class BlockTests
    {
        [Test]
        public void SecondRouteFromTheSameSignalIsRefused()
        {
            var run = new RailRun(TestKit.Config(TestKit.Eastbound("1")), TestKit.Layout, 1);
            run.Step();
            Assert.That(run.SetRoute(TestKit.Route("W>-A1")).Result, Is.EqualTo(RouteResult.Set));
            var hash = run.Hash();
            var version = run.Version;
            Assert.That(run.SetRoute(TestKit.Route("W>-A2")).Result, Is.EqualTo(RouteResult.AlreadySet), "同じ信号からは 1 つだけ");
            Assert.That(run.SetRoute(TestKit.Route("W>-A1")).Result, Is.EqualTo(RouteResult.AlreadySet), "同じ進路の二重の設定");
            Assert.That(run.Hash(), Is.EqualTo(hash));
            Assert.That(run.Version, Is.EqualTo(version));
        }

        [Test]
        public void OccupiedAndReservedSectionsAreRefusedWithTheOwner()
        {
            // 列車 1 は A1 で 500 秒まで止まる。列車 2 は後から西から入る。
            var first = TestKit.Train("1", Side.West, 0, Side.East, 900, "0:10:500 1:600:600 2:700:700 3:800:800");
            var run = new RailRun(TestKit.Config(first, TestKit.Eastbound("2", 1)), TestKit.Layout, 1);
            Assert.That(TestKit.Drive(run, TestKit.Plan((0, "W>-A1")), 200, r => r.TrainAt(0).AtStop && TestKit.SignalOf(r, 1) == TestKit.Signal("W>")), Is.True);
            var a1 = TestKit.Section("A1");
            Assert.That(run.IsOccupied(a1), Is.True);

            var hash = run.Hash();
            var occupied = run.SetRoute(TestKit.Route("W>-A1"));
            Assert.That(occupied.Result, Is.EqualTo(RouteResult.Occupied));
            Assert.That(occupied.Section, Is.EqualTo(a1));
            Assert.That(occupied.Train, Is.EqualTo(0));
            Assert.That(run.Hash(), Is.EqualTo(hash), "拒否は状態を変えない");

            // 列車 1 が A1 から L1 への進路を持つ（発車は 500 秒なので A.E と L1a は予約のまま）。
            Assert.That(run.SetRoute(TestKit.Route("A1E-L1E")).Result, Is.EqualTo(RouteResult.Set));
            Assert.That(TestKit.Drive(run, TestKit.Plan((1, "W>-A2")), 200, r => r.TrainAt(1).AtStop), Is.True);
            var aEast = TestKit.Section("A.E");
            Assert.That(run.IsOccupied(aEast), Is.False);
            hash = run.Hash();
            var reserved = run.SetRoute(TestKit.Route("A2E-L1E"));
            Assert.That(reserved.Result, Is.EqualTo(RouteResult.Reserved));
            Assert.That(reserved.Section, Is.EqualTo(aEast));
            Assert.That(reserved.Train, Is.EqualTo(0));
            Assert.That(run.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void OpposingDirectionOnSingleLineIsRefused()
        {
            // 列車 1 が L2a に東向きで入って中間の信号で止まり、列車 2 は C1 から西へ L2 へ入ろうとする。
            var run = new RailRun(TestKit.Config(TestKit.Eastbound("1"), TestKit.Westbound("2")), TestKit.Layout, 1);
            var plan = TestKit.Plan((0, "W>-A1 A1E-L1E L1E-B1 B1E-L2E"), (1, "E<-D1 D1W-L3W L3W-C1"));
            Assert.That(TestKit.Drive(run, plan, 2000,
                r => TestKit.SignalOf(r, 0) == TestKit.Signal("L2E") && r.TrainAt(0).Body.Count == 1 && r.TrainAt(1).AtStop && r.TrainAt(1).NextStation == 2), Is.True);

            var hash = run.Hash();
            var answer = run.SetRoute(TestKit.Route("C1W-L2W"));
            Assert.That(answer.Result, Is.EqualTo(RouteResult.OpposingDirection));
            Assert.That(answer.Section, Is.EqualTo(TestKit.Section("L2a")));
            Assert.That(answer.Train, Is.EqualTo(0));
            Assert.That(run.OwnerOf(TestKit.Section("L2b")), Is.EqualTo(-1), "L2b は空いていても向きで拒否する");
            Assert.That(run.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void FollowingTrainsMayShareTheLineInTheSameDirection()
        {
            var run = new RailRun(TestKit.Config(TestKit.Eastbound("1"), TestKit.Eastbound("2", 1)), TestKit.Layout, 1);
            var plan = TestKit.Plan((0, "W>-A1 A1E-L1E L1E-B1"), (1, "W>-A2 A2E-L1E"));
            Assert.That(TestKit.Drive(run, plan, 2000, r => r.OwnerOf(TestKit.Section("L1b")) == 0 && r.OwnerOf(TestKit.Section("L1a")) == 1), Is.True,
                "同じ向きなら中間の信号の後ろに続いて入れる（続行運転）");
        }

        [TestCase(150_000)]
        [TestCase(100_000)]
        [TestCase(99_999)]
        public void TrainStopsExactlyAtTheEndOfItsRoute(int speed)
        {
            var config = TestKit.Config(TestKit.Eastbound("1"));
            config.TrainSpeed = speed;
            var run = new RailRun(config, TestKit.Layout, 1);
            for (var i = 0; i < 5; i++) { run.Step(); }

            // 進路がなければ境界の引き上げ線の出口（W> の手前）で止まり続ける。
            var body = run.TrainAt(0).Body;
            Assert.That(body.Count, Is.EqualTo(1));
            Assert.That(body[0].To, Is.EqualTo(StandardLayout.PortalLength));
            Assert.That(run.IsOccupied(TestKit.Section("A.W")), Is.False);

            Assert.That(run.SetRoute(TestKit.Route("W>-A1")).Result, Is.EqualTo(RouteResult.Set));
            var stopPoint = StandardLayout.SwitchLength + StandardLayout.PlatformLength;
            for (var i = 0; i < 20; i++)
            {
                run.Step();
                var head = run.TrainAt(0).Body[run.TrainAt(0).Body.Count - 1];
                var travelled = head.Section == TestKit.Section("A1") ? StandardLayout.SwitchLength + head.To : head.Section == TestKit.Section("A.W") ? head.To : 0;
                Assert.That(travelled, Is.LessThanOrEqualTo(stopPoint), "進路の終わりを 1 mm も越えない");
            }

            var last = run.TrainAt(0).Body[run.TrainAt(0).Body.Count - 1];
            Assert.That(last.Section, Is.EqualTo(TestKit.Section("A1")));
            Assert.That(last.To, Is.EqualTo(StandardLayout.PlatformLength));
            Assert.That(run.OwnerOf(TestKit.Section("A.E")), Is.EqualTo(-1), "進路のないセクションへは入らない");
        }

        [TestCase(100_000, 2, true)]
        [TestCase(99_999, 2, false)]
        [TestCase(99_999, 3, true)]
        public void SectionIsReleasedWhenTheTailExactlyLeavesIt(int speed, int ticks, bool released)
        {
            // 列車の長さ 200 m、境界の引き上げ線 400 m。先頭が出口から speed × ticks 進むと最後尾は 200 m + その分。
            var config = TestKit.Config(TestKit.Eastbound("1"));
            config.TrainSpeed = speed;
            var run = new RailRun(config, TestKit.Layout, 1);
            run.Step();
            Assert.That(run.SetRoute(TestKit.Route("W>-A1")).Result, Is.EqualTo(RouteResult.Set));
            for (var i = 0; i < ticks; i++) { run.Step(); }
            Assert.That(run.OwnerOf(TestKit.Section("WP")), Is.EqualTo(released ? -1 : 0));
        }

        /// <summary>
        /// 乱択の運転（進路・行程・急ぎ・取り消し）の全 Tick で不変条件を見る。既定の長さと速さに加え、設定の境界
        /// （列車の長さ 1 mm と番線の長さちょうど、速さの上限、1 Tick に分岐器や番線を通り抜ける速さ）でも回す。
        /// </summary>
        [TestCase(200_000, 20_000)]
        [TestCase(250_000, 350_000)]
        [TestCase(250_000, RailConfig.MaxSpeed)]
        [TestCase(1, RailConfig.MaxSpeed)]
        [TestCase(100_000, 99_999)]
        public void RandomDispatchingNeverPutsTwoTrainsInOneSection(int length, int speed)
        {
            var outcomes = new Dictionary<RunStatus, int>();
            for (var seed = 1; seed <= 40; seed++)
            {
                var run = new RailRun(new RailConfig { TrainLength = length, TrainSpeed = speed }, TestKit.Layout, seed);
                var random = new RandomSeries(seed * 31);
                for (var tick = 0; tick < 4000 && run.Status == RunStatus.Running; tick++)
                {
                    for (var t = 0; t < run.TrainCount; t++)
                    {
                        var signal = run.SignalAhead(t);
                        if (signal < 0 || !random.Chance(30)) { continue; }
                        if (random.Chance(50))
                        {
                            var routes = run.Layout.RoutesFrom(signal);
                            if (routes.Count > 0) { run.SetRoute(routes[random.Next(routes.Count)]); }
                        }
                        else
                        {
                            var itineraries = run.Layout.ItinerariesFrom(signal);
                            if (itineraries.Count > 0) { run.Dispatch(t, itineraries[random.Next(itineraries.Count)], random.Chance(30)); }
                        }
                    }

                    if (random.Chance(3)) { run.Cancel(random.Next(run.TrainCount)); }
                    run.Step();
                    TestKit.AssertInvariants(run);
                }

                outcomes[run.Status] = outcomes.TryGetValue(run.Status, out var count) ? count + 1 : 1;
            }

            TestContext.WriteLine(string.Join(", ", outcomes));
            Assert.That(outcomes.ContainsKey(RunStatus.Running), Is.False, "どの試合も終わる");
        }
    }
}
