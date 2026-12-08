using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>撮影の台本の場面（開けない行き先の予約 → 空いて一度に開通、発たせ忘れと急ぎからの立ち往生）が製品の設定で作れることを Flow で確かめる。</summary>
    public sealed class ShowcaseTests
    {
        /// <summary>撮影の運行のシード（撮影の台本と同じ）。</summary>
        public const int Seed = 7501;

        private static readonly int[] _allTrains = { 0, 1, 2 };

        private static DispatchFlow Started()
        {
            var flow = new DispatchFlow(new RailConfig(), new ClockConfig(), Seed);
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            flow.Advance(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Running));
            return flow;
        }

        private static void Click(DispatchFlow flow, PickTarget target, int value, bool rush = false)
        {
            flow.Enqueue(Intent.Pick(target, value, flow.PickVersion, double.NaN, rush));
            flow.Advance(double.NaN);
        }

        /// <summary>人と同じ 2 クリック（列車 → 行き先の印）。</summary>
        private static CommandRecord Order(DispatchFlow flow, int train, int itinerary, bool rush = false)
        {
            if (flow.SelectedTrain != train) { Click(flow, PickTarget.Train, train); }
            Click(flow, PickTarget.Destination, itinerary, rush);
            return flow.Find(flow.Executed)!.Value;
        }

        [Test]
        public void ABlockedDestinationIsBookedAndOpensAtOnceWhileThePilotStillWins()
        {
            var flow = Started();
            var pilot = new Dispatcher(flow);
            var booked = -1;
            var opened = -1;
            var middleStops = 0;
            for (var frame = 0; frame < 5000 && flow.Screen == FlowScreen.Running; frame++)
            {
                var sent = pilot.Sent;
                pilot.Step();
                flow.Advance(double.NaN);
                var run = flow.Run!;
                if (booked < 0 && pilot.Sent == sent && pilot.Sent == pilot.Verified && run.Tick >= Showcase.ConflictFrom)
                {
                    var itinerary = Showcase.BlockedItinerary(run, Showcase.ConflictTrain);
                    if (itinerary >= 0)
                    {
                        var record = Order(flow, Showcase.ConflictTrain, itinerary);
                        Assert.That(record.Answer.Result, Is.EqualTo(RouteResult.Booked), record.ToString());
                        Assert.That(run.BookingOf(Showcase.ConflictTrain), Is.EqualTo(itinerary));
                        TestContext.WriteLine($"Tick {run.Tick} {Texts.Destination(run.Layout, itinerary)} {record}");
                        booked = itinerary;
                    }
                }

                if (booked >= 0 && opened < 0 && run.BookingOf(Showcase.ConflictTrain) < 0)
                {
                    opened = run.Tick;
                    TestContext.WriteLine($"開いた Tick {run.Tick}");
                }

                // 予約の間、列車 1 は単線（Line）で止まらない。
                var head = run.TrainAt(Showcase.ConflictTrain).HeadSection;
                if (booked >= 0 && head >= 0 && run.Layout.SectionAt(head).Kind == SectionKind.Line && run.TrainAt(Showcase.ConflictTrain).AtStop) { middleStops++; }
                flow.StepTick();
            }

            pilot.Finish();
            Assert.That(booked, Is.GreaterThanOrEqualTo(0), "予約の場面がない");
            Assert.That(opened, Is.GreaterThanOrEqualTo(0), "予約が開かない");
            Assert.That(middleStops, Is.Zero);
            Assert.That(flow.Run!.Status, Is.EqualTo(RunStatus.Won));
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            TestContext.WriteLine($"遅れ {Grade.Of(flow.Run).TotalDelay}");
        }

        [Test]
        public void ForgettingTheTrainsAtTheTerminalAndRushingTheThirdIntoTheSingleTrackIsADeadlock()
        {
            var flow = Started();
            var pilot = new Dispatcher(flow, Showcase.Forget(Showcase.ForgetStation));
            var rushed = -1;
            for (var frame = 0; frame < 5000 && flow.Screen == FlowScreen.Running; frame++)
            {
                var sent = pilot.Sent;
                pilot.Step();
                flow.Advance(double.NaN);
                var run = flow.Run!;
                if (rushed < 0 && pilot.Sent == sent && pilot.Sent == pilot.Verified)
                {
                    var itinerary = Showcase.CarelessItinerary(run);
                    if (itinerary >= 0)
                    {
                        var record = Order(flow, Showcase.CarelessTrain, itinerary, rush: true);
                        Assert.That(record.Answer.Result, Is.EqualTo(RouteResult.Advanced), record.ToString());
                        Assert.That(record.Rush, Is.True);
                        TestContext.WriteLine($"Tick {run.Tick} {record}");
                        rushed = itinerary;
                    }
                }

                flow.StepTick();
            }

            pilot.Finish();
            Assert.That(rushed, Is.GreaterThanOrEqualTo(0), "急ぎで単線へ送る場面がない");
            Assert.That(flow.Run!.Status, Is.EqualTo(RunStatus.Deadlock));
            Assert.That(flow.Run.StuckTrains.OrderBy(t => t), Is.EqualTo(_allTrains));
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            TestContext.WriteLine($"立ち往生 Tick {flow.Run.Tick}");
        }

        [Test]
        public void WithoutRushTheForgetfulRunNeverDeadlocks()
        {
            // 急ぎを使わなければ、発たせ忘れても立ち往生にはならず、打ち切りで負けるだけ（予約は単線の途中で止めない）。
            var flow = Started();
            var pilot = new Dispatcher(flow, Showcase.Forget(Showcase.ForgetStation));
            for (var frame = 0; frame < 10000 && flow.Screen == FlowScreen.Running; frame++)
            {
                pilot.Step();
                flow.Advance(double.NaN);
                var run = flow.Run!;
                for (var t = 0; t < run.TrainCount; t++)
                {
                    if (Showcase.Forget(Showcase.ForgetStation)(run, t) && Orders.NeedsOrder(run, t) && run.BookingOf(t) < 0 && pilot.Sent == pilot.Verified)
                    {
                        // 操縦役が開けない行き先も、人なら予約する。
                        var blocked = Showcase.BlockedItinerary(run, t);
                        if (blocked >= 0) { Assert.That(Order(flow, t, blocked).Answer.Result, Is.EqualTo(RouteResult.Booked)); }
                    }
                }

                flow.StepTick();
            }

            pilot.Finish();
            Assert.That(flow.Run!.Status, Is.EqualTo(RunStatus.Timeout));
        }
    }
}
