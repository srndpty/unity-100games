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

            // 同じ試合の一時停止に留まっていても、列から消えた意図は次の Step で「捨てられた」と分かる（試合の後まで待たない）
            pilot.Step();
            Assert.That(pilot.Failures.Single(), Does.EndWith("届かず（当てる前に捨てられた）"));
            Assert.That(pilot.Sent, Is.EqualTo(pilot.Verified));
            pilot.Finish();
            Assert.That(pilot.Clean, Is.False);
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
        public void DispatcherRejectsADepartedPlanWithTheSameTotalButAnotherAssignment()
        {
            // 倉庫A の 2 台（容量・上限とも同じ）の列を入れ替えた案は、総距離が同じでも狙いの案ではない。
            RoutingFlow flow;
            Plan goal;
            var seed = 1;
            while (true)
            {
                flow = new RoutingFlow(new RoutingConfig(), seed);
                Press(flow, InputKey.Confirm);
                goal = flow.Optimization!.Optimized;
                if (goal.JobCount(0) > 0 && goal.JobCount(1) > 0) { break; }
                seed++;
            }

            var round = flow.Round!;
            Assert.That(round.Vehicles[0].Home, Is.EqualTo(round.Vehicles[1].Home));
            Assert.That(round.Vehicles[0].Capacity, Is.EqualTo(round.Vehicles[1].Capacity));
            Assert.That(round.Vehicles[0].Range, Is.EqualTo(round.Vehicles[1].Range));

            var pilot = new Dispatcher(flow);
            for (var frame = 0; frame < 5000 && !flow.Plan.SameAs(goal); frame++)
            {
                pilot.Step();
                flow.Advance(0);
            }

            // 出発の前に、人が 2 台の列を入れ替える
            foreach (var v in new[] { 0, 1 })
            {
                Pick(flow, PickTarget.Vehicle, v);
                while (flow.Plan.JobCount(v) > 0) { Press(flow, InputKey.RemoveLast); }
            }

            foreach (var v in new[] { 0, 1 })
            {
                Pick(flow, PickTarget.Vehicle, v);
                foreach (var job in goal.Route(1 - v)) { Pick(flow, PickTarget.Order, job.Order); }
            }

            Assert.That(flow.Evaluation!.IsComplete, Is.True);
            Assert.That(flow.Evaluation.TotalDistance, Is.EqualTo(flow.Optimization.OptimizedTotal), "総距離は同じ");
            Assert.That(flow.Plan.SameAs(goal), Is.False);

            for (var frame = 0; frame < 10 && flow.Screen == FlowScreen.Planning; frame++)
            {
                pilot.Step();
                flow.Advance(0);
            }

            pilot.Finish();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playback), "出発は受理される");
            Assert.That(pilot.Clean, Is.False);
            Assert.That(pilot.Failures.Single(), Does.Contain("出発した案が狙いと違う"));
        }

        [Test]
        public void DispatcherIsForOneRound()
        {
            var flow = Planning();
            var pilot = new Dispatcher(flow);
            pilot.Step();
            flow.Advance(0);
            pilot.Step();
            Assert.That(pilot.Failures, Is.Empty);

            // 同じ注文で組み直すと別の試合：操縦役は失敗に数えて止まり、新しい試合を組まない
            flow.StartRound(flow.Seed);
            flow.Advance(0);
            var executed = flow.Executed;
            pilot.Step();
            flow.Advance(0);
            pilot.Step();
            flow.Advance(0);
            Assert.That(flow.Executed, Is.EqualTo(executed));
            Assert.That(pilot.Failures.Any(f => f.Contains("1 試合専用")), Is.True);
            Assert.That(pilot.Clean, Is.False);
        }

        [Test]
        public void ChoosingAnotherVehicleDiscardsClicksAimedAtThePreviousOne()
        {
            // 画面に車両 0 が選ばれている間に押した注文の札・右クリックは、同じフレームで先に車両 1 を選ぶキーが当たっても当てない。
            var flow = Planning();
            Pick(flow, PickTarget.Order, 0);
            Assert.That(flow.Plan.JobCount(0), Is.EqualTo(1));
            var version = flow.PickVersion;
            flow.Enqueue(Intent.KeyPress(InputKey.Vehicle, 1));
            flow.Enqueue(Intent.Pick(PickTarget.Order, 1, version));
            flow.Advance(0);
            Assert.That(flow.SelectedVehicle, Is.EqualTo(1));
            Assert.That(flow.Plan.VehicleOf(1), Is.EqualTo(-1), "車両 1 に積まない");

            version = flow.PickVersion;
            flow.Enqueue(Intent.KeyPress(InputKey.Vehicle, 0));
            flow.Enqueue(Intent.Pick(PickTarget.RemoveLast, 0, version));
            flow.Advance(0);
            Assert.That(flow.SelectedVehicle, Is.EqualTo(0));
            Assert.That(flow.Plan.JobCount(0), Is.EqualTo(1), "車両 0 の末尾を外さない");

            // 同じ車両を選び直しても版は進まない（その後のクリックは当たる）
            version = flow.PickVersion;
            flow.Enqueue(Intent.KeyPress(InputKey.Vehicle, 0));
            flow.Enqueue(Intent.Pick(PickTarget.Order, 0, version));
            flow.Advance(0);
            Assert.That(flow.Plan.JobCount(0), Is.EqualTo(2));
        }

        [Test]
        public void ARoundThatCannotBeGeneratedKeepsTheCurrentScreenAndShowsTheReason()
        {
            // 走行距離の上限が短く、作れる盤と作れない盤があるシードを探す
            var config = new RoutingConfig { VehicleRanges = new[] { 200, 200, 200 } };
            int good = -1, bad = -1;
            for (var seed = 1; seed <= 200 && (good < 0 || bad < 0); seed++)
            {
                try
                {
                    RoundGenerator.Generate(config, StandardMap.Create(), seed);
                    if (good < 0) { good = seed; }
                }
                catch (System.InvalidOperationException)
                {
                    if (bad < 0) { bad = seed; }
                }
            }

            Assert.That(good, Is.GreaterThan(0));
            Assert.That(bad, Is.GreaterThan(0));

            // タイトルから始められなければタイトルに留まる
            var flow = new RoutingFlow(config, bad);
            Press(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Round, Is.Null);
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice, Does.StartWith("注文を用意できませんでした"));
            Assert.That(flow.StartError, Is.Not.Null);

            // 試合の途中で作れない盤に移ろうとしても、今の盤・最適化・厳密解をそのまま残す
            Assert.That(flow.StartRound(good), Is.True);
            var round = flow.Round;
            var optimization = flow.Optimization;
            var exact = flow.Exact;
            Assert.That(flow.StartRound(bad), Is.False);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Planning));
            Assert.That(flow.Round, Is.SameAs(round));
            Assert.That(flow.Optimization, Is.SameAs(optimization));
            Assert.That(flow.Exact, Is.SameAs(exact));
            Assert.That(flow.Seed, Is.EqualTo(good));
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
