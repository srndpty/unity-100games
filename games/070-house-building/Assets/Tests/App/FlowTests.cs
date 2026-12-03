using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private const int Plant = 18;

        [Test]
        public void TitleBriefsEditingPauseAndHowTo()
        {
            var flow = NewFlow();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Send(flow, Intent.KeyPress(InputKey.Confirm));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Briefs));
            Send(flow, Intent.KeyPress(InputKey.Down), Intent.KeyPress(InputKey.Confirm));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Editing));
            Assert.That(flow.Builder!.BriefIndex, Is.EqualTo(1));
            Send(flow, Intent.KeyPress(InputKey.Back));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Send(flow, Intent.KeyPress(InputKey.Back));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Editing));
            Send(flow, Intent.KeyPress(InputKey.Back));
            Send(flow, Intent.Pick(PickTarget.Menu, BuildFlow.PauseTitle, flow.PickVersion));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Builder, Is.Null);

            Send(flow, Intent.Pick(PickTarget.Menu, BuildFlow.TitleHowTo, flow.PickVersion));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Send(flow, Intent.Pick(PickTarget.Next, 0, flow.PickVersion));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));

            Send(flow, Intent.KeyPress(InputKey.Confirm), Intent.KeyPress(InputKey.Back));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Briefs), "画面が替わった後の Esc は前の画面のキーとして捨てる");
            Send(flow, Intent.KeyPress(InputKey.Back));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void FailedSubmitReturnsToEditingWithHistory()
        {
            var flow = Editing(0);
            Gesture(flow, Command.PaintFloor(V(2, 2), V(4, 4), FloorKind.Wood));
            Send(flow, Intent.KeyPress(InputKey.Confirm));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.LastEvaluation!.Passed, Is.False);
            Assert.That(flow.Cues.Fail, Is.EqualTo(1));
            Send(flow, Intent.KeyPress(InputKey.Confirm));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Editing));
            Assert.That(flow.Builder!.Finished, Is.False);
            Assert.That(flow.Builder.CanUndo, Is.True);
        }

        [Test]
        public void PassedSubmitFreezesHouseAndOffersAnotherBrief()
        {
            var flow = Editing(0);
            var pilot = new Architect(Blueprints.For(flow.Rules, 0));
            pilot.BuildAll(flow);
            var b = flow.Builder!;
            Send(flow, Intent.Pick(PickTarget.Submit, 0, flow.PickVersion));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.LastEvaluation!.Passed, Is.True);
            Assert.That(b.Finished, Is.True);
            Assert.That(b.Check(Command.PaintFloor(V(12, 9), V(12, 9), FloorKind.Wood)), Is.EqualTo(Refusal.Finished));

            Send(flow, Intent.KeyPress(InputKey.Confirm));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Briefs));
            Assert.That(flow.Builder, Is.Null);
            Send(flow, Intent.KeyPress(InputKey.Confirm));
            Assert.That(flow.Builder!.House.TotalPrice(flow.Rules), Is.Zero, "再プレイは空の敷地から");
        }

        [Test]
        public void PressAfterScreenChangeInSameFrameIsDropped()
        {
            var flow = Editing(0);
            var v = flow.PickVersion;
            flow.Enqueue(Intent.KeyPress(InputKey.Back));
            flow.Enqueue(Intent.Press(LotPoint.CellCenter(V(2, 2)), v));
            flow.Enqueue(Intent.Release(LotPoint.CellCenter(V(3, 3)), v));
            flow.Advance();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Send(flow, Intent.KeyPress(InputKey.Back));
            Assert.That(flow.Dragging, Is.False);
            Assert.That(flow.Executed, Is.Zero);
        }

        [Test]
        public void ReleaseFromOldScreenVersionIsIgnored()
        {
            var flow = Editing(0);
            var v = flow.PickVersion;
            Send(flow, Intent.Press(LotPoint.CellCenter(V(2, 2)), v));
            Assert.That(flow.Dragging, Is.True);
            Send(flow, Intent.Pick(PickTarget.Submit, 0, v));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Send(flow, Intent.KeyPress(InputKey.Confirm));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Editing));
            Assert.That(flow.Dragging, Is.False, "画面が替わったらドラッグを捨てる");
            Send(flow, Intent.Release(LotPoint.CellCenter(V(3, 3)), v));
            Assert.That(flow.Executed, Is.Zero);

            var w = flow.PickVersion;
            Send(flow, Intent.Press(LotPoint.CellCenter(V(2, 2)), w), Intent.Release(LotPoint.CellCenter(V(3, 3)), w));
            Assert.That(flow.Executed, Is.EqualTo(1));
            Assert.That(flow.LastRefusal, Is.EqualTo(Refusal.None));
        }

        [Test]
        public void FocusLossPausesAndRegainClickIsDropped()
        {
            var flow = Editing(0);
            var v = flow.PickVersion;
            Send(flow, Intent.Press(LotPoint.CellCenter(V(2, 2)), v));
            flow.OnFocusChanged(false, 9.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Dragging, Is.False);
            flow.Enqueue(Intent.KeyPress(InputKey.Back));
            flow.Advance();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスがない間の入力は捨てる");

            flow.OnFocusChanged(true, 10.0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻っても手で再開する");
            Send(flow, Intent.KeyPress(InputKey.Back));
            v = flow.PickVersion;
            Send(flow, Intent.Press(LotPoint.CellCenter(V(2, 2)), v, 10.1));
            Assert.That(flow.Dragging, Is.False, "ウィンドウを選び直したクリック");
            Send(flow, Intent.Press(LotPoint.CellCenter(V(2, 2)), v, 9.9));
            Assert.That(flow.Dragging, Is.False, "戻る直前に起きたクリック");
            Send(flow, Intent.Press(LotPoint.CellCenter(V(2, 2)), v, 11.0));
            Assert.That(flow.Dragging, Is.True);
        }

        [Test]
        public void DragKeepsToolAndPointOfFirstPress()
        {
            var flow = Editing(0);
            var v = flow.PickVersion;
            Send(flow, Intent.Press(LotPoint.CellCenter(V(3, 3)), v));
            Send(flow, Intent.KeyPress(InputKey.ToolWall));
            Send(flow, Intent.Press(LotPoint.CellCenter(V(8, 8)), v));
            Send(flow, Intent.Release(LotPoint.CellCenter(V(5, 4)), v));
            Assert.That(flow.Log[^1].Command, Is.EqualTo(Command.PaintFloor(V(3, 3), V(5, 4), FloorKind.Wood)));
            Assert.That(flow.Tool, Is.EqualTo(BuildTool.Wall));
        }

        [Test]
        public void CancelDropsDragWithoutCommand()
        {
            var flow = Editing(0);
            var v = flow.PickVersion;
            Send(flow, Intent.Press(LotPoint.CellCenter(V(3, 3)), v), Intent.KeyPress(InputKey.Back));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Editing), "ドラッグ中の Esc は取り消しだけ");
            Assert.That(flow.Dragging, Is.False);
            Send(flow, Intent.Press(LotPoint.CellCenter(V(3, 3)), v), Intent.CancelDrag(), Intent.Release(LotPoint.CellCenter(V(4, 4)), v));
            Assert.That(flow.Executed, Is.Zero);
        }

        [Test]
        public void PreviewMatchesCommittedCommand()
        {
            var flow = Editing(0);
            var v = flow.PickVersion;
            Send(flow, Intent.KeyPress(InputKey.ToolWall), Intent.Press(LotPoint.CornerPoint(V(2, 2)), v));
            var p = flow.PreviewAt(new Vec2i((6 * LotPoint.Scale) + 10, (3 * LotPoint.Scale) - 20))!.Value;
            Assert.That(p.Command, Is.EqualTo(Command.BuildWalls(V(2, 2), V(6, 2))));
            Assert.That(p.Plan.Cost, Is.EqualTo(4 * flow.Rules.WallPrice));
            Send(flow, Intent.Release(new Vec2i((6 * LotPoint.Scale) + 10, (3 * LotPoint.Scale) - 20), v));
            Assert.That(flow.Log[^1].Command, Is.EqualTo(p.Command));
            Assert.That(flow.Builder!.Spent, Is.EqualTo(p.Plan.Cost));
        }

        [Test]
        public void FurnitureIsCarriedWithItsRotation()
        {
            var flow = Editing(0);
            Gesture(flow, Command.PaintFloor(V(0, 0), V(5, 5), FloorKind.Wood));
            Gesture(flow, Command.PlaceFurniture(Plant, V(1, 1), 0));
            Send(flow, Intent.KeyPress(InputKey.Rotate));
            Assert.That(flow.Rotation, Is.EqualTo(1));
            var id = flow.Builder!.House.OccupantAt(V(1, 1));
            var v = flow.PickVersion;
            Send(flow, Intent.Press(LotPoint.CellCenter(V(1, 1)), v));
            Assert.That(flow.CarryId, Is.EqualTo(id));
            Assert.That(flow.Rotation, Is.Zero, "運ぶ家具の今の向きから");
            Send(flow, Intent.Release(LotPoint.CellCenter(V(3, 4)), v));
            Assert.That(flow.Log[^1].Command, Is.EqualTo(Command.MoveFurniture(id, V(3, 4), 0)));
            Assert.That(flow.LastRefusal, Is.EqualTo(Refusal.None));
            Assert.That(flow.Builder.House.OccupantAt(V(3, 4)), Is.EqualTo(id));
            Assert.That(flow.Builder.House.OccupantAt(V(1, 1)), Is.Zero);
        }

        [Test]
        public void RemoveToolTargetsFurnitureThenOpeningThenWallThenFloor()
        {
            var flow = Editing(0);
            new Architect(Blueprints.For(flow.Rules, 0)).BuildAll(flow);
            var house = flow.Builder!.House;
            var bed = house.OccupantAt(V(2, 6));
            Assert.That(bed, Is.Not.Zero);
            Assert.That(Remove(flow, LotPoint.CellCenter(V(2, 7))), Is.EqualTo(Command.RemoveFurniture(bed)));
            var door = Edge.Horizontal(4, 2);
            Assert.That(Remove(flow, LotPoint.EdgePoint(door)), Is.EqualTo(Command.RemoveOpening(door)));
            Assert.That(Remove(flow, LotPoint.EdgePoint(Edge.Vertical(10, 3))), Is.EqualTo(Command.RemoveWalls(V(10, 3), V(10, 4))));
            Assert.That(Remove(flow, LotPoint.CellCenter(V(3, 3))), Is.EqualTo(Command.ClearFloor(V(3, 3), V(3, 3))));

            var v = flow.PickVersion;
            Send(flow, Intent.KeyPress(InputKey.ToolRemove), Intent.Press(LotPoint.CellCenter(V(2, 7)), v), Intent.Release(LotPoint.CellCenter(V(2, 7)), v));
            Assert.That(flow.LastRefusal, Is.EqualTo(Refusal.None));
            Assert.That(flow.Builder.House.OccupantAt(V(2, 6)), Is.Zero);
            Assert.That(flow.Cues.Remove, Is.EqualTo(1));
        }

        [Test]
        public void RejectedCommandKeepsHouseAndExplains()
        {
            var flow = Editing(0);
            Gesture(flow, Command.PaintFloor(V(2, 2), V(4, 4), FloorKind.Wood));
            var b = flow.Builder!;
            var hash = b.StateHash();
            var v = flow.PickVersion;
            var p = LotPoint.EdgePoint(Edge.Horizontal(3, 2));
            Send(flow, Intent.KeyPress(InputKey.ToolDoor), Intent.Press(p, v), Intent.Release(p, v));
            Assert.That(flow.LastRefusal, Is.EqualTo(Refusal.NoWall));
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice, Is.EqualTo(Texts.Refusal(Refusal.NoWall)));
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));
            Assert.That(b.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void OverBudgetNoticeShowsCost()
        {
            var config = new HouseConfig();
            config.Briefs[0].Budget = 100;
            var flow = new BuildFlow(config, new MemorySaveStore());
            flow.StartBrief(0);
            Gesture(flow, Command.PaintFloor(V(0, 0), V(3, 3), FloorKind.Wood));
            Assert.That(flow.LastRefusal, Is.EqualTo(Refusal.OverBudget));
            Assert.That(flow.Notice.Contains("160 円", StringComparison.Ordinal), Is.True, flow.Notice);
            Assert.That(flow.Builder!.Spent, Is.Zero);
        }

        [Test]
        public void UndoAndRedoByKeyAndButton()
        {
            var flow = Editing(0);
            var b = flow.Builder!;
            var empty = b.StateHash();
            Gesture(flow, Command.PaintFloor(V(2, 2), V(4, 4), FloorKind.Wood));
            var painted = b.StateHash();
            Send(flow, Intent.KeyPress(InputKey.Undo));
            Assert.That(b.HouseHash(), Is.EqualTo(new Builder(flow.Rules, 0).HouseHash()));
            Assert.That(b.Spent, Is.Zero);
            Send(flow, Intent.Pick(PickTarget.Redo, 0, flow.PickVersion));
            Assert.That(b.StateHash(), Is.EqualTo(painted));
            Send(flow, Intent.Pick(PickTarget.Undo, 0, flow.PickVersion), Intent.KeyPress(InputKey.Undo));
            Assert.That(flow.Cues.Undo, Is.EqualTo(3));
            Assert.That(flow.Cues.Reject, Is.EqualTo(1), "取り消す物がない");
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(empty, Is.Not.EqualTo(painted));
        }

        [Test]
        public void SaveFailureStaysPausedWithTheHouse()
        {
            var store = new MemorySaveStore { WriteFailure = "容量が足りません" };
            var flow = new BuildFlow(new HouseConfig(), store);
            flow.StartBrief(0);
            Gesture(flow, Command.PaintFloor(V(2, 2), V(4, 4), FloorKind.Wood));
            var hash = flow.Builder!.StateHash();
            Send(flow, Intent.KeyPress(InputKey.Back));
            Send(flow, Intent.Pick(PickTarget.Menu, BuildFlow.PauseSaveAndTitle, flow.PickVersion));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.SaveFailed, Is.True);
            Assert.That(flow.Notice.Contains("容量が足りません", StringComparison.Ordinal), Is.True);
            Assert.That(flow.Builder!.StateHash(), Is.EqualTo(hash));

            store.WriteFailure = null;
            Send(flow, Intent.Pick(PickTarget.Menu, BuildFlow.PauseSave, flow.PickVersion));
            Assert.That(flow.SaveFailed, Is.False);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(store.Content, Is.Not.Null);
            Assert.That(flow.Cues.Save, Is.EqualTo(1));
        }

        [Test]
        public void SavedHouseContinuesWithEmptyHistory()
        {
            var store = new MemorySaveStore();
            var flow = new BuildFlow(new HouseConfig(), store);
            Assert.That(flow.CanContinue, Is.False);
            flow.StartBrief(1);
            new Architect(Blueprints.For(flow.Rules, 1)).BuildAll(flow);
            var hash = flow.Builder!.HouseHash();
            var spent = flow.Builder.Spent;
            Send(flow, Intent.KeyPress(InputKey.Back));
            Send(flow, Intent.Pick(PickTarget.Menu, BuildFlow.PauseSaveAndTitle, flow.PickVersion));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.CanContinue, Is.True);

            // 別の Flow（再起動）で続きから
            var again = new BuildFlow(new HouseConfig(), store);
            Send(again, Intent.KeyPress(InputKey.Down), Intent.KeyPress(InputKey.Confirm));
            Assert.That(again.Screen, Is.EqualTo(FlowScreen.Editing));
            Assert.That(again.Builder!.BriefIndex, Is.EqualTo(1));
            Assert.That(again.Builder.HouseHash(), Is.EqualTo(hash));
            Assert.That(again.Builder.Spent, Is.EqualTo(spent));
            Assert.That(again.Builder.CanUndo, Is.False);
        }

        [Test]
        public void BrokenSaveIsExplainedAndNotOffered()
        {
            var store = new MemorySaveStore { Content = "kind=house\nversion=1\n" };
            var flow = new BuildFlow(new HouseConfig(), store);
            Assert.That(flow.CanContinue, Is.False);
            Assert.That(flow.NoticeIsWarning, Is.True);
            Assert.That(flow.Notice.StartsWith("セーブを読めません", StringComparison.Ordinal), Is.True, flow.Notice);
            Send(flow, Intent.Pick(PickTarget.Menu, BuildFlow.TitleContinue, flow.PickVersion));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Cues.Reject, Is.EqualTo(1));

            var unreadable = new MemorySaveStore { Content = "x", ReadFailure = "アクセスが拒否されました" };
            var other = new BuildFlow(new HouseConfig(), unreadable);
            Assert.That(other.CanContinue, Is.False);
            Assert.That(other.Notice.Contains("アクセスが拒否されました", StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void QuitFromTitle()
        {
            var flow = NewFlow();
            Send(flow, Intent.KeyPress(InputKey.Up), Intent.KeyPress(InputKey.Confirm));
            Assert.That(flow.QuitRequested, Is.True);
        }

        [Test]
        public void InvalidSettingsAreRejected()
        {
            Assert.Throws<ArgumentException>(() => new BuildFlow(new HouseConfig(), new MemorySaveStore(), new FlowSettings { FocusGuardSeconds = double.NaN }));
            var config = new HouseConfig { WallPrice = -1 };
            Assert.Throws<ArgumentException>(() => new BuildFlow(config, new MemorySaveStore()));
        }

        [Test]
        public void PickingARequirementShowsItsHelpWithoutChangingTheHouse()
        {
            var flow = Editing(0);
            var b = flow.Builder!;
            var hash = b.StateHash();
            var results = b.Evaluate().Results;
            for (var i = 0; i < results.Count; i++)
            {
                Send(flow, Intent.Pick(PickTarget.Requirement, i, flow.PickVersion));
                Assert.That(flow.Notice, Is.EqualTo(Texts.Help(b, results[i])));
                Assert.That(flow.NoticeIsWarning, Is.False);
            }

            var notice = flow.Notice;
            Send(flow, Intent.Pick(PickTarget.Requirement, results.Count, flow.PickVersion), Intent.Pick(PickTarget.Requirement, -1, flow.PickVersion));
            Assert.That(flow.Notice, Is.EqualTo(notice), "行のない所は何もしない");
            Assert.That(b.StateHash(), Is.EqualTo(hash));
            Assert.That(b.UndoCount, Is.Zero);
        }

        /// <summary>ドラッグの途中の Undo/Redo は家を変えるので、押した時点の家を前提にしたドラッグを取り消す。離しても命令は出ない。</summary>
        [Test]
        public void UndoOrRedoDuringDragCancelsIt()
        {
            var flow = Editing(0);
            Gesture(flow, Command.PaintFloor(V(2, 2), V(6, 6), FloorKind.Wood));
            Gesture(flow, Command.PlaceFurniture(Plant, V(3, 3), 0));
            var b = flow.Builder!;
            var plant = b.House.OccupantAt(V(3, 3));
            Assert.That(plant, Is.Not.Zero);
            var at = LotPoint.CellCenter(V(3, 3));
            var far = LotPoint.CellCenter(V(5, 5));
            foreach (var (key, undo) in new[] { (InputKey.ToolFurniture, true), (InputKey.ToolFurniture, false), (InputKey.ToolRemove, true), (InputKey.ToolFloor, true), (InputKey.ToolWall, false) })
            {
                // Redo を試すときは先に 1 つ戻しておき、やり直せる状態にする
                if (!undo) { Send(flow, Intent.KeyPress(InputKey.Undo)); }
                Send(flow, Intent.KeyPress(key), Intent.Press(at, flow.PickVersion));
                Assert.That(flow.Dragging, Is.True, $"{key}");
                if (key == InputKey.ToolFurniture && undo) { Assert.That(flow.CarryId, Is.EqualTo(plant)); }
                var executed = flow.Executed;
                Send(flow, Intent.KeyPress(undo ? InputKey.Undo : InputKey.Redo));
                Assert.That(flow.Dragging, Is.False, $"{key} {(undo ? "Undo" : "Redo")} で取り消す");
                Assert.That(flow.CarryId, Is.Zero);
                var hash = b.StateHash();
                Send(flow, Intent.Release(far, flow.PickVersion));
                Assert.That(flow.Executed, Is.EqualTo(executed), $"{key}：離しても命令を出さない");
                Assert.That(b.StateHash(), Is.EqualTo(hash));
                if (undo) { Send(flow, Intent.KeyPress(InputKey.Redo)); }
            }
        }

        /// <summary>動かしている家具を回すと、掴んだマスも一緒に回り、回転後の家具の中に留まる。4 回で元の置き場所に戻る。</summary>
        [Test]
        public void RotatingACarriedPieceKeepsTheGrabbedCellInside()
        {
            var flow = Editing(0);
            Gesture(flow, Command.PaintFloor(V(1, 1), V(9, 9), FloorKind.Wood));
            const int Sofa = 5;
            Gesture(flow, Command.PlaceFurniture(Sofa, V(3, 4), 0));
            var b = flow.Builder!;
            var id = b.House.OccupantAt(V(5, 4));
            var type = flow.Rules.Furniture[Sofa];
            var cells = new System.Collections.Generic.List<Vec2i>();
            for (var grab = 0; grab < 3; grab++)
            {
                var point = LotPoint.CellCenter(V(3 + grab, 4));
                Send(flow, Intent.KeyPress(InputKey.ToolFurniture), Intent.Press(point, flow.PickVersion));
                Assert.That(flow.CarryId, Is.EqualTo(id));
                for (var turn = 1; turn <= 4; turn++)
                {
                    Send(flow, Intent.KeyPress(InputKey.Rotate));
                    var c = flow.CommandFor(flow.DragTool, flow.DragStart, point, flow.CarryId);
                    Assert.That(c.Rotation, Is.EqualTo(turn % 4));
                    Footprint.Cells(type, c.From, c.Rotation, cells);
                    Assert.That(cells, Has.Member(LotPoint.Cell(point)), $"掴んだ {grab} マス目・{turn} 回");
                    if (turn == 4) { Assert.That(c.From, Is.EqualTo(V(3, 4)), "4 回で元に戻る"); }
                }

                Send(flow, Intent.CancelDrag());
            }
        }

        /// <summary>操縦役が受理を確かめる記録は、キャストしても書き換えられない。設計図も渡した後の書き換えが効かない。</summary>
        [Test]
        public void LogsAreReadOnly()
        {
            var flow = Editing(0);
            Gesture(flow, Command.PaintFloor(V(2, 2), V(4, 4), FloorKind.Wood));
            Assert.That(flow.Log.Count, Is.EqualTo(1));
            Assert.That(flow.Log, Is.Not.InstanceOf<System.Collections.Generic.List<CommandRecord>>());
            Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IList<CommandRecord>)flow.Log).Clear());

            var plan = new System.Collections.Generic.List<Command>(Blueprints.For(flow.Rules, 0));
            var pilot = new Architect(plan);
            plan.Clear();
            Assert.That(pilot.Total, Is.EqualTo(Blueprints.For(flow.Rules, 0).Count), "渡した後に書き換えても変わらない");
            Assert.That(pilot.Failures, Is.Not.InstanceOf<System.Collections.Generic.List<string>>());
            Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IList<string>)pilot.Failures).Add("x"));
        }

        internal static BuildFlow NewFlow() => new(new HouseConfig(), new MemorySaveStore());

        internal static BuildFlow Editing(int brief)
        {
            var flow = NewFlow();
            flow.StartBrief(brief);
            return flow;
        }

        internal static void Send(BuildFlow flow, params Intent[] intents)
        {
            foreach (var i in intents) { flow.Enqueue(i); }
            flow.Advance();
        }

        /// <summary>命令を操縦役と同じ入力で送る。</summary>
        internal static void Gesture(BuildFlow flow, Command c)
        {
            foreach (var i in Architect.Gesture(flow, c)) { flow.Enqueue(i); }
            flow.Advance();
        }

        private static Command Remove(BuildFlow flow, Vec2i point) => flow.CommandFor(BuildTool.Remove, point, point, 0);

        private static Vec2i V(int x, int y) => new(x, y);
    }
}
