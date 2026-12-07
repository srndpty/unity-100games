using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private const int Seed = 4242;

        [Test]
        public void TitleStartsAPlanningRoundWithTheComparisonReady()
        {
            var flow = new RoutingFlow(new RoutingConfig(), Seed);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Planning));
            Assert.That(flow.Seed, Is.EqualTo(Seed));
            Assert.That(flow.Plan.VehicleCount, Is.EqualTo(flow.Round!.Vehicles.Count));
            Assert.That(flow.Evaluation!.IsComplete, Is.False);
            Assert.That(flow.TotalOf(ShownPlan.Exact), Is.LessThanOrEqualTo(flow.TotalOf(ShownPlan.Optimized)));
            Assert.That(flow.TotalOf(ShownPlan.Optimized), Is.LessThanOrEqualTo(flow.TotalOf(ShownPlan.Initial)));
            Assert.That(flow.TargetDistance, Is.EqualTo(Grade.Limit(flow.Exact!.Total, flow.StarPercent(3))));
        }

        [Test]
        public void ProductConfigIsPlayable()
        {
            Assert.That(Playability.Check(new RoutingConfig()), Is.Empty);
        }

        [Test]
        public void OrderClicksAddPickupThenDeliveryToTheSelectedVehicle()
        {
            var flow = Planning();
            Pick(flow, PickTarget.Vehicle, 1);
            Assert.That(flow.SelectedVehicle, Is.EqualTo(1));
            Pick(flow, PickTarget.Order, 0);
            Pick(flow, PickTarget.Order, 0);
            Assert.That(flow.Plan.Route(1).ToArray(), Is.EqualTo(new[] { Job.Pickup(0), Job.Deliver(0) }));
            Assert.That(flow.Log.Select(r => r.Command), Is.EqualTo(new[] { PlanCommand.Select(1), PlanCommand.Add(1, 0), PlanCommand.Add(1, 0) }));
            Assert.That(flow.Log.All(r => r.Accepted), Is.True);
        }

        [Test]
        public void RefusalsChangeNeitherThePlanNorTheHistory()
        {
            var flow = Planning();
            Pick(flow, PickTarget.Order, 0);
            var plan = flow.Plan;
            var cues = flow.Cues.Reject;

            Pick(flow, PickTarget.Vehicle, 1);
            Pick(flow, PickTarget.Order, 0);
            Assert.That(flow.Log[flow.Log.Count - 1].Refusal, Is.EqualTo(CommandRefusal.OtherVehicle));
            Press(flow, InputKey.Vehicle, 9);
            Assert.That(flow.Log[flow.Log.Count - 1].Refusal, Is.EqualTo(CommandRefusal.UnknownVehicle));
            Assert.That(flow.SelectedVehicle, Is.EqualTo(1));
            Press(flow, InputKey.RemoveLast);
            Assert.That(flow.Log[flow.Log.Count - 1].Refusal, Is.EqualTo(CommandRefusal.NoSuchJob));
            Press(flow, InputKey.Redo);
            Assert.That(flow.Log[flow.Log.Count - 1].Refusal, Is.EqualTo(CommandRefusal.NothingToRedo));

            // 不備が残る案の出発は理由付きで拒否し、計画に留まる。
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Log[flow.Log.Count - 1].Refusal, Is.EqualTo(CommandRefusal.NotComplete));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Planning));
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice, Is.EqualTo(Texts.Issue(flow.Round!, flow.Evaluation!.Issues[0])));

            Assert.That(flow.Plan, Is.SameAs(plan));
            Assert.That(flow.Cues.Reject, Is.EqualTo(cues + 5));
            Press(flow, InputKey.Undo);
            Assert.That(flow.Plan.JobCount(0), Is.EqualTo(0), "拒否は戻す履歴に積まない：1 回で最初の案に戻る");
            Press(flow, InputKey.Undo);
            Assert.That(flow.Log[flow.Log.Count - 1].Refusal, Is.EqualTo(CommandRefusal.NothingToUndo));
        }

        [Test]
        public void UndoRedoAndANewEditClearsRedo()
        {
            var flow = Planning();
            Pick(flow, PickTarget.Order, 0);
            Pick(flow, PickTarget.Order, 1);
            var two = flow.Plan;
            Press(flow, InputKey.Undo);
            Assert.That(flow.Plan.Route(0).ToArray(), Is.EqualTo(new[] { Job.Pickup(0) }));
            Press(flow, InputKey.Redo);
            Assert.That(flow.Plan, Is.SameAs(two));
            Press(flow, InputKey.Undo);
            Pick(flow, PickTarget.Order, 2);
            Assert.That(flow.CanRedo, Is.False);
            Assert.That(flow.Plan.Route(0).ToArray(), Is.EqualTo(new[] { Job.Pickup(0), Job.Pickup(2) }));
        }

        [Test]
        public void RemovingAPickupRemovesItsDeliveryToo()
        {
            var flow = Planning();
            Pick(flow, PickTarget.Order, 0);
            Pick(flow, PickTarget.Order, 1);
            Pick(flow, PickTarget.Order, 0);
            flow.Enqueue(Intent.PickJob(0, 0, flow.PickVersion));
            flow.Advance(0);
            Assert.That(flow.Plan.Route(0).ToArray(), Is.EqualTo(new[] { Job.Pickup(1) }));
            Assert.That(flow.Evaluation!.Issues.Any(i => i.Problem == PlanProblem.Unassigned && i.Order == 0), Is.True);
        }

        [Test]
        public void AClickPressedBeforeThePlanChangedIsDropped()
        {
            var flow = Planning();
            Pick(flow, PickTarget.Order, 0);
            Pick(flow, PickTarget.Order, 1);
            var stale = flow.PickVersion;

            // 一覧の 1 番目を外すクリックを 2 つためる：1 つ目で列がずれたので、2 つ目（同じ版で押した）は捨てる。
            flow.Enqueue(Intent.PickJob(0, 0, stale));
            flow.Enqueue(Intent.PickJob(0, 0, stale));
            flow.Advance(0);
            Assert.That(flow.Plan.Route(0).ToArray(), Is.EqualTo(new[] { Job.Pickup(1) }));
            Assert.That(flow.Executed, Is.EqualTo(3));
        }

        [Test]
        public void IntentsQueuedBehindADepartureAreDropped()
        {
            var flow = Planning();
            Complete(flow);
            Press(flow, InputKey.Undo);
            Press(flow, InputKey.Redo);
            flow.Enqueue(Intent.KeyPress(InputKey.Confirm));
            flow.Enqueue(Intent.KeyPress(InputKey.Undo));
            flow.Enqueue(Intent.KeyPress(InputKey.Back));
            flow.Advance(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playback), "出発の後の Undo と Esc は前の画面で押したもの");
            Assert.That(flow.Log[flow.Log.Count - 1].Command, Is.EqualTo(PlanCommand.Depart()));
        }

        [Test]
        public void FocusLossPausesAndClicksAroundTheReturnAreDropped()
        {
            var flow = Planning();
            flow.Enqueue(Intent.Pick(PickTarget.Order, 0, flow.PickVersion));
            flow.OnFocusChanged(false, 10);
            flow.Advance(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Executed, Is.EqualTo(0), "失った前にためた入力も捨てる");

            flow.OnFocusChanged(true, 11);
            Press(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Planning), "戻っても手で再開する");
            flow.Enqueue(Intent.Pick(PickTarget.Order, 0, flow.PickVersion, 11.1));
            flow.Advance(0);
            Assert.That(flow.Executed, Is.EqualTo(0), "戻した直後のクリックは捨てる");
            flow.Enqueue(Intent.Pick(PickTarget.Order, 0, flow.PickVersion, 12));
            flow.Advance(0);
            Assert.That(flow.Executed, Is.EqualTo(1));
        }

        [Test]
        public void PlaybackFollowsTheClockAndCanBeFastForwardedThenSkipped()
        {
            var flow = Planning();
            Complete(flow);
            Press(flow, InputKey.Confirm);
            var playback = flow.Playback!;

            // 0.1 秒を 10 回で 60 Tick（端数を数え損ねない、017）。1 フレームの上限 8 を超えない間隔で進める。
            for (var i = 0; i < 10; i++) { flow.Advance(0.1); }
            Assert.That(playback.Tick, Is.EqualTo(60));
            flow.Advance(1.0);
            Assert.That(playback.Tick, Is.EqualTo(68), "1 フレームは上限 8 Tick まで");

            // 一時停止の間は時計が止まる。
            Press(flow, InputKey.Back);
            flow.Advance(0.5);
            Assert.That(playback.Tick, Is.EqualTo(68));
            Press(flow, InputKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playback));

            Press(flow, InputKey.Skip);
            Assert.That(flow.FastForward, Is.True);
            flow.AdvanceTicks(1);
            Assert.That(playback.Tick, Is.EqualTo(72), "早送りは 1 Tick に 4 Tick");
            Press(flow, InputKey.Skip);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(playback.DeliveredCount, Is.EqualTo(flow.Round!.Orders.Count));
            Assert.That(flow.Cues.Deliver, Is.EqualTo(flow.Round.Orders.Count), "飛ばしても配達の合図は注文の数");
            Assert.That(flow.HumanGrade!.Value.Stars, Is.EqualTo(flow.GradeOf(ShownPlan.Human).Stars));
        }

        [Test]
        public void PlaybackDeliversNothingBeforeTheArrivalTick()
        {
            var flow = Planning();
            Complete(flow);
            Press(flow, InputKey.Confirm);
            var playback = flow.Playback!;
            var first = Enumerable.Range(0, flow.Round!.Orders.Count).Min(playback.DeliverTick);
            flow.AdvanceTicks(first - 1);
            Assert.That(playback.DeliveredCount, Is.EqualTo(0));
            Assert.That(flow.Cues.Deliver, Is.EqualTo(0));
            flow.AdvanceTicks(1);
            Assert.That(playback.DeliveredCount, Is.GreaterThan(0));
            Assert.That(flow.Cues.Deliver, Is.EqualTo(playback.DeliveredCount));
        }

        [Test]
        public void ResultMenuRetriesTheSameOrdersOrDrawsTheNext()
        {
            var flow = Planning();
            var fingerprint = flow.Round!.Fingerprint();
            Complete(flow);
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Skip);
            Press(flow, InputKey.Skip);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));

            Press(flow, InputKey.NextView);
            Assert.That(flow.Shown, Is.EqualTo(ShownPlan.Initial));
            Pick(flow, PickTarget.View, (int)ShownPlan.Exact);
            Assert.That(flow.Shown, Is.EqualTo(ShownPlan.Exact));

            Pick(flow, PickTarget.Menu, RoutingFlow.ResultRetry);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Planning));
            Assert.That(flow.Round!.Fingerprint(), Is.EqualTo(fingerprint));
            Assert.That(flow.Plan.JobCount(0) + flow.Plan.JobCount(1) + flow.Plan.JobCount(2), Is.EqualTo(0));
            Assert.That(flow.CanUndo, Is.False);
            Assert.That(flow.Serial, Is.EqualTo(2));

            Complete(flow);
            Press(flow, InputKey.Confirm);
            Press(flow, InputKey.Skip);
            Press(flow, InputKey.Skip);
            Press(flow, InputKey.Down);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Seed, Is.EqualTo(Seed + 1));
            Assert.That(flow.Round!.Fingerprint(), Is.Not.EqualTo(fingerprint));
        }

        [Test]
        public void TitleAfterPlayLooksLikeAFreshStart()
        {
            var flow = Planning();
            Pick(flow, PickTarget.Order, 0);
            Press(flow, InputKey.Back);
            Pick(flow, PickTarget.Menu, RoutingFlow.PauseTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Round, Is.Null);
            Assert.That(flow.Evaluation, Is.Null);
            Assert.That(flow.Notice, Is.Empty);
            Assert.That(flow.MenuCursor, Is.EqualTo(0));
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Seed, Is.EqualTo(Seed + 1), "タイトルから始め直すと次のシード");
        }

        [Test]
        public void DispatcherBuildsTheOptimizedPlanThroughClicks()
        {
            var flow = Planning();
            var pilot = new Dispatcher(flow);
            for (var frame = 0; frame < 5000 && flow.Screen != FlowScreen.Result; frame++)
            {
                pilot.Step();
                flow.Advance(1.0 / 60);
            }

            pilot.Finish();
            Assert.That(pilot.Failures, Is.Empty);
            Assert.That(pilot.Clean, Is.True);
            Assert.That(pilot.Sent, Is.EqualTo(flow.Executed), "送った意図は全て命令になった");
            Assert.That(flow.Plan.SameAs(flow.Optimization!.Optimized), Is.True);
        }

        [Test]
        public void DispatcherCountsAnIntentThatNeverLandedAsAFailure()
        {
            var flow = Planning();
            var pilot = new Dispatcher(flow);
            pilot.Step();
            flow.OnFocusChanged(false);
            flow.Advance(1.0 / 60);
            pilot.Step();
            pilot.Finish();
            Assert.That(pilot.Clean, Is.False);
            Assert.That(pilot.Failures.Single(), Does.EndWith("届かずに試合が終わった"));
            Assert.That(pilot.Sent, Is.EqualTo(pilot.Verified));
        }

        [Test]
        public void DispatcherCountsARefusedIntentAsAFailure()
        {
            var flow = Planning();
            var pilot = new Dispatcher(flow);
            pilot.Step();
            flow.Advance(0);

            // 操縦役が次に足す注文を、人が先に別の車両へ積んでおく。
            var goal = flow.Optimization!.Optimized;
            var vehicle = Enumerable.Range(0, goal.VehicleCount).First(v => goal.JobCount(v) > 0);
            var order = goal.JobAt(vehicle, 0).Order;
            var other = (vehicle + 1) % goal.VehicleCount;
            flow.Enqueue(Intent.Pick(PickTarget.Vehicle, other, flow.PickVersion));
            flow.Advance(0);
            flow.Enqueue(Intent.Pick(PickTarget.Order, order, flow.PickVersion));
            flow.Advance(0);
            flow.Enqueue(Intent.Pick(PickTarget.Vehicle, vehicle, flow.PickVersion));
            flow.Advance(0);

            pilot.Step();
            flow.Advance(0);
            pilot.Finish();
            Assert.That(pilot.Clean, Is.False);
            Assert.That(pilot.Failures.Single(), Does.Contain("拒否"));
        }

        [Test]
        public void SettingsOutOfRangeAreRejected()
        {
            Assert.Throws<System.ArgumentException>(() => new RoutingFlow(new RoutingConfig(), Seed, new FlowSettings { MaxTicksPerFrame = 0 }));
            Assert.Throws<System.ArgumentException>(() => new RoutingFlow(new RoutingConfig(), Seed, new FlowSettings { FocusGuardSeconds = double.NaN }));
            Assert.Throws<System.ArgumentException>(() => new RoutingFlow(new RoutingConfig(), Seed, new FlowSettings { FastForward = 1 }));
        }

        private static RoutingFlow Planning()
        {
            var flow = new RoutingFlow(new RoutingConfig(), Seed);
            Press(flow, InputKey.Confirm);
            return flow;
        }

        /// <summary>出発できる案（最適化後）を命令で組む。</summary>
        private static void Complete(RoutingFlow flow)
        {
            var goal = flow.Optimization!.Optimized;
            for (var v = 0; v < goal.VehicleCount; v++)
            {
                Pick(flow, PickTarget.Vehicle, v);
                foreach (var job in goal.Route(v)) { Pick(flow, PickTarget.Order, job.Order); }
            }

            Assert.That(flow.Evaluation!.IsComplete, Is.True);
        }

        private static void Press(RoutingFlow flow, InputKey key, int value = 0)
        {
            flow.Enqueue(Intent.KeyPress(key, value));
            flow.Advance(0);
        }

        private static void Pick(RoutingFlow flow, PickTarget target, int value)
        {
            flow.Enqueue(Intent.Pick(target, value, flow.PickVersion));
            flow.Advance(0);
        }
    }
}
