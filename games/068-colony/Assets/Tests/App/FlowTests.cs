using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static ColonyFlow Playing(int seed = 1)
        {
            var flow = new ColonyFlow(new ColonyConfig(), 7);
            flow.StartNew(seed);
            return flow;
        }

        private static int Cell(ColonyFlow flow, int x, int y) => flow.Rules.Map.CellOf(x, y);

        /// <summary>60fps のフレームで <paramref name="from"/> から <paramref name="to"/> 秒まで進める（1 フレームの刻みには上限がある）。</summary>
        private static void Frames(ColonyFlow flow, double from, double to)
        {
            for (var i = 1; from + (i / 60.0) <= to + 1e-9; i++) { flow.Advance(from + (i / 60.0)); }
        }

        private static void Drag(ColonyFlow flow, int from, int to, PointerButton button = PointerButton.Left)
        {
            flow.Enqueue(Intent.DragBegin(from, button, flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(to, button, flow.PickVersion));
            flow.FlushIntents();
        }

        [Test]
        public void TitleStartsMatchStopped()
        {
            var flow = new ColonyFlow(new ColonyConfig(), 7);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            Assert.That(flow.Seed, Is.EqualTo(ColonyFlow.SeedFor(7, 1)));

            // 止めている間は Core が進まない
            flow.Advance(0);
            flow.Advance(5);
            Assert.That(flow.Run!.Tick, Is.EqualTo(0));
        }

        [Test]
        public void HowToReturnsToTitle()
        {
            var flow = new ColonyFlow(new ColonyConfig(), 7);
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void SpeedControlsTicks()
        {
            var flow = Playing();
            flow.Advance(0);
            flow.Enqueue(Intent.Press(InputKey.Stop, 0));
            Frames(flow, 0, 1);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Normal));
            Assert.That(flow.Run!.Tick, Is.EqualTo(30));

            flow.Enqueue(Intent.Press(InputKey.Fast, 1));
            Frames(flow, 1, 2);
            Assert.That(flow.Run.Tick, Is.EqualTo(30 + 90));

            // Space で止めて、もう一度で直前の速さに戻る
            flow.Enqueue(Intent.Press(InputKey.Stop, 2));
            Frames(flow, 2, 3);
            Assert.That(flow.Run.Tick, Is.EqualTo(120));
            flow.Enqueue(Intent.Press(InputKey.Stop, 3));
            flow.FlushIntents();
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Fast));
        }

        [Test]
        public void InputTakesEffectAtItsTime()
        {
            // 同じ操作を 1 フレームで届けても、細かいフレームで届けても同じ Tick に効く（022）
            ColonyFlow Run(double frame)
            {
                var flow = Playing();
                flow.Advance(0);
                var presses = new[] { 0.1, 0.15 };
                var next = 0;
                for (var i = 1; i * frame <= 0.2 + 1e-9; i++)
                {
                    var t = i * frame;

                    // そのフレームの間に起きた押下を、起きた時刻付きで届ける
                    while (next < presses.Length && presses[next] <= t) { flow.Enqueue(Intent.Press(InputKey.Stop, presses[next++])); }
                    flow.Advance(t);
                }

                return flow;
            }

            var coarse = Run(0.2);
            var fine = Run(1.0 / 120);
            Assert.That(coarse.Run!.Tick, Is.EqualTo(fine.Run!.Tick));
            Assert.That(coarse.Run.Tick, Is.EqualTo(1));
        }

        [Test]
        public void PauseMenuStopsClock()
        {
            var flow = Playing();
            flow.Advance(0);
            flow.Enqueue(Intent.Press(InputKey.Normal, 0));
            Frames(flow, 0, 1);
            var tick = flow.Run!.Tick;
            flow.Enqueue(Intent.Press(InputKey.Cancel, 1));
            flow.Advance(10);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Run.Tick, Is.EqualTo(tick));

            // 再開した時刻から数え直す（止まっていた 9 秒は進めない）
            flow.Enqueue(Intent.Press(InputKey.Cancel, 10));
            flow.Advance(10);
            Frames(flow, 10, 11);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Run.Tick, Is.EqualTo(tick + 30));
        }

        [Test]
        public void FocusLossPausesAndDropsInput()
        {
            var flow = Playing();
            flow.Advance(0);
            flow.Enqueue(Intent.DragBegin(Cell(flow, 14, 11), PointerButton.Left, flow.PickVersion, 0));
            flow.OnFocusChanged(false, 0.5);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Advance(1);
            Assert.That(flow.DragCell, Is.EqualTo(-1));

            // 失っている間の入力は捨てる
            flow.Enqueue(Intent.Press(InputKey.Cancel, 1.5));
            flow.Advance(1.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));

            // 戻った直後のクリックは捨てる（手で再開する）
            flow.OnFocusChanged(true, 2);
            Assert.That(flow.AcceptsPointerAt(2.05), Is.False);
            Assert.That(flow.AcceptsPointerAt(2.5), Is.True);
            flow.Enqueue(Intent.Pick(PickTarget.Menu, ColonyFlow.PauseResume, flow.PickVersion, 2.05));
            flow.Advance(2.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Enqueue(Intent.Pick(PickTarget.Menu, ColonyFlow.PauseResume, flow.PickVersion, 2.5));
            flow.Advance(2.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [Test]
        public void DragPlacesRectangleWithTool()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Tool4));
            flow.Enqueue(Intent.DragBegin(Cell(flow, 14, 11), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();

            // ドラッグ中のプレビューは状態を変えない
            var preview = flow.Preview(Cell(flow, 16, 13));
            Assert.That(preview!.Value.Command, Is.EqualTo(ColonyCommand.Place(StructureKind.Stockpile, Cell(flow, 14, 11), Cell(flow, 16, 13))));
            Assert.That(preview.Value.Outcome.Accepted, Is.True);
            Assert.That(flow.Run!.StructureAt(Cell(flow, 15, 12)), Is.EqualTo(StructureKind.None));

            flow.Enqueue(Intent.DragEnd(Cell(flow, 16, 13), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(1));
            Assert.That(flow.Run.StructureAt(Cell(flow, 15, 12)), Is.EqualTo(StructureKind.Stockpile));
            Assert.That(flow.Cues.Order, Is.EqualTo(1));
        }

        [Test]
        public void RightDragCancels()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Tool4));
            Drag(flow, Cell(flow, 14, 11), Cell(flow, 16, 13));
            Drag(flow, Cell(flow, 15, 12), Cell(flow, 15, 12), PointerButton.Right);
            Assert.That(flow.Executed, Is.EqualTo(2));
            Assert.That(flow.Log[1].Command.Kind, Is.EqualTo(CommandKind.Cancel));
            Assert.That(flow.Run!.StructureAt(Cell(flow, 15, 12)), Is.EqualTo(StructureKind.None));
            Assert.That(flow.Run.StructureAt(Cell(flow, 14, 11)), Is.EqualTo(StructureKind.Stockpile));
            Assert.That(flow.Cues.Cancel, Is.EqualTo(1));
        }

        [Test]
        public void DragIsOwnedByFirstButton()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Tool4));
            flow.Enqueue(Intent.DragBegin(Cell(flow, 14, 11), PointerButton.Left, flow.PickVersion));
            flow.Enqueue(Intent.DragBegin(Cell(flow, 14, 11), PointerButton.Right, flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(Cell(flow, 14, 11), PointerButton.Right, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(0));
            Assert.That(flow.DragButton, Is.EqualTo(PointerButton.Left));
            flow.Enqueue(Intent.DragEnd(Cell(flow, 15, 11), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Log[0].Command.Kind, Is.EqualTo(CommandKind.Place));
        }

        [Test]
        public void ToolChangeDuringDragKeepsDragTool()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Tool4));
            flow.Enqueue(Intent.DragBegin(Cell(flow, 14, 11), PointerButton.Left, flow.PickVersion));
            flow.Enqueue(Intent.Press(InputKey.Tool1));
            flow.Enqueue(Intent.DragEnd(Cell(flow, 14, 11), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Log[0].Command.Structure, Is.EqualTo(StructureKind.Stockpile));
            Assert.That(flow.Tool, Is.EqualTo(ToolKind.Bed));
        }

        [Test]
        public void EscapeCancelsDragBeforePausing()
        {
            var flow = Playing();
            flow.Enqueue(Intent.DragBegin(Cell(flow, 14, 11), PointerButton.Left, flow.PickVersion));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.DragCell, Is.EqualTo(-1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.Enqueue(Intent.DragEnd(Cell(flow, 14, 11), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(0));
        }

        [Test]
        public void RejectedOrderGivesReason()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.Tool5));
            Drag(flow, Cell(flow, 20, 12), Cell(flow, 20, 12));
            Assert.That(flow.LastOutcome.Accepted, Is.False);
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            Assert.That(flow.Notice, Is.EqualTo(Texts.RejectText(Reject.NotSoil)));
            Assert.That(flow.NoticeIsWarning, Is.True);
        }

        [Test]
        public void StaleDragFromOtherScreenIsIgnored()
        {
            var flow = Playing();
            var old = flow.PickVersion;
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.Enqueue(Intent.DragBegin(Cell(flow, 14, 11), PointerButton.Left, old));
            flow.Enqueue(Intent.DragEnd(Cell(flow, 14, 11), PointerButton.Left, old));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(0));
        }

        [Test]
        public void PriorityClickCyclesFromShownValue()
        {
            var flow = Playing();
            var c = flow.Run!.ColonistAt(1);
            var before = c.PriorityOf(JobKind.Haul);
            flow.Enqueue(Intent.PickPriority(1, JobKind.Haul, before, PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(c.PriorityOf(JobKind.Haul), Is.EqualTo((before + 1) % 5));

            // 同じフレームの 2 回押し：描いていた値（before）からの変更は当てない（063）
            flow.Enqueue(Intent.PickPriority(1, JobKind.Haul, before, PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(c.PriorityOf(JobKind.Haul), Is.EqualTo((before + 1) % 5));
            Assert.That(flow.Executed, Is.EqualTo(1));

            // 右クリックは 1 つ戻す
            flow.Enqueue(Intent.PickPriority(1, JobKind.Haul, (before + 1) % 5, PointerButton.Right, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(c.PriorityOf(JobKind.Haul), Is.EqualTo(before));
        }

        [Test]
        public void PriorityWrapsBetweenOffAndFour()
        {
            var flow = Playing();
            var c = flow.Run!.ColonistAt(0);
            for (var i = 0; i < 5; i++)
            {
                var shown = c.PriorityOf(JobKind.Cook);
                flow.Enqueue(Intent.PickPriority(0, JobKind.Cook, shown, PointerButton.Left, flow.PickVersion));
                flow.FlushIntents();
                Assert.That(c.PriorityOf(JobKind.Cook), Is.EqualTo((shown + 1) % 5));
            }

            Assert.That(ColonyFlow.PriorityText(0), Is.EqualTo("しない"));
        }

        [Test]
        public void SelectColonistByKeyAndPick()
        {
            var flow = Playing();
            flow.Enqueue(Intent.Press(InputKey.NextColonist));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo(1));
            flow.Enqueue(Intent.Pick(PickTarget.Colonist, 0, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo(0));
            flow.Enqueue(Intent.Pick(PickTarget.Colonist, 3, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.EqualTo(0));
        }

        [Test]
        public void ResultThenReplayUsesNewSeed()
        {
            var flow = Playing();
            var first = flow.Seed;
            while (flow.Screen == FlowScreen.Playing) { flow.StepTicks(1000); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Run!.Result, Is.EqualTo(ColonyOutcome.Lost));
            Assert.That(flow.Cues.Lose, Is.EqualTo(1));
            Assert.That(flow.Cues.Collapsed, Is.EqualTo(ColonyConfig.ColonistCount));

            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Serial, Is.EqualTo(2));
            Assert.That(flow.Seed, Is.Not.EqualTo(first));
            Assert.That(flow.Run!.Tick, Is.EqualTo(0));
        }

        [Test]
        public void EventsBecomeCuesAndNotices()
        {
            var flow = Playing();
            flow.StepTicks(flow.Rules.DayTicks + 1);
            Assert.That(flow.Cues.Dawn, Is.EqualTo(1));
            Assert.That(flow.Notice, Does.StartWith("2 日目"));
        }
    }
}
