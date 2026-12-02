using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ、ドラッグの解決、時刻付きの入力、一時停止とフォーカス。</summary>
    public sealed class FlowTests
    {
        private static FactoryCommand LastCommand(FactoryFlow flow) => flow.Log[flow.Log.Count - 1].Command;

        private static FactoryFlow Playing()
        {
            var flow = new FactoryFlow(new FactoryConfig());
            flow.StartNew();
            return flow;
        }

        private static int C(FactoryFlow flow, int x, int y) => flow.Rules.Map.CellOf(x, y);

        private static void Drag(FactoryFlow flow, int from, int to, PointerButton button = PointerButton.Left)
        {
            flow.Enqueue(Intent.DragBegin(from, button, flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(to, button, flow.PickVersion));
            flow.FlushIntents();
        }

        private static void Key(FactoryFlow flow, InputKey key)
        {
            flow.Enqueue(Intent.Press(key));
            flow.FlushIntents();
        }

        // ---- 画面の流れ ----

        [Test]
        public void TitleHowToPlayResultAgain()
        {
            var flow = new FactoryFlow(new FactoryConfig());
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "画面が変わったら同じ回の残りの入力は捨てる");
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped), "試合は止まった状態で始まる");
            var first = flow.Run!;

            // 何もしなければ時間切れで負け、結果から再プレイすると新しい試合
            for (var i = 0; i < 10_000 && flow.Screen == FlowScreen.Playing; i++) { flow.StepTicks(1); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(first.Result, Is.EqualTo(FactoryOutcome.TimeUp));
            Assert.That(flow.Cues.Lose, Is.EqualTo(1));
            var ticks = first.Ticks;
            flow.StepTicks(50);
            Assert.That(first.Ticks, Is.EqualTo(ticks), "結果の画面では進まない");
            Key(flow, InputKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Run, Is.Not.SameAs(first));
            Assert.That(flow.Run!.Ticks, Is.Zero);
            Assert.That(flow.Serial, Is.EqualTo(2));
        }

        [Test]
        public void ResultScreenIgnoresBuilding()
        {
            var flow = Playing();
            for (var i = 0; i < 10_000 && flow.Screen == FlowScreen.Playing; i++) { flow.StepTicks(1); }
            Drag(flow, C(flow, 6, 4), C(flow, 9, 4));
            Assert.That(flow.Executed, Is.Zero, "結果の画面では命令を送らない");
            Assert.That(flow.Run!.CountOf(BuildingKind.Belt), Is.Zero);
        }

        [Test]
        public void PauseMenuStopsTicksAndReturnsToTitle()
        {
            var flow = Playing();
            Key(flow, InputKey.Stop);
            flow.Step(20);
            Assert.That(flow.Run!.Ticks, Is.EqualTo(10), "1 倍は 2 刻みに 1 Tick");
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            flow.Step(100);
            Assert.That(flow.Run.Ticks, Is.EqualTo(10), "一時停止メニューでは進まない");
            Drag(flow, C(flow, 6, 4), C(flow, 9, 4));
            Assert.That(flow.Executed, Is.Zero, "一時停止メニューでは建設しない");
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "Esc で再開");
            Key(flow, InputKey.Cancel);
            flow.Enqueue(Intent.Press(InputKey.Down));
            flow.Enqueue(Intent.Press(InputKey.Confirm));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Run, Is.Null);
        }

        [Test]
        public void SpeedsAndStoppedTimeStillAcceptsBuilding()
        {
            var flow = Playing();
            flow.Step(200);
            Assert.That(flow.Run!.Ticks, Is.Zero, "止まっている間は Core は進まない");
            Drag(flow, C(flow, 6, 4), C(flow, 9, 4));
            Assert.That(flow.LastOutcome.Accepted, Is.True, "止めていても置ける");
            Key(flow, InputKey.Stop);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Normal));
            flow.Step(20);
            Assert.That(flow.Run.Ticks, Is.EqualTo(10));
            Key(flow, InputKey.Fast);
            flow.Step(20);
            Assert.That(flow.Run.Ticks, Is.EqualTo(40), "3 倍は 2 刻みに 3 Tick");
            Key(flow, InputKey.Stop);
            Key(flow, InputKey.Stop);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Fast), "止めて動かすと前の速さに戻る");
            flow.Enqueue(Intent.Pick(PickTarget.Speed, (int)GameSpeed.Normal, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Normal));
        }

        // ---- 道具とドラッグ ----

        [Test]
        public void ToolKeysRotateAndOverlay()
        {
            var flow = Playing();
            Key(flow, InputKey.Tool4);
            Assert.That(flow.Tool, Is.EqualTo(BuildingKind.Smelter));
            flow.Enqueue(Intent.Pick(PickTarget.Tool, (int)BuildingKind.Assembler, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Tool, Is.EqualTo(BuildingKind.Assembler));
            flow.Enqueue(Intent.Pick(PickTarget.Tool, 99, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Tool, Is.EqualTo(BuildingKind.Assembler), "範囲外の札は無視");
            Assert.That(flow.PlaceDir, Is.EqualTo(Dir.Right));
            Key(flow, InputKey.Rotate);
            Assert.That(flow.PlaceDir, Is.EqualTo(Dir.Down), "R は右回り");
            Key(flow, InputKey.Overlay);
            Assert.That(flow.Overlay, Is.True);
        }

        [Test]
        public void BeltDragIsLShapedByTheLongerAxis()
        {
            var flow = Playing();
            Drag(flow, C(flow, 2, 8), C(flow, 8, 9));
            Assert.That(LastCommand(flow), Is.EqualTo(FactoryCommand.PlaceBelts(C(flow, 2, 8), C(flow, 8, 9), true, Dir.Right)));
            Drag(flow, C(flow, 15, 2), C(flow, 16, 7));
            Assert.That(LastCommand(flow).HorizontalFirst, Is.False, "縦の差が大きければ縦が先");
            Assert.That(flow.Run!.BuildingAt(C(flow, 16, 2)), Is.Null);
            Assert.That(flow.Run.BuildingAt(C(flow, 15, 7))!.Dir, Is.EqualTo(Dir.Right), "角は次のマスへ向く");
            Assert.That(flow.Run.BuildingAt(C(flow, 16, 7))!.Dir, Is.EqualTo(Dir.Right));
            Assert.That(flow.Run.BuildingAt(C(flow, 15, 6))!.Dir, Is.EqualTo(Dir.Up));
        }

        [Test]
        public void MachineIsPlacedWhereReleasedWithThePressTimeToolAndDir()
        {
            var flow = Playing();
            Key(flow, InputKey.Tool5);
            flow.Enqueue(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, flow.PickVersion));
            flow.Enqueue(Intent.Press(InputKey.Tool1));
            flow.Enqueue(Intent.Press(InputKey.Rotate));
            flow.Enqueue(Intent.DragEnd(C(flow, 6, 5), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(LastCommand(flow), Is.EqualTo(FactoryCommand.Place(BuildingKind.Assembler, C(flow, 6, 5), Dir.Right)), "押した時点の道具と向き");
            Assert.That(flow.Tool, Is.EqualTo(BuildingKind.Belt));
        }

        [Test]
        public void RightDragRemovesARectangleAndRejectsAreExplained()
        {
            var flow = Playing();
            Drag(flow, C(flow, 2, 8), C(flow, 8, 8));
            Drag(flow, C(flow, 3, 8), C(flow, 5, 9), PointerButton.Right);
            Assert.That(LastCommand(flow), Is.EqualTo(FactoryCommand.Remove(C(flow, 3, 8), C(flow, 5, 9))));
            Assert.That(flow.Run!.CountOf(BuildingKind.Belt), Is.EqualTo(4));
            Assert.That(flow.Cues.Remove, Is.EqualTo(1));
            Drag(flow, C(flow, 3, 8), C(flow, 5, 9), PointerButton.Right);
            Assert.That(flow.LastOutcome, Is.EqualTo(Outcome.Fail(Reject.Empty)));
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice, Is.EqualTo(FactoryFlow.RejectText(Reject.Empty)));
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
        }

        [Test]
        public void CancelAndMismatchedReleasesDoNothing()
        {
            var flow = Playing();
            flow.Enqueue(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, flow.PickVersion));
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            flow.Enqueue(Intent.DragEnd(C(flow, 9, 4), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "Esc で取り消したドラッグは離しても何もしない");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "ドラッグ中の Esc は一時停止にしない");

            flow.Enqueue(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(C(flow, 9, 4), PointerButton.Right, flow.PickVersion));
            flow.Enqueue(Intent.DragEnd(-1, PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "違うボタン・地図の外で離したら何もしない");

            flow.Enqueue(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, flow.PickVersion - 1));
            flow.Enqueue(Intent.DragEnd(C(flow, 9, 4), PointerButton.Left, flow.PickVersion - 1));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "古い画面の版のドラッグは捨てる");
        }

        [Test]
        public void TheFirstButtonOwnsTheDragUntilReleased([Values] bool sameFrame)
        {
            // 左で引き始め、押したまま右を押して離しても、右の撤去にならず左のコンベヤだけが置かれる
            var flow = Playing();
            Drag(flow, C(flow, 6, 6), C(flow, 6, 6));
            Assert.That(flow.Run!.BuildingAt(C(flow, 6, 6)), Is.Not.Null);
            var before = flow.Executed;
            void Send(Intent i)
            {
                flow.Enqueue(i);
                if (!sameFrame) { flow.FlushIntents(); }
            }

            var v = flow.PickVersion;
            Send(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, v));
            Send(Intent.DragBegin(C(flow, 6, 6), PointerButton.Right, v));
            if (!sameFrame) { Assert.That((flow.DragCell, flow.DragButton), Is.EqualTo((C(flow, 6, 4), PointerButton.Left)), "右の押下で上書きしない"); }
            Send(Intent.DragEnd(C(flow, 9, 4), PointerButton.Left, v));
            Send(Intent.DragEnd(C(flow, 6, 6), PointerButton.Right, v));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(before + 1), "命令は左の 1 つだけ");
            Assert.That(LastCommand(flow).Kind, Is.EqualTo(CommandKind.PlaceBelts));
            Assert.That(flow.Run.CountOf(BuildingKind.Belt), Is.EqualTo(5));
            Assert.That(flow.Run.BuildingAt(C(flow, 6, 6)), Is.Not.Null, "右を離しても撤去しない");

            // 逆の順：右で撤去を始め、押したまま左を押して離しても置かない。右を離すと撤去だけ
            v = flow.PickVersion;
            Send(Intent.DragBegin(C(flow, 6, 4), PointerButton.Right, v));
            Send(Intent.DragBegin(C(flow, 2, 8), PointerButton.Left, v));
            if (!sameFrame) { Assert.That((flow.DragCell, flow.DragButton), Is.EqualTo((C(flow, 6, 4), PointerButton.Right)), "左の押下で上書きしない"); }
            Send(Intent.DragEnd(C(flow, 2, 8), PointerButton.Left, v));
            Send(Intent.DragEnd(C(flow, 9, 4), PointerButton.Right, v));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(before + 2));
            Assert.That(LastCommand(flow).Kind, Is.EqualTo(CommandKind.Remove));
            Assert.That(flow.Run.BuildingAt(C(flow, 2, 8)), Is.Null, "左を離しても置かない");
            Assert.That(flow.Run.CountOf(BuildingKind.Belt), Is.EqualTo(1), "(6,4)〜(9,4) だけを撤去した");
            Assert.That(flow.DragCell, Is.EqualTo(-1));
        }

        [Test]
        public void PreviewMatchesWhatTheReleaseDoesAndChangesNothing()
        {
            var flow = Playing();
            var hash = flow.Run!.StateHash();
            var single = flow.Preview(C(flow, 4, 4))!.Value;
            Assert.That(single.Command, Is.EqualTo(FactoryCommand.PlaceBelts(C(flow, 4, 4), C(flow, 4, 4), true, Dir.Right)));
            Assert.That(single.Outcome.Accepted, Is.True);
            Assert.That(flow.Preview(C(flow, 12, 7))!.Value.Outcome, Is.EqualTo(Outcome.Fail(Reject.Blocked)), "納品口の上");
            Assert.That(flow.Preview(-1), Is.Null);
            flow.Enqueue(Intent.DragBegin(C(flow, 2, 8), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            var drag = flow.Preview(C(flow, 8, 9))!.Value;
            Assert.That(flow.Run.StateHash(), Is.EqualTo(hash), "プレビューは状態を変えない");
            flow.Enqueue(Intent.DragEnd(C(flow, 8, 9), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(LastCommand(flow), Is.EqualTo(drag.Command));
            Assert.That(flow.LastOutcome, Is.EqualTo(drag.Outcome));
        }

        // ---- フォーカスと時刻 ----

        [Test]
        public void FocusLossPausesAndDropsPendingInput()
        {
            var flow = Playing();
            flow.Enqueue(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, flow.PickVersion));
            flow.OnFocusChanged(false, 1.0);
            flow.Enqueue(Intent.DragEnd(C(flow, 9, 4), PointerButton.Left, flow.PickVersion));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Executed, Is.Zero);
            flow.OnFocusChanged(true, 2.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
        }

        [Test]
        public void ClickRightAroundFocusRegainIsDropped()
        {
            var flow = Playing();
            flow.OnFocusChanged(false, 1.0);
            flow.OnFocusChanged(true, 2.0);
            Key(flow, InputKey.Cancel);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.Enqueue(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, flow.PickVersion, 2.05));
            flow.Enqueue(Intent.DragEnd(C(flow, 6, 4), PointerButton.Left, flow.PickVersion, 2.06));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.Zero, "ウィンドウを選び直すクリック");
            flow.Enqueue(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, flow.PickVersion, 2.5));
            flow.Enqueue(Intent.DragEnd(C(flow, 6, 4), PointerButton.Left, flow.PickVersion, 2.6));
            flow.FlushIntents();
            Assert.That(flow.Executed, Is.EqualTo(1));
        }

        [Test]
        public void InputAppliesAtItsTimeAndDroppedWhenTheGameEndsBefore()
        {
            var flow = new FactoryFlow(new FactoryConfig { TimeLimit = 60, TwoStarTicks = 60, ThreeStarTicks = 30 }, new FlowSettings { MaxStepsPerFrame = 120 });
            flow.StartNew();
            flow.Advance(10.0);
            flow.Enqueue(Intent.Press(InputKey.Stop, 10.0));
            flow.Advance(10.0);
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Normal));
            flow.Advance(11.0);
            Assert.That(flow.Run!.Ticks, Is.EqualTo(30), "1 秒で 30 Tick");

            // 2.5 秒後（75 Tick）に押したクリックは、その前の 60 Tick で時間切れになったので当てない
            flow.Enqueue(Intent.DragBegin(C(flow, 6, 4), PointerButton.Left, flow.PickVersion, 12.5));
            flow.Enqueue(Intent.DragEnd(C(flow, 6, 4), PointerButton.Left, flow.PickVersion, 12.5));
            flow.Advance(12.6);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Run.Ticks, Is.EqualTo(60));
            Assert.That(flow.Executed, Is.Zero);
        }

        [Test]
        public void ConfigAndSettingsAreValidated()
        {
            Assert.Throws<System.ArgumentException>(() => _ = new FactoryFlow(new FactoryConfig { Target = 0 }));
            Assert.Throws<System.ArgumentException>(() => _ = new FactoryFlow(new FactoryConfig(), new FlowSettings { MaxStepsPerFrame = 0 }));
            Assert.Throws<System.ArgumentNullException>(() => _ = new FactoryFlow(null!));
            Assert.That(new FlowSettings().Validate(), Is.Empty);
        }

        [Test]
        public void TextsCoverEveryValue()
        {
            var rejects = new[] { Reject.Finished, Reject.OutOfMap, Reject.Blocked, Reject.NotOre, Reject.Occupied, Reject.LimitReached, Reject.NoChange, Reject.Empty };
            foreach (var r in rejects)
            {
                Assert.That(FactoryFlow.RejectText(r), Is.Not.EqualTo(r.ToString()), $"{r}");
            }
        }
    }
}
