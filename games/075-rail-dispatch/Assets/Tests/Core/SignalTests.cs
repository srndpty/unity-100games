using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：閉塞解放後に信号が更新（待ちの進路・区分解放）。取り消しと現示。</summary>
    public sealed class SignalTests
    {
        /// <summary>列車 1 は A1 で 60 秒まで止まり、列車 2 は西の境界で A1 への進路を待ちに積む。</summary>
        private static RailRun QueuedBehindFirstTrain()
        {
            var first = TestKit.Train("1", Side.West, 0, Side.East, 900, "0:10:60 1:600:600 2:700:700 3:800:800");
            var run = new RailRun(TestKit.Config(first, TestKit.Eastbound("2", 1)), TestKit.Layout, 1);
            Assert.That(TestKit.Drive(run, TestKit.Plan((0, "W>-A1")), 200, r => r.TrainAt(0).AtStop && TestKit.SignalOf(r, 1) == TestKit.Signal("W>")), Is.True);
            var answer = run.SetRoute(TestKit.Route("W>-A1"), queue: true);
            Assert.That(answer.Result, Is.EqualTo(RouteResult.Queued));
            Assert.That(answer.Train, Is.EqualTo(1));
            return run;
        }

        [Test]
        public void QueuedRouteIsSetAndSignalClearsOnTheTickTheBlockIsReleased()
        {
            var run = QueuedBehindFirstTrain();
            var signal = TestKit.Signal("W>");
            var route = TestKit.Route("W>-A1");
            var a1 = TestKit.Section("A1");
            Assert.That(run.SetRoute(TestKit.Route("A1E-L1E")).Result, Is.EqualTo(RouteResult.Set));

            var sawPartial = false;
            for (var tick = 0; tick < 500; tick++)
            {
                Assert.That(run.AspectOf(signal), Is.EqualTo(Aspect.Stop), $"Tick {run.Tick}：解放の前は停止");
                Assert.That(run.PendingAt(signal), Is.EqualTo(route));

                // 区分解放：進路の途中（A.W）は先に空いても、A1 が空くまで待ちのまま。
                sawPartial |= run.OwnerOf(TestKit.Section("A.W")) < 0 && run.OwnerOf(a1) == 0;
                run.Step();
                TestKit.AssertInvariants(run);
                if (run.Events.Any(e => e.Kind == RailEventKind.Released && e.Value == a1)) { break; }
            }

            Assert.That(sawPartial, Is.True);
            Assert.That(run.Events.Any(e => e.Kind == RailEventKind.RouteSet && e.Value == route && e.Queued && e.Train == 1), Is.True,
                "解放と同じ Tick に待ちの進路が設定される");
            Assert.That(run.AspectOf(signal), Is.EqualTo(Aspect.Proceed), "同じ Tick の終わりに信号は進行");
            Assert.That(run.PendingAt(signal), Is.EqualTo(-1));
            Assert.That(run.OwnerOf(a1), Is.EqualTo(1));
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
            Assert.That(run.Cancel(signal), Is.EqualTo(CancelResult.Nothing), "入った進路は取り消せない");
        }

        [Test]
        public void QueueIsOnePerSignalAndCanBeCancelled()
        {
            var run = QueuedBehindFirstTrain();
            var signal = TestKit.Signal("W>");
            var hash = run.Hash();
            Assert.That(run.SetRoute(TestKit.Route("W>-A1"), queue: true).Result, Is.EqualTo(RouteResult.AlreadyQueued), "待ちの二重積み");
            Assert.That(run.Hash(), Is.EqualTo(hash));

            Assert.That(run.Cancel(signal), Is.EqualTo(CancelResult.Queue));
            Assert.That(run.PendingAt(signal), Is.EqualTo(-1));
            Assert.That(run.Cancel(signal), Is.EqualTo(CancelResult.Nothing));
        }

        [Test]
        public void SettingAnotherRouteReplacesTheQueue()
        {
            var run = QueuedBehindFirstTrain();
            var signal = TestKit.Signal("W>");
            Assert.That(run.SetRoute(TestKit.Route("W>-A2")).Result, Is.EqualTo(RouteResult.Set));
            Assert.That(run.PendingAt(signal), Is.EqualTo(-1));
            Assert.That(run.Events.Any(e => e.Kind == RailEventKind.QueueCancelled), Is.True);
        }

        [Test]
        public void NoTrainApproachingCannotBeQueued()
        {
            var run = new RailRun(TestKit.Config(TestKit.Eastbound("1")), TestKit.Layout, 1);
            run.Step();
            Assert.That(run.SetRoute(TestKit.Route("E<-D1"), queue: true).Result, Is.EqualTo(RouteResult.NoTrainApproaching));
            Assert.That(run.SetRoute(TestKit.Route("A1E-L1E"), queue: true).Result, Is.EqualTo(RouteResult.NoTrainApproaching));
            Assert.That(run.PendingAt(TestKit.Signal("E<")), Is.EqualTo(-1));
            Assert.That(run.SetRoute(-1).Result, Is.EqualTo(RouteResult.UnknownRoute));
            Assert.That(run.SetRoute(run.Layout.RouteCount).Result, Is.EqualTo(RouteResult.UnknownRoute));
            Assert.That(run.Cancel(-1), Is.EqualTo(CancelResult.UnknownSignal));
            Assert.That(run.Cancel(run.Layout.SignalCount), Is.EqualTo(CancelResult.UnknownSignal));
        }

        [Test]
        public void CancellingASetRouteFreesItsSectionsButOnlyFromTheEnd()
        {
            var run = new RailRun(TestKit.Config(TestKit.Eastbound("1")), TestKit.Layout, 1);
            run.Step();
            Assert.That(run.SetRoute(TestKit.Route("W>-A1")).Result, Is.EqualTo(RouteResult.Set));
            Assert.That(run.SetRoute(TestKit.Route("A1E-L1E")).Result, Is.EqualTo(RouteResult.Set), "先の信号へ向かう列車には、続けて進路を設定できる");

            Assert.That(run.Cancel(TestKit.Signal("W>")), Is.EqualTo(CancelResult.NotLast));
            Assert.That(run.Cancel(TestKit.Signal("A1E")), Is.EqualTo(CancelResult.Route));
            Assert.That(run.OwnerOf(TestKit.Section("L1a")), Is.EqualTo(-1));
            Assert.That(run.OwnerOf(TestKit.Section("A.E")), Is.EqualTo(-1));
            Assert.That(run.Cancel(TestKit.Signal("W>")), Is.EqualTo(CancelResult.Route));
            Assert.That(run.OwnerOf(TestKit.Section("A1")), Is.EqualTo(-1));
            Assert.That(TestKit.SignalOf(run, 0), Is.EqualTo(TestKit.Signal("W>")), "列車は境界の出口で待つ");
            TestKit.AssertInvariants(run);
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
