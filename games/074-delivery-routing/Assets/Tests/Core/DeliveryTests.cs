using System;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：未配送を配送済みにしない。案の形の不変条件と人の編集の規則も。</summary>
    public sealed class DeliveryTests
    {
        private static DeliveryRound TwoOrders()
        {
            var map = TestKit.Small();
            return TestKit.Round(map, TestKit.Open(map), "A-C0:3 B-C1:3", "A:10 B:10");
        }

        [Test]
        public void PickedUpButNotDeliveredIsNotCountedAndBlocksDeparture()
        {
            var round = TwoOrders();
            var plan = Plan.Empty(2).Append(0, Job.Pickup(0)).Append(0, Job.Deliver(0)).Append(1, Job.Pickup(1));
            var evaluation = RouteEvaluator.Evaluate(round, plan);
            Assert.That(evaluation.DeliveredCount, Is.EqualTo(1));
            Assert.That(evaluation.Issues.Single().Problem, Is.EqualTo(PlanProblem.NotDelivered));
            Assert.That(evaluation.Issues.Single().Order, Is.EqualTo(1));
            Assert.Throws<ArgumentException>(() => new Playback(round, plan, TestKit.Config()));
        }

        [Test]
        public void UnassignedOrderIsReported()
        {
            var round = TwoOrders();
            var evaluation = RouteEvaluator.Evaluate(round, Plan.Empty(2));
            Assert.That(evaluation.DeliveredCount, Is.Zero);
            Assert.That(string.Join(" ", evaluation.Issues.Select(i => $"{i.Problem}{i.Order}")), Is.EqualTo("Unassigned0 Unassigned1"));
        }

        [Test]
        public void MalformedPlansCannotBeBuilt()
        {
            Assert.Throws<ArgumentException>(() => Plan.Empty(1).Append(0, Job.Deliver(0)), "積む前に届ける");
            Assert.Throws<ArgumentException>(() => Plan.Empty(2).Append(0, Job.Pickup(0)).Append(1, Job.Deliver(0)), "2 台に分かれる");
            Assert.Throws<ArgumentException>(() => Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Pickup(0)), "2 回積む");
            Assert.Throws<ArgumentException>(
                () => Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Deliver(0)).Append(0, Job.Deliver(0)),
                "2 回届ける");
            Assert.Throws<ArgumentException>(() => RouteEvaluator.Evaluate(TwoOrders(), Plan.Empty(1)), "車両の数が違う");
            Assert.Throws<ArgumentException>(() => RouteEvaluator.Evaluate(TwoOrders(), Plan.Empty(2).Append(0, Job.Pickup(5))), "盤にない注文");
        }

        [Test]
        public void EditorAddsPickupThenDeliveryThenRefuses()
        {
            var round = TwoOrders();
            var plan = Plan.Empty(2);
            var first = PlanEditor.AddNext(round, plan, 0, 0);
            Assert.That(first.Accepted, Is.True);
            Assert.That(TestKit.Jobs(first.Plan, 0), Is.EqualTo("積0"));
            var second = PlanEditor.AddNext(round, first.Plan, 0, 0);
            Assert.That(TestKit.Jobs(second.Plan, 0), Is.EqualTo("積0 届0"));

            var third = PlanEditor.AddNext(round, second.Plan, 0, 0);
            Assert.That(third.Refusal, Is.EqualTo(EditRefusal.AlreadyPlanned));
            Assert.That(third.Plan, Is.SameAs(second.Plan));

            var other = PlanEditor.AddNext(round, second.Plan, 1, 0);
            Assert.That(other.Refusal, Is.EqualTo(EditRefusal.OtherVehicle));
            Assert.That(other.Plan, Is.SameAs(second.Plan));

            Assert.That(PlanEditor.AddNext(round, plan, 2, 0).Refusal, Is.EqualTo(EditRefusal.UnknownVehicle));
            Assert.That(PlanEditor.AddNext(round, plan, -1, 0).Refusal, Is.EqualTo(EditRefusal.UnknownVehicle));
            Assert.That(PlanEditor.AddNext(round, plan, 0, 2).Refusal, Is.EqualTo(EditRefusal.UnknownOrder));
            Assert.That(PlanEditor.AddNext(round, plan, 0, -1).Refusal, Is.EqualTo(EditRefusal.UnknownOrder));
        }

        [Test]
        public void RemovingPickupAlsoRemovesItsDelivery()
        {
            var round = TwoOrders();
            var plan = Plan.Empty(2).Append(0, Job.Pickup(0)).Append(0, Job.Pickup(1)).Append(0, Job.Deliver(0)).Append(0, Job.Deliver(1));
            var removed = PlanEditor.RemoveAt(plan, 0, 0);
            Assert.That(TestKit.Jobs(removed.Plan, 0), Is.EqualTo("積1 届1"));
            Assert.That(RouteEvaluator.Evaluate(round, removed.Plan).Issues.Single().Problem, Is.EqualTo(PlanProblem.Unassigned));

            var last = PlanEditor.RemoveLast(plan, 0);
            Assert.That(TestKit.Jobs(last.Plan, 0), Is.EqualTo("積0 積1 届0"));
            Assert.That(RouteEvaluator.Evaluate(round, last.Plan).Issues.Single().Problem, Is.EqualTo(PlanProblem.NotDelivered), "届けるを外すと未配送に戻る");

            Assert.That(PlanEditor.RemoveLast(plan, 1).Refusal, Is.EqualTo(EditRefusal.NoSuchJob), "空の列");
            Assert.That(PlanEditor.RemoveAt(plan, 0, 4).Refusal, Is.EqualTo(EditRefusal.NoSuchJob));
            Assert.That(PlanEditor.RemoveAt(plan, 3, 0).Refusal, Is.EqualTo(EditRefusal.UnknownVehicle));
        }

        [Test]
        public void PlaybackMarksDeliveredOnlyFromTheArrivalTick()
        {
            var config = TestKit.Config();
            var round = TestKit.Standard(3);
            var plan = Optimizer.Run(round, 0).Optimized;
            var playback = new Playback(round, plan, config);
            var previous = 0;
            while (true)
            {
                foreach (var order in round.Orders)
                {
                    var delivered = playback.Tick >= playback.DeliverTick(order.Id);
                    Assert.That(playback.IsDelivered(order.Id), Is.EqualTo(delivered), $"注文 {order.Id} Tick {playback.Tick}");
                    Assert.That(playback.PickupTick(order.Id), Is.LessThan(playback.DeliverTick(order.Id)));
                }

                Assert.That(playback.DeliveredCount, Is.GreaterThanOrEqualTo(previous), "配達済みは減らない");
                previous = playback.DeliveredCount;
                if (!playback.Step()) { break; }
            }

            Assert.That(playback.DeliveredCount, Is.EqualTo(round.Orders.Count));
            var end = playback.Tick;
            Assert.That(playback.Step(), Is.False, "終わった後の Step は何もしない");
            Assert.That(playback.Tick, Is.EqualTo(end));
        }

        [Test]
        public void LoadingAtTheHomeDepotHappensAtTickZeroBeforeTheFirstLeg()
        {
            // 再生の取り決め：出発地の倉庫で積む作業は Tick 0（再生を作った時点）で済み、その停車の間（DwellTicks）は倉庫に止まって、最初の区間はその後に始まる。
            // Tick 0 の積み込みは Tick の差分では見えない（集荷の合図を足すなら、作った時点の状態も数える）。
            var config = TestKit.Config();
            var map = TestKit.Small();
            var round = TestKit.Round(map, TestKit.Open(map), "A-C0:3 B-C1:3", "A:10");
            var home = Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Deliver(0)).Append(0, Job.Pickup(1)).Append(0, Job.Deliver(1));
            var playback = new Playback(round, home, config);
            Assert.That(playback.Tick, Is.Zero);
            Assert.That(playback.PickupTick(0), Is.Zero);
            Assert.That(playback.IsLoaded(0), Is.True, "作った時点で積んでいる");
            Assert.That(playback.Load(0), Is.EqualTo(3));
            var at = playback.Locate(0);
            Assert.That(at.From, Is.EqualTo(map.NodeOfSite(round.Vehicles[0].Home)));
            Assert.That(at.To, Is.EqualTo(at.From), "止まっている");
            Assert.That(playback.Legs(0)[0].StartTick, Is.EqualTo(config.DwellTicks), "最初の区間は停車の後");
            Assert.That(playback.PickupTick(1), Is.GreaterThan(0), "別の倉庫の積み込みは着いた Tick");

            // 最初の作業が別の倉庫なら、Tick 0 に走り出し、着いた Tick に積む
            var other = TestKit.Round(map, TestKit.Open(map), "B-C1:3", "A:10");
            var away = Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Deliver(0));
            var second = new Playback(other, away, config);
            Assert.That(second.Legs(0)[0].StartTick, Is.Zero);
            Assert.That(second.PickupTick(0), Is.EqualTo(second.Legs(0)[0].ArriveTick));
            Assert.That(second.IsLoaded(0), Is.False);
            Assert.That(second.Load(0), Is.Zero);
        }

        [Test]
        public void DeliveryTickBoundary()
        {
            var config = TestKit.Config();
            var round = TestKit.Standard(4);
            var plan = Optimizer.Run(round, 0).Optimized;
            var playback = new Playback(round, plan, config);
            var target = playback.DeliverTick(0);
            while (playback.Tick < target - 1) { playback.Step(); }
            Assert.That(playback.IsDelivered(0), Is.False, "着く 1 Tick 前");
            Assert.That(playback.IsLoaded(0), Is.True);
            playback.Step();
            Assert.That(playback.IsDelivered(0), Is.True, "着いた Tick");
            Assert.That(playback.IsLoaded(0), Is.False);
        }
    }
}
