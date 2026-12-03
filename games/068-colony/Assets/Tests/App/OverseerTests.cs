using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class OverseerTests
    {
        /// <summary>操縦役に入力を出させ、決着まで進める（指示を出し終えて時間を動かしたら 1 Tick ずつ）。</summary>
        private static ColonyFlow Drive(Overseer overseer, int seed)
        {
            var flow = new ColonyFlow(new ColonyConfig(), 7);
            flow.StartNew(seed);
            var guard = 0;
            while (flow.Screen == FlowScreen.Playing)
            {
                overseer.Act(flow);
                flow.FlushIntents();
                if (flow.Speed != GameSpeed.Stopped) { flow.StepTicks(1); }
                Assert.That(++guard, Is.LessThan(100_000), "決着しない");
            }

            return flow;
        }

        [Test]
        public void StraightPlanThroughInputsMatchesCoreDirect()
        {
            const int seed = 3;
            var plan = Plans.Orders(ColonyRules.Default.Map, Plans.Plan.Straight);
            var overseer = new Overseer(plan);
            var flow = Drive(overseer, seed);

            Assert.That(overseer.Failures, Is.Empty);
            Assert.That(overseer.Succeeded, Is.True);
            Assert.That(overseer.Accepted, Is.EqualTo(plan.Count));
            Assert.That(flow.Run!.Result, Is.EqualTo(ColonyOutcome.Won));

            // 入力の経路を通しても、Core に直接出したのと同じ試合になる
            var direct = Playability.Simulate(flow.Rules, Plans.Plan.Straight, seed);
            Assert.That(flow.Run.StateHash(), Is.EqualTo(direct.Hash));
        }

        [Test]
        public void PriorityOrdersClickStepByStep()
        {
            var plan = new List<TimedOrder>
            {
                new(0, ColonyCommand.Priority(2, JobKind.Haul, 1)),
                new(50, ColonyCommand.Priority(0, JobKind.Build, 0)),
            };
            var overseer = new Overseer(plan);
            var flow = new ColonyFlow(new ColonyConfig(), 7);
            flow.StartNew(1);
            var start = flow.Run!.ColonistAt(2).PriorityOf(JobKind.Haul);
            for (var i = 0; i < 200 && !overseer.Finished; i++)
            {
                overseer.Act(flow);
                flow.FlushIntents();
                if (flow.Speed != GameSpeed.Stopped) { flow.StepTicks(1); }
            }

            Assert.That(overseer.Succeeded, Is.True, string.Join(" / ", overseer.Failures));
            Assert.That(flow.Run.ColonistAt(2).PriorityOf(JobKind.Haul), Is.EqualTo(1));
            Assert.That(flow.Run.ColonistAt(0).PriorityOf(JobKind.Build), Is.EqualTo(0));

            // 1 段ずつ：(start → 1) と (1 → 0) のクリックの数
            Assert.That(overseer.Accepted, Is.EqualTo(((1 - start + 5) % 5) + 4));
        }

        [Test]
        public void RejectedOrderIsCountedNotRetried()
        {
            var map = ColonyRules.Default.Map;
            var plan = new List<TimedOrder> { new(0, ColonyCommand.Place(StructureKind.Field, map.CellOf(20, 12), map.CellOf(20, 12))) };
            var overseer = new Overseer(plan);
            var flow = new ColonyFlow(new ColonyConfig(), 7);
            flow.StartNew(1);
            for (var i = 0; i < 20 && !overseer.Finished; i++)
            {
                overseer.Act(flow);
                flow.FlushIntents();
            }

            Assert.That(overseer.Finished, Is.True);
            Assert.That(overseer.Rejected, Is.EqualTo(1));
            Assert.That(overseer.Succeeded, Is.False);
            Assert.That(flow.Executed, Is.EqualTo(1));
        }

        [Test]
        public void LostInputIsResentAndCountsResetPerMatch()
        {
            var map = ColonyRules.Default.Map;
            var plan = new List<TimedOrder> { new(0, ColonyCommand.Place(StructureKind.Stockpile, map.CellOf(14, 11), map.CellOf(14, 11))) };
            var overseer = new Overseer(plan);
            var flow = new ColonyFlow(new ColonyConfig(), 7);
            flow.StartNew(1);

            // 1 回目の入力はフォーカスの喪失で捨てられる
            overseer.Act(flow);
            flow.OnFocusChanged(false);
            flow.OnFocusChanged(true);
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            for (var i = 0; i < 20 && !overseer.Finished; i++)
            {
                overseer.Act(flow);
                flow.FlushIntents();
            }

            Assert.That(overseer.Lost, Is.EqualTo(1));
            Assert.That(overseer.Succeeded, Is.True);

            // 次の試合では数え直す
            flow.StartNew(2);
            overseer.Act(flow);
            Assert.That(overseer.Lost, Is.EqualTo(0));
            Assert.That(overseer.Processed, Is.EqualTo(0));
        }

        [Test]
        public void ResumeFailureEndsTheOverseerAsFailed()
        {
            var map = ColonyRules.Default.Map;
            var plan = new List<TimedOrder>
            {
                new(0, ColonyCommand.Place(StructureKind.Stockpile, map.CellOf(14, 11), map.CellOf(14, 11))),
                new(100, ColonyCommand.Place(StructureKind.Stockpile, map.CellOf(15, 11), map.CellOf(15, 11))),
            };
            var overseer = new Overseer(plan);
            var flow = new ColonyFlow(new ColonyConfig(), 7);
            flow.StartNew(1);
            for (var i = 0; i < 20 && overseer.Processed == 0; i++)
            {
                overseer.Act(flow);
                if (overseer.Processed == 0) { flow.FlushIntents(); }
            }

            // Space が当たらない（Flow へ届けない）ので時間が動かない：Tick 100 の指示は永久に出せない
            for (var i = 0; i < 20 && !overseer.Finished; i++) { overseer.Act(flow); }

            Assert.That(overseer.Finished, Is.True, "再開の上限を超えたら打ち切って終える");
            Assert.That(overseer.Failed, Is.True);
            Assert.That(overseer.Succeeded, Is.False);
            Assert.That(overseer.Abandoned, Is.EqualTo(1));
            Assert.That(overseer.Failures, Has.Some.Contains("再開できない"));
        }

        [Test]
        public void MatchEndingWithOrdersLeftEndsTheOverseerAsFailed()
        {
            var map = ColonyRules.Default.Map;
            var late = ColonyRules.Default.TotalTicks + 10;
            var plan = new List<TimedOrder>
            {
                new(0, ColonyCommand.Place(StructureKind.Stockpile, map.CellOf(14, 11), map.CellOf(14, 11))),
                new(late, ColonyCommand.Place(StructureKind.Stockpile, map.CellOf(15, 11), map.CellOf(15, 11))),
            };
            var overseer = new Overseer(plan);
            var flow = Drive(overseer, 1);
            Assert.That(overseer.Finished, Is.False, "結果の画面へ移った直後はまだ気づいていない");

            overseer.Act(flow);
            Assert.That(overseer.Finished, Is.True);
            Assert.That(overseer.Failed, Is.True);
            Assert.That(overseer.Abandoned, Is.EqualTo(1));
            Assert.That(overseer.Failures, Has.Some.Contains("試合が終わった"));

            // 次の試合では数え直す
            flow.StartNew(2);
            overseer.Act(flow);
            Assert.That(overseer.Failed, Is.False);
            Assert.That(overseer.Abandoned, Is.EqualTo(0));
        }
    }
}
