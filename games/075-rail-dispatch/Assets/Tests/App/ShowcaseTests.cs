using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>撮影の台本の場面（競合の拒否 → Shift の待ち → 解放で開く、発たせ忘れからの立ち往生）が製品の設定で作れることを Flow で確かめる。</summary>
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

        private static void Click(DispatchFlow flow, int signal, bool queue = false)
        {
            flow.Enqueue(Intent.Pick(PickTarget.Signal, signal, flow.PickVersion, double.NaN, queue));
            flow.Advance(double.NaN);
        }

        private static CommandRecord Last(DispatchFlow flow) => flow.Find(flow.Executed)!.Value;

        [Test]
        public void AConflictIsRefusedQueuedAndOpensOnReleaseWhileThePilotStillWins()
        {
            var flow = Started();
            var pilot = new Dispatcher(flow);
            var queuedAt = -1;
            var opened = -1;
            for (var frame = 0; frame < 5000 && flow.Screen == FlowScreen.Running; frame++)
            {
                var sent = pilot.Sent;
                pilot.Step();
                flow.Advance(double.NaN);
                var run = flow.Run!;
                if (queuedAt < 0 && pilot.Sent == sent && pilot.Sent == pilot.Verified && run.Tick >= Showcase.ConflictFrom)
                {
                    var route = Showcase.BlockedRoute(run, Showcase.ConflictTrain);
                    if (route >= 0)
                    {
                        var r = flow.Layout.RouteAt(route);
                        if (flow.SelectedSignal != r.From) { Click(flow, r.From); }
                        Click(flow, r.To);
                        Assert.That(Last(flow).Answer.Result is RouteResult.Occupied or RouteResult.Reserved or RouteResult.OpposingDirection, Is.True, Last(flow).ToString());
                        TestContext.WriteLine($"Tick {run.Tick} {r.Name} {Last(flow)}");
                        if (flow.SelectedSignal != r.From) { Click(flow, r.From); }
                        Click(flow, r.To, queue: true);
                        Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Queued));
                        queuedAt = r.From;
                    }
                }

                if (queuedAt >= 0 && opened < 0 && run.RouteSetAt(queuedAt) >= 0)
                {
                    opened = run.Tick;
                    TestContext.WriteLine($"開いた Tick {run.Tick}");
                }

                flow.StepTick();
            }

            pilot.Finish();
            Assert.That(queuedAt, Is.GreaterThanOrEqualTo(0), "競合の場面がない");
            Assert.That(opened, Is.GreaterThanOrEqualTo(0), "待ちが開かない");
            Assert.That(flow.Run!.Status, Is.EqualTo(RunStatus.Won));
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            TestContext.WriteLine($"遅れ {Grade.Of(flow.Run).TotalDelay}");
        }

        [Test]
        public void ForgettingTheTrainsAtTheTerminalAndSendingTheThirdIntoTheSingleTrackIsADeadlock()
        {
            var flow = Started();
            var pilot = new Dispatcher(flow, Showcase.Forget(Showcase.ForgetStation));
            var sentInto = -1;
            for (var frame = 0; frame < 5000 && flow.Screen == FlowScreen.Running; frame++)
            {
                var sent = pilot.Sent;
                pilot.Step();
                flow.Advance(double.NaN);
                var run = flow.Run!;
                if (sentInto < 0 && pilot.Sent == sent && pilot.Sent == pilot.Verified)
                {
                    var route = Showcase.CarelessRoute(run);
                    if (route >= 0)
                    {
                        var r = flow.Layout.RouteAt(route);
                        if (flow.SelectedSignal != r.From) { Click(flow, r.From); }
                        Click(flow, r.To);
                        Assert.That(Last(flow).Answer.Result, Is.EqualTo(RouteResult.Set));
                        TestContext.WriteLine($"Tick {run.Tick} {r.Name}");
                        sentInto = route;
                    }
                }

                flow.StepTick();
            }

            pilot.Finish();
            Assert.That(sentInto, Is.GreaterThanOrEqualTo(0), "単線へ送る場面がない");
            Assert.That(flow.Run!.Status, Is.EqualTo(RunStatus.Deadlock));
            Assert.That(flow.Run.StuckTrains.OrderBy(t => t), Is.EqualTo(_allTrains));
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            TestContext.WriteLine($"立ち往生 Tick {flow.Run.Tick}");
        }
    }
}
