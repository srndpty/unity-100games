using System.Linq;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>画面の流れ・時計・選択・右クリックの文脈・配置と攻撃移動のモード・フォーカス・押した画面の版。</summary>
    public sealed class FlowTests
    {
        private static readonly UnitKind[] _army = { UnitKind.Infantry, UnitKind.Archer };

        private static System.Func<int, Match> Squad() => AppLab.Scene(s =>
        {
            s.Units.Add((0, UnitKind.Worker, AppLab.At(6, 6)));
            s.Units.Add((0, UnitKind.Worker, AppLab.At(7, 6)));
            s.Units.Add((0, UnitKind.Infantry, AppLab.At(6, 9)));
            s.Units.Add((0, UnitKind.Archer, AppLab.At(8, 9)));
            s.Units.Add((1, UnitKind.Infantry, AppLab.At(18, 4)));
            s.Buildings.Add((0, BuildingKind.Barracks, 10, 1, true));
            s.Buildings.Add((0, BuildingKind.Depot, 14, 8, false));
        }, new GameConfig { AcquireRange = 2 * Space.Cell });

        // ---- 画面 ----

        [Test]
        public void TitlePlayPauseResumeAndBackToTitle()
        {
            var flow = AppLab.Make();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Press(InputButton.Cancel);
            flow.Press(InputButton.Up);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.MenuCursor, Is.EqualTo(RtsFlow.TitleHowTo), "画面が替わった後のキーは同じフレームでは当てない");
            flow.Press(InputButton.Up);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var m = flow.Match!;
            flow.StepTicks(10);
            Assert.That(m.Tick, Is.EqualTo(10));
            flow.Press(InputButton.Cancel);
            flow.StepTicks(30);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(m.Tick, Is.EqualTo(10), "一時停止の間は Tick も止まる");
            flow.Press(InputButton.Cancel);
            flow.StepTicks(5);
            Assert.That(m.Tick, Is.EqualTo(15));
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            flow.Press(InputButton.Down);
            flow.Press(InputButton.Confirm);
            flow.StepTicks(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Match, Is.Null);
        }

        [Test]
        public void TheClockRunsAtTwentyTicksAndInputsLandOnTheirOwnTick()
        {
            var flow = AppLab.Start(Squad());
            var m = flow.Match!;
            var inf = AppLab.UnitOf(m, 0, UnitKind.Infantry);
            flow.Advance(100.0);
            AppLab.Click(flow, inf.Position);
            var start = inf.Position;

            // 0.25 秒（5 Tick 目）に右クリック、1 秒まで進める：移動するのは 20 − 5 = 15 Tick ぶん。
            flow.Enqueue(Intent.Right(new Vec2i(start.X, start.Y - (8 * Space.Cell)), flow.Version, 100.25));
            foreach (var t in new[] { 100.25, 100.5, 100.75, 101.0 }) { flow.Advance(t); }
            Assert.That(m.Tick, Is.EqualTo(20));
            Assert.That(start.Y - inf.Position.Y, Is.EqualTo(15 * m.Rules.Speed(UnitKind.Infantry)));
            Assert.That(inf.Position.X, Is.EqualTo(start.X));
        }

        [Test]
        public void ALongFrameRunsAtMostTheFrameBudget()
        {
            var flow = AppLab.Start(Squad());
            flow.Advance(10.0);
            flow.Advance(20.0);
            Assert.That(flow.Match!.Tick, Is.EqualTo(AppLab.Flow().MaxTicksPerFrame));
            flow.Advance(20.125);
            Assert.That(flow.Match!.Tick, Is.EqualTo(AppLab.Flow().MaxTicksPerFrame + 2));
        }

        // ---- 選択 ----

        [Test]
        public void ClickSelectsShiftTogglesAndBoxSelects()
        {
            var flow = AppLab.Start(Squad());
            var m = flow.Match!;
            var w0 = AppLab.UnitOf(m, 0, UnitKind.Worker, 0);
            var w1 = AppLab.UnitOf(m, 0, UnitKind.Worker, 1);
            var inf = AppLab.UnitOf(m, 0, UnitKind.Infantry);
            AppLab.Click(flow, w0.Position);
            Assert.That(flow.Selected, Is.EqualTo(new[] { w0.Id }));
            AppLab.Click(flow, w1.Position, shift: true);
            Assert.That(flow.Selected, Is.EquivalentTo(new[] { w0.Id, w1.Id }));
            AppLab.Click(flow, w0.Position, shift: true);
            Assert.That(flow.Selected, Is.EqualTo(new[] { w1.Id }));
            AppLab.Box(flow, AppLab.At(5, 5), AppLab.At(9, 10));
            Assert.That(flow.Selected.Count, Is.EqualTo(4));
            AppLab.Click(flow, AppLab.BuildingOf(m, 0, BuildingKind.Barracks).Rect.CenterUnits);
            Assert.That(flow.Selected, Is.Empty);
            Assert.That(flow.SelectedBuilding, Is.EqualTo(AppLab.BuildingOf(m, 0, BuildingKind.Barracks).Id));
            AppLab.Click(flow, AppLab.UnitOf(m, 1, UnitKind.Infantry).Position);
            Assert.That(flow.Inspected, Is.EqualTo(AppLab.UnitOf(m, 1, UnitKind.Infantry).Id), "相手は見るだけ");
            Assert.That(flow.SelectedBuilding, Is.EqualTo(-1));
            AppLab.Click(flow, AppLab.At(12, 12));
            Assert.That(flow.Inspected, Is.EqualTo(-1));
            AppLab.Click(flow, inf.Position);
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.Empty, "Esc は先に選択を外す");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        [Test]
        public void ArmyAndIdleWorkerKeys()
        {
            var flow = AppLab.Start(Squad());
            var m = flow.Match!;
            flow.Press(InputButton.SelectArmy);
            flow.FlushIntents();
            Assert.That(flow.Selected.Select(id => m.UnitById(id)!.Kind), Is.EquivalentTo(_army));
            flow.Press(InputButton.SelectIdleWorker);
            flow.FlushIntents();
            var first = flow.Selected.Single();
            flow.Press(InputButton.SelectIdleWorker);
            flow.FlushIntents();
            Assert.That(flow.Selected.Single(), Is.Not.EqualTo(first), "何もしていない作業員を順に");
        }

        // ---- 右クリックの文脈 ----

        [Test]
        public void RightClickTurnsIntoTheContextCommand()
        {
            var flow = AppLab.Start(AppLab.Scene(s =>
            {
                s.Map = MapData.Parse(Enumerable.Range(0, 14).Select(y => y == 5 ? "............o..........." : new string('.', 24)).ToList());
                s.Units.Add((0, UnitKind.Worker, AppLab.At(6, 6)));
                s.Units.Add((0, UnitKind.Infantry, AppLab.At(6, 9)));
                s.Units.Add((1, UnitKind.Worker, AppLab.At(16, 2)));
                s.Buildings.Add((0, BuildingKind.Depot, 14, 10, false));
            }));
            var m = flow.Match!;
            var w = AppLab.UnitOf(m, 0, UnitKind.Worker);
            var inf = AppLab.UnitOf(m, 0, UnitKind.Infantry);
            var node = m.Nodes.Single();
            var foe = AppLab.UnitOf(m, 1, UnitKind.Worker);
            var site = AppLab.BuildingOf(m, 0, BuildingKind.Depot);

            AppLab.Box(flow, AppLab.At(5, 5), AppLab.At(7, 10));
            AppLab.Right(flow, node.Rect.CenterUnits);
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Gather), "資源：作業員は採掘");
            Assert.That(inf.Order.Kind, Is.EqualTo(OrderKind.Move), "資源：兵はそこへ移動");
            AppLab.Right(flow, foe.Position);
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Attack));
            Assert.That(inf.Order.Target, Is.EqualTo(foe.Id));
            AppLab.Right(flow, site.Rect.CenterUnits);
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Resume), "自分の基礎：作業員は続きを建てる");
            Assert.That(inf.Order.Kind, Is.EqualTo(OrderKind.Move));
            AppLab.Right(flow, AppLab.At(3, 12));
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Move));
            Assert.That(inf.Order.Kind, Is.EqualTo(OrderKind.Move));
            flow.Press(InputButton.Stop);
            flow.FlushIntents();
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Idle));
            Assert.That(flow.Cues.Order, Is.GreaterThanOrEqualTo(5));
        }

        // ---- モード ----

        [Test]
        public void PlacingABuildingNeedsASelectedWorkerAndIssuesBuild()
        {
            var flow = AppLab.Start(Squad());
            var m = flow.Match!;
            var w = AppLab.UnitOf(m, 0, UnitKind.Worker);
            flow.Press(InputButton.BuildDepot);
            flow.FlushIntents();
            Assert.That(flow.Mode, Is.EqualTo(PointerMode.Select), "作業員を選んでいなければ配置にしない");
            Assert.That(flow.Log[flow.Log.Count - 1].StartsWith("作業員を選んで", System.StringComparison.Ordinal), Is.True);
            AppLab.Click(flow, w.Position);
            flow.Press(InputButton.BuildDepot);
            flow.FlushIntents();
            Assert.That(flow.Mode, Is.EqualTo(PointerMode.Place));
            var center = new CellRect(12, 6, 2, 2).CenterUnits;
            Assert.That(flow.PlaceCell(center, BuildingKind.Depot), Is.EqualTo((12, 6)), "カーソルを建物の中心に合わせる");
            flow.Enqueue(Intent.Down(center, false, flow.Version));
            flow.Enqueue(Intent.Up(center, false, flow.Version));
            flow.FlushIntents();
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Build));
            Assert.That((w.Order.CellX, w.Order.CellY), Is.EqualTo((12, 6)));
            Assert.That(flow.Mode, Is.EqualTo(PointerMode.Select));
            Assert.That(flow.Selected, Is.EqualTo(new[] { w.Id }), "置いた後の離しで選び直さない");

            flow.Press(InputButton.BuildBarracks);
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Mode, Is.EqualTo(PointerMode.Select), "Esc で配置をやめる");
            Assert.That(flow.Selected, Is.Not.Empty, "モードの取り消しでは選択を残す");
        }

        [Test]
        public void AttackMoveModeIssuesAttackMoveOnTheNextLeftClick()
        {
            var flow = AppLab.Start(Squad());
            var m = flow.Match!;
            flow.Press(InputButton.SelectArmy);
            flow.Press(InputButton.AttackMove);
            flow.FlushIntents();
            Assert.That(flow.Mode, Is.EqualTo(PointerMode.AttackMove));
            flow.Enqueue(Intent.Right(AppLab.At(3, 12), flow.Version));
            flow.FlushIntents();
            Assert.That(flow.Mode, Is.EqualTo(PointerMode.Select), "右クリックはモードの取り消し");
            Assert.That(AppLab.UnitOf(m, 0, UnitKind.Infantry).Order.Kind, Is.EqualTo(OrderKind.Idle));
            flow.Press(InputButton.AttackMove);
            flow.FlushIntents();
            flow.Enqueue(Intent.Down(AppLab.At(16, 10), false, flow.Version));
            flow.FlushIntents();
            Assert.That(AppLab.UnitOf(m, 0, UnitKind.Infantry).Order.Kind, Is.EqualTo(OrderKind.AttackMove));
            Assert.That(AppLab.UnitOf(m, 0, UnitKind.Archer).Order.Kind, Is.EqualTo(OrderKind.AttackMove));
        }

        [Test]
        public void TrainAndCancelFromTheHud()
        {
            var flow = AppLab.Start(Squad());
            var m = flow.Match!;
            var b = AppLab.BuildingOf(m, 0, BuildingKind.Barracks);
            AppLab.Click(flow, b.Rect.CenterUnits);
            flow.Ui(UiAction.Train, UnitKind.Archer);
            flow.Ui(UiAction.Train, UnitKind.Worker);
            flow.FlushIntents();
            Assert.That(b.Queue.Count, Is.EqualTo(1));
            Assert.That(flow.LastRejection, Is.EqualTo(Rejection.CannotTrain));
            Assert.That(flow.Log[flow.Log.Count - 1], Is.EqualTo(Messages.Reason(Rejection.CannotTrain)));
            flow.Ui(UiAction.CancelTrain, index: b.Queue.EntryId(0));
            flow.FlushIntents();
            Assert.That(b.Queue.Count, Is.Zero);
            Assert.That(m.TreasuryOf(0).Ore, Is.EqualTo(2000));

            var site = AppLab.BuildingOf(m, 0, BuildingKind.Depot);
            AppLab.Click(flow, site.Rect.CenterUnits);
            flow.Ui(UiAction.CancelFoundation);
            flow.FlushIntents();
            Assert.That(m.BuildingById(site.Id), Is.Null);
            Assert.That(flow.SelectedBuilding, Is.EqualTo(-1).Or.EqualTo(site.Id));
            flow.StepTicks(1);
            Assert.That(flow.SelectedBuilding, Is.EqualTo(-1), "無くなった建物は選択から外す");
        }

        [Test]
        public void DeadUnitsLeaveTheSelection()
        {
            var flow = AppLab.Start(AppLab.Scene(s =>
            {
                s.Units.Add((0, UnitKind.Worker, AppLab.At(10, 6)));
                s.Units.Add((1, UnitKind.Siege, AppLab.At(12, 6)));
                s.Units.Add((1, UnitKind.Infantry, AppLab.At(11, 7)));
            }));
            var w = AppLab.UnitOf(flow.Match!, 0, UnitKind.Worker);
            AppLab.Click(flow, w.Position);
            for (var i = 0; i < 400 && flow.Match!.UnitById(w.Id) != null; i++) { flow.StepTicks(1); }
            Assert.That(flow.Match!.UnitById(w.Id), Is.Null);
            Assert.That(flow.Selected, Is.Empty);
            Assert.That(flow.Log.Any(l => l == "攻撃を受けています"), Is.True);
        }

        // ---- フォーカスと版 ----

        [Test]
        public void LosingFocusPausesAndTheRefocusClickIsDropped([Values(true, false)] bool focusFirst)
        {
            var flow = AppLab.Start(Squad());
            var m = flow.Match!;
            var inf = AppLab.UnitOf(m, 0, UnitKind.Infantry);
            flow.Enqueue(Intent.Down(AppLab.At(1, 12), false, flow.Version));
            flow.FlushIntents();
            Assert.That(flow.DragStart, Is.Not.Null);
            flow.OnFocusChanged(false);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.DragStart, Is.Null, "ドラッグは捨てる");
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "フォーカスの無い間の入力は効かない");

            // ウィンドウを選び直すクリックは、復帰の通知の前後どちらに届いても 1 回だけ捨てる。
            if (focusFirst)
            {
                flow.OnFocusChanged(true);
                flow.Enqueue(Intent.Ui(UiAction.Menu, flow.Version, index: RtsFlow.PauseResume).AsMouse());
            }
            else
            {
                flow.Enqueue(Intent.Ui(UiAction.Menu, flow.Version, index: RtsFlow.PauseResume).AsMouse());
                flow.OnFocusChanged(true);
            }

            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "選び直しのクリックは捨てる");
            flow.Enqueue(Intent.Ui(UiAction.Menu, flow.Version, index: RtsFlow.PauseResume).AsMouse());
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing), "次のクリックは効く");
            AppLab.Click(flow, inf.Position);
            Assert.That(flow.Selected, Is.EqualTo(new[] { inf.Id }));
        }

        [Test]
        public void AClickPressedOnAnEarlierScreenIsDropped()
        {
            var flow = AppLab.Start(Squad());
            var inf = AppLab.UnitOf(flow.Match!, 0, UnitKind.Infantry);
            var old = flow.Version;
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            flow.Press(InputButton.Cancel);
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            flow.Enqueue(Intent.Down(inf.Position, false, old));
            flow.Enqueue(Intent.Up(inf.Position, false, old));
            flow.FlushIntents();
            Assert.That(flow.Selected, Is.Empty);
        }

        [Test]
        public void TheEnterThatStartsTheMatchDropsTheClicksQueuedBehindIt()
        {
            var flow = AppLab.Make(Squad(), cpuOn: false);
            flow.Press(InputButton.Confirm);
            flow.Enqueue(Intent.Down(AppLab.At(6, 9), false, flow.Version));
            flow.Enqueue(Intent.Up(AppLab.At(6, 9), false, flow.Version));
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Selected, Is.Empty);
        }

        // ---- 結果と再戦 ----

        [Test]
        public void DestroyingTheCpuBaseShowsTheResultAndRematchStartsFresh()
        {
            var config = new GameConfig();
            config.Base.MaxHp = 90;
            var flow = AppLab.Start(AppLab.Scene(s => s.Units.Add((0, UnitKind.Siege, AppLab.At(15, 11))), config));
            var m = flow.Match!;
            var seed = flow.MatchSeed;
            AppLab.Click(flow, AppLab.UnitOf(m, 0, UnitKind.Siege).Position);
            AppLab.Right(flow, AppLab.BuildingOf(m, 1, BuildingKind.Base).Rect.CenterUnits);
            for (var i = 0; i < 200 && flow.Screen == FlowScreen.Playing; i++) { flow.StepTicks(1); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Outcome, Is.EqualTo(Outcome.Win));
            Assert.That(flow.Stats[0].Razed, Is.EqualTo(1));
            Assert.That(m.Issue(0, Command.Stop(new[] { AppLab.UnitOf(m, 0, UnitKind.Siege).Id })), Is.EqualTo(Rejection.GameOver));
            flow.Press(InputButton.Confirm);
            flow.StepTicks(0);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(flow.Match, Is.Not.SameAs(m));
            Assert.That(flow.MatchSeed, Is.Not.EqualTo(seed), "再戦は新しいシード");
            Assert.That(flow.Selected, Is.Empty);
            Assert.That(flow.Stats[0].Razed, Is.Zero);
            Assert.That(flow.Log.Count, Is.EqualTo(1));
        }

        [Test]
        public void SettingsAreValidated()
        {
            Assert.That(new FlowSettings().Validate(), Is.Empty);
            Assert.Throws<System.ArgumentException>(() => _ = new RtsFlow(AppLab.Rules, new CpuSettings(), 1, new FlowSettings { MaxTicksPerFrame = 0 }));
        }
    }
}
