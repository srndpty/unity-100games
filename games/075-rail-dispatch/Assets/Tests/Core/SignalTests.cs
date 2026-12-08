using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：閉塞解放後に信号が更新（予約の行程・区分解放）。行程・予約・急ぎ・取り消しと現示。</summary>
    public sealed class SignalTests
    {
        /// <summary>行程（始めの信号の名前と行き先のセクションの名前）。</summary>
        private static int Itinerary(string from, string end)
        {
            var id = TestKit.Layout.ItineraryTo(TestKit.Signal(from), TestKit.Section(end));
            Assert.That(id, Is.GreaterThanOrEqualTo(0), $"行程 {from}→{end} がありません。");
            return id;
        }

        /// <summary>列車 1 は A1 で 60 秒まで止まり、列車 2 は西の境界で A1 への行程を予約する。</summary>
        private static RailRun BookedBehindFirstTrain()
        {
            var first = TestKit.Train("1", Side.West, 0, Side.East, 900, "0:10:60 1:600:600 2:700:700 3:800:800");
            var run = new RailRun(TestKit.Config(first, TestKit.Eastbound("2", 1)), TestKit.Layout, 1);
            Assert.That(TestKit.Drive(run, TestKit.Plan((0, "W>-A1")), 200, r => r.TrainAt(0).AtStop && TestKit.SignalOf(r, 1) == TestKit.Signal("W>")), Is.True);
            var hash = run.Hash();
            var answer = run.Dispatch(1, Itinerary("W>", "A1"));
            Assert.That(answer.Result, Is.EqualTo(RouteResult.Booked));
            Assert.That(answer.Train, Is.EqualTo(0), "待つ理由は列車 1");
            Assert.That(run.BookingOf(1), Is.EqualTo(Itinerary("W>", "A1")));
            Assert.That(run.Hash(), Is.Not.EqualTo(hash), "予約はハッシュに入る");
            return run;
        }

        [Test]
        public void BookedItineraryOpensAndSignalClearsOnTheTickTheBlockIsReleased()
        {
            var run = BookedBehindFirstTrain();
            var signal = TestKit.Signal("W>");
            var route = TestKit.Route("W>-A1");
            var a1 = TestKit.Section("A1");
            Assert.That(run.Dispatch(0, Itinerary("A1E", "B1")).Result, Is.EqualTo(RouteResult.Set), "単線の中間の信号を通り抜けて次の駅の番線まで一度に開く");
            Assert.That(run.OwnerOf(TestKit.Section("L1a")), Is.EqualTo(0));
            Assert.That(run.OwnerOf(TestKit.Section("B1")), Is.EqualTo(0));

            var sawPartial = false;
            for (var tick = 0; tick < 500; tick++)
            {
                Assert.That(run.AspectOf(signal), Is.EqualTo(Aspect.Stop), $"Tick {run.Tick}：解放の前は停止");
                Assert.That(run.BookingOf(1), Is.GreaterThanOrEqualTo(0));

                // 区分解放：行程の途中（A.W）は先に空いても、A1 が空くまで予約のまま。
                sawPartial |= run.OwnerOf(TestKit.Section("A.W")) < 0 && run.OwnerOf(a1) == 0;
                run.Step();
                TestKit.AssertInvariants(run);
                if (run.Events.Any(e => e.Kind == RailEventKind.Released && e.Value == a1)) { break; }
            }

            Assert.That(sawPartial, Is.True);
            Assert.That(run.Events.Any(e => e.Kind == RailEventKind.RouteSet && e.Value == route && e.FromBooking && e.Train == 1), Is.True,
                "解放と同じ Tick に予約の行程が開通する");
            Assert.That(run.AspectOf(signal), Is.EqualTo(Aspect.Proceed), "同じ Tick の終わりに信号は進行");
            Assert.That(run.BookingOf(1), Is.EqualTo(-1));
            Assert.That(run.OwnerOf(a1), Is.EqualTo(1));
        }

        [Test]
        public void ABookingIsNeverSetHalfwaySoTheTrainDoesNotStopOnTheSingleTrack()
        {
            // 列車 1 が B1・B2 の両方を持つ間、列車 2 の A1→B の行程は予約のまま、単線（L1）を取らない
            var first = TestKit.Train("1", Side.West, 0, Side.East, 2000, "0:5:5 1:40:1500 2:1600:1600 3:1700:1700");
            var run = new RailRun(TestKit.Config(first, TestKit.Eastbound("2", 1)), TestKit.Layout, 1);
            Assert.That(TestKit.Drive(run, TestKit.Plan((0, "W>-A1 A1E-L1E L1E-B1"), (1, "W>-A2")), 3000,
                r => r.TrainAt(0).AtStop && r.TrainAt(0).NextStation == 1 && r.TrainAt(1).AtStop), Is.True);
            Assert.That(run.Dispatch(0, Itinerary("B1E", "C1")).Result, Is.EqualTo(RouteResult.Set));
            Assert.That(run.Cancel(0), Is.EqualTo(CancelResult.Route), "まだ入っていない行程は全て取り消せる");
            Assert.That(run.OwnerOf(TestKit.Section("L2a")), Is.EqualTo(-1));
            Assert.That(run.OwnerOf(TestKit.Section("C1")), Is.EqualTo(-1));

            // 列車 1 がいる B1 への行程は予約になる
            var answer = run.Dispatch(1, Itinerary("A2E", "B1"));
            Assert.That(answer.Result, Is.EqualTo(RouteResult.Booked));
            Assert.That(answer.Section, Is.EqualTo(TestKit.Section("B1")));
            for (var i = 0; i < 100; i++)
            {
                run.Step();
                Assert.That(run.OwnerOf(TestKit.Section("L1a")), Is.EqualTo(-1), "予約の間は単線を取らない");
            }
        }

        [Test]
        public void RushSetsWhatIsFreeAndBooksTheRest()
        {
            var first = TestKit.Train("1", Side.West, 0, Side.East, 2000, "0:5:5 1:40:1500 2:1600:1600 3:1700:1700");
            var run = new RailRun(TestKit.Config(first, TestKit.Eastbound("2", 1)), TestKit.Layout, 1);
            Assert.That(TestKit.Drive(run, TestKit.Plan((0, "W>-A1 A1E-L1E L1E-B1"), (1, "W>-A2")), 3000,
                r => r.TrainAt(0).AtStop && r.TrainAt(0).NextStation == 1 && r.TrainAt(1).AtStop), Is.True);
            var answer = run.Dispatch(1, Itinerary("A2E", "B1"), rush: true);
            Assert.That(answer.Result, Is.EqualTo(RouteResult.Advanced));
            Assert.That(run.OwnerOf(TestKit.Section("L1a")), Is.EqualTo(1), "空いている単線の中間まで先に開く");
            Assert.That(TestKit.SignalOf(run, 1), Is.EqualTo(TestKit.Signal("L1E")));
            Assert.That(run.BookingOf(1), Is.EqualTo(Itinerary("L1E", "B1")), "残りは中間の信号からの行程として予約");
        }

        [Test]
        public void SignalReturnsToStopWhenTheTrainEntersTheRoute()
        {
            var run = new RailRun(TestKit.Config(TestKit.Eastbound("1")), TestKit.Layout, 1);
            run.Step();
            var signal = TestKit.Signal("W>");
            Assert.That(run.AspectOf(signal), Is.EqualTo(Aspect.Stop));
            run.SetRoute(TestKit.Route("W>-A1"));
            Assert.That(run.AspectOf(signal), Is.EqualTo(Aspect.Proceed));
            run.Step();
            Assert.That(run.TrainAt(0).Body.Any(p => p.Section == TestKit.Section("A.W")), Is.True);
            Assert.That(run.AspectOf(signal), Is.EqualTo(Aspect.Stop), "先頭が最初のセクションに入ったら停止");
            Assert.That(run.Cancel(0), Is.EqualTo(CancelResult.Nothing), "入った進路は取り消せない");
        }

        [Test]
        public void ARouteEnteredAndPassedInOneTickLeavesTheSignal()
        {
            // 350 m/Tick（設定で許す速さ）なら、W>-A1 の最初のセクション A.W（100 m）に入って抜けるまでが 1 Tick で済む
            var config = TestKit.Config(TestKit.Eastbound("1"), TestKit.Eastbound("2", 1));
            config.TrainSpeed = 350_000;
            var run = new RailRun(config, TestKit.Layout, 1);
            run.Step();
            var signal = TestKit.Signal("W>");
            Assert.That(run.Approaching(signal), Is.EqualTo(0));
            Assert.That(run.SetRoute(TestKit.Route("W>-A1")).Result, Is.EqualTo(RouteResult.Set));
            run.Step();
            TestKit.AssertInvariants(run);
            Assert.That(run.Events.Any(e => e.Kind == RailEventKind.Released && e.Value == TestKit.Section("A.W")), Is.True, "A.W に入って同じ Tick に抜けた");
            Assert.That(run.AspectOf(signal), Is.EqualTo(Aspect.Stop), "通り抜けた進路は信号から外れる");
            Assert.That(run.RouteSetAt(signal), Is.EqualTo(-1));
            Assert.That(run.Cancel(0), Is.EqualTo(CancelResult.Nothing), "通り抜けた進路は取り消せない");

            run.Step();
            TestKit.AssertInvariants(run);
            Assert.That(run.Approaching(signal), Is.EqualTo(1), "後ろの列車が入線した");
            Assert.That(run.SetRoute(TestKit.Route("W>-A2")).Result, Is.EqualTo(RouteResult.Set), "同じ信号から次の進路を設定できる");
        }

        [Test]
        public void AnEnteredItineraryKeepsItsRestUntilTheNextStation()
        {
            var run = new RailRun(TestKit.Config(TestKit.Eastbound("1")), TestKit.Layout, 1);
            Assert.That(TestKit.Drive(run, TestKit.Plan((0, "W>-A1")), 200, r => r.TrainAt(0).AtStop), Is.True);
            Assert.That(run.Dispatch(0, Itinerary("A1E", "B1")).Result, Is.EqualTo(RouteResult.Set));
            for (var i = 0; i < 200 && run.RouteSetAt(TestKit.Signal("A1E")) >= 0; i++) { run.Step(); }
            Assert.That(run.RouteSetAt(TestKit.Signal("A1E")), Is.EqualTo(-1), "行程の最初の進路に入った");
            var middle = TestKit.Signal("L1E");
            Assert.That(run.RouteSetAt(middle), Is.EqualTo(TestKit.Route("L1E-B1")));

            Assert.That(run.Cancel(0), Is.EqualTo(CancelResult.Nothing), "入った行程の残り（単線の中間から先）は取り消せない");
            Assert.That(run.RouteSetAt(middle), Is.EqualTo(TestKit.Route("L1E-B1")));
            Assert.That(run.OwnerOf(TestKit.Section("B1")), Is.EqualTo(0));
            TestKit.AssertInvariants(run);

            // 次の駅から先に開いた、まだ入っていない行程は取り消せる
            Assert.That(run.Dispatch(0, Itinerary("B1E", "C1")).Result, Is.EqualTo(RouteResult.Set));
            Assert.That(run.Cancel(0), Is.EqualTo(CancelResult.Route));
            Assert.That(run.OwnerOf(TestKit.Section("C1")), Is.EqualTo(-1));
            Assert.That(run.RouteSetAt(middle), Is.EqualTo(TestKit.Route("L1E-B1")));
            Assert.That(run.OwnerOf(TestKit.Section("B1")), Is.EqualTo(0));
            TestKit.AssertInvariants(run);
        }

        [Test]
        public void BookingIsOnePerTrainReplacedAndCancelled()
        {
            var run = BookedBehindFirstTrain();
            var a2 = Itinerary("W>", "A2");
            Assert.That(run.Dispatch(1, a2).Result, Is.EqualTo(RouteResult.Set), "別の行き先が空いていれば開通し、予約は消える");
            Assert.That(run.BookingOf(1), Is.EqualTo(-1));
            Assert.That(run.Events.Any(e => e.Kind == RailEventKind.BookingCancelled && e.Train == 1), Is.True);

            Assert.That(run.Cancel(1), Is.EqualTo(CancelResult.Route));
            Assert.That(run.Dispatch(1, Itinerary("W>", "A1")).Result, Is.EqualTo(RouteResult.Booked));
            var hash = run.Hash();
            Assert.That(run.Dispatch(1, Itinerary("W>", "A1")).Result, Is.EqualTo(RouteResult.Booked), "同じ予約をもう一度");
            Assert.That(run.Cancel(1), Is.EqualTo(CancelResult.Booking));
            Assert.That(run.BookingOf(1), Is.EqualTo(-1));
            Assert.That(run.Hash(), Is.Not.EqualTo(hash));
            Assert.That(run.Cancel(1), Is.EqualTo(CancelResult.Nothing));
        }

        [Test]
        public void DispatchRefusesItinerariesNotAheadOfTheTrainWithoutChangingState()
        {
            var run = new RailRun(TestKit.Config(TestKit.Eastbound("1")), TestKit.Layout, 1);
            run.Step();
            var hash = run.Hash();
            Assert.That(run.Dispatch(0, Itinerary("E<", "D1")).Result, Is.EqualTo(RouteResult.NotAhead));
            Assert.That(run.Dispatch(0, Itinerary("A1E", "B1")).Result, Is.EqualTo(RouteResult.NotAhead));
            Assert.That(run.Dispatch(1, Itinerary("W>", "A1")).Result, Is.EqualTo(RouteResult.NotAhead), "いない列車");
            Assert.That(run.Dispatch(0, -1).Result, Is.EqualTo(RouteResult.UnknownItinerary));
            Assert.That(run.Dispatch(0, run.Layout.ItineraryCount).Result, Is.EqualTo(RouteResult.UnknownItinerary));
            Assert.That(run.SetRoute(-1).Result, Is.EqualTo(RouteResult.UnknownRoute));
            Assert.That(run.Cancel(-1), Is.EqualTo(CancelResult.UnknownTrain));
            Assert.That(run.Cancel(run.TrainCount), Is.EqualTo(CancelResult.UnknownTrain));
            Assert.That(run.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void ItinerariesRunFromEverySignalToTheNextPlatformOrExit()
        {
            var layout = TestKit.Layout;
            for (var s = 0; s < layout.SignalCount; s++)
            {
                var signal = layout.SignalAt(s);
                Assert.That(layout.ItinerariesFrom(s).Count > 0, Is.EqualTo(!signal.IsBoundary), signal.Name);
                foreach (var id in layout.ItinerariesFrom(s))
                {
                    var it = layout.ItineraryAt(id);
                    Assert.That(it.From, Is.EqualTo(s));
                    Assert.That(layout.RouteAt(it.Routes[0]).From, Is.EqualTo(s));
                    for (var i = 1; i < it.Routes.Count; i++)
                    {
                        Assert.That(layout.RouteAt(it.Routes[i]).From, Is.EqualTo(layout.RouteAt(it.Routes[i - 1]).To), "進路はつながる");
                        Assert.That(layout.SectionAt(layout.SignalAt(layout.RouteAt(it.Routes[i - 1]).To).Section).Kind, Is.EqualTo(SectionKind.Line), "途中は単線の中間の信号だけ");
                    }

                    var to = layout.SignalAt(it.To);
                    Assert.That(to.Section, Is.EqualTo(it.End));
                    Assert.That(it.IsExit, Is.EqualTo(to.IsBoundary));
                    Assert.That(it.IsExit || layout.SectionAt(it.End).Kind == SectionKind.Platform, Is.True);
                    Assert.That(layout.ItineraryTo(s, it.End), Is.EqualTo(id), "行き先で引ける");
                }
            }

            // 例：A1 の東の出口からは B の 2 本の番線、D の番線からは東の出口
            Assert.That(layout.ItinerariesFrom(TestKit.Signal("A1E")).Count, Is.EqualTo(2));
            Assert.That(layout.ItineraryAt(Itinerary("A1E", "B2")).Routes.Count, Is.EqualTo(2));
            Assert.That(layout.ItineraryAt(Itinerary("D1E", "EP")).IsExit, Is.True);
        }

        [Test]
        public void ReversingDropsTheRouteAheadAndWaitsAtTheOtherEnd()
        {
            var train = TestKit.Train("1", Side.West, 0, Side.West, 200, "0:10:10 1:100:150R");
            var run = new RailRun(TestKit.Config(train), TestKit.Layout, 1);
            var plan = TestKit.Plan((0, "W>-A1 A1E-L1E L1E-B1 B1E-L2E"));
            Assert.That(TestKit.Drive(run, plan, 2000, r => r.TrainAt(0).AtStop && r.TrainAt(0).NextStation == 1), Is.True);
            Assert.That(run.TrainAt(0).Heading, Is.EqualTo(Heading.West));
            Assert.That(run.OwnerOf(TestKit.Section("B.E")), Is.EqualTo(-1), "先に設定した東向きの進路は折り返しで外れる");
            Assert.That(run.AspectOf(TestKit.Signal("B1E")), Is.EqualTo(Aspect.Stop));
            Assert.That(TestKit.SignalOf(run, 0), Is.EqualTo(TestKit.Signal("B1W")));
            TestKit.AssertInvariants(run);

            Assert.That(TestKit.Drive(run, TestKit.Plan((0, "B1W-L1W L1W-A1 A1W-W<")), 3000, r => r.Status != RunStatus.Running), Is.True);
            Assert.That(run.Status, Is.EqualTo(RunStatus.Won));
            Assert.That(run.TrainAt(0).DepartTicks[1], Is.GreaterThanOrEqualTo(150));
        }
    }
}
