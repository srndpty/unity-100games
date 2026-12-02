#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using Object = UnityEngine.Object;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読み、指示はマスの画面の点をドラッグする、046）、
    /// 確かめたい処理をテスト側から呼ばない（013）。描画は Core の状態と照合する。
    /// シーンは実行ごとに別のシードで試合を作るので、偶然の出来事を待たず、必ず起きる場面と Core の状態との照合で確かめる。
    /// </summary>
    public sealed class HidamariSceneTests
    {
        private const string SceneName = "Hidamari";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private HidamariSettings _settings = null!;
        private HidamariGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<HidamariSettings>();
            HidamariGame.SetOverridesForTests(_settings);
            _quits = 0;
            HidamariGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            HidamariGame.SetOverridesForTests(null);
            HidamariGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<HidamariGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private ColonyFlow Flow => _game.Flow;

        private HidamariStage View => _game.Stage;

        private HidamariHud Hud => _game.Hud!;

        private ColonyMap Map => Flow.Rules.Map;

        private int C(int x, int y) => Map.CellOf(x, y);

        private bool Visible(string name) => Hud.Root.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        private IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++)
            {
                _game.Render();
                yield return null;
            }
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.FlushIntents();
            yield return Frames(1);
        }

        private IEnumerator ClickPanel(Rect bounds, bool right = false)
        {
            yield return Frames(1);
            Assert.That(bounds.width, Is.GreaterThan(0f), "見えている");
            yield return _mouse.Click(_game.ScreenOfPanel(bounds.center)!.Value, right);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private IEnumerator Start()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, ColonyFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Visible("top"), Is.True);
            Assert.That(Visible("bottom"), Is.True);
            Assert.That(Visible("side"), Is.True);
        }

        /// <summary>マス <paramref name="from"/> の画面の点を押し、<paramref name="to"/> まで動かし、離す（仮想マウスのドラッグ）。</summary>
        private IEnumerator Drag(int from, int to, MouseButton button = MouseButton.Left, bool release = true)
        {
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(from));
            yield return _mouse.Down(_game.ScreenOfCell(from), button);
            Flow.FlushIntents();
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(to));
            yield return Frames(1);
            if (!release) { yield break; }
            yield return _mouse.Up(_game.ScreenOfCell(to), button);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private static Key ToolKey(ToolKind tool) => tool switch
        {
            ToolKind.Chop => Key.C,
            ToolKind.Floor => Key.Digit0,
            _ => Key.Digit1 + ((int)tool - 1),
        };

        /// <summary>命令を人と同じ入力（道具のキー・ドラッグ）で送る。</summary>
        private IEnumerator Send(ColonyCommand c)
        {
            var tool = c.Kind == CommandKind.Chop ? ToolKind.Chop : (ToolKind)c.Structure;
            if (Flow.Tool != tool) { yield return Press(ToolKey(tool)); }
            Assert.That(Flow.Tool, Is.EqualTo(tool));
            var executed = Flow.Executed;
            yield return Drag(c.A, c.B);
            Assert.That(Flow.Executed, Is.EqualTo(executed + 1), $"{c} が送られる");
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command, Is.EqualTo(c));
            Assert.That(Flow.LastOutcome.Accepted, Is.True, $"{c} {Flow.LastOutcome}");
        }

        private IEnumerator SendPlan()
        {
            foreach (var o in Plans.Orders(Map, Plans.Plan.Straight)) { yield return Send(o.Command); }
        }

        /// <summary>描いている設備・物・住民・夜が Core と一致する（四角形の数と、住民の体の位置）。</summary>
        private void AssertStageMatches()
        {
            var run = Flow.Run!;
            var structures = 0;
            var things = 0;
            var night = 0;
            for (var cell = 0; cell < Map.CellCount; cell++)
            {
                var kind = run.StructureAt(cell);
                if (kind != StructureKind.None) { structures += run.IsBuilt(cell) ? 1 : 2; }
                if (run.TreeAt(cell) || (kind == StructureKind.Field && run.Planted(cell))) { things++; }
                var (item, count) = run.PileAt(cell);
                if (item != ItemKind.None && count > 0) { things++; }
                if (run.IsNight && !run.LitByTorch(cell)) { night++; }
            }

            for (var i = 0; i < run.ColonistCount; i++)
            {
                var c = run.ColonistAt(i);
                things += i == Flow.Selected ? 1 : 0;
                if (!c.Alive)
                {
                    things++;
                    continue;
                }

                things++;
                if (c.CarryItem != ItemKind.None && c.CarryCount > 0) { things++; }
                if (c.Sleeping || c.Hunger < run.Rules.StarvingBelow) { things++; }

                // 体はちょうど Core の位置（今のマスから次のマスへ歩いた割合。補間しない）
                var at = HidamariLayout.ColonistPosition(Map, c);
                var found = Enumerable.Range(0, View.Things.Count).Any(q => Vector2.Distance(View.Things.CenterOf(q), at) < 1e-4f
                    && View.Things.ColorOf(q).Equals(HidamariStage.ColonistColors[i]));
                Assert.That(found, Is.True, $"{c.Name} の体");
            }

            Assert.That(View.Structures.Count, Is.EqualTo(structures), "設備");
            Assert.That(View.Things.Count, Is.EqualTo(things), "物と住民");
            Assert.That(View.Night.Count, Is.EqualTo(night), "夜の暗がり");
        }

        // ---- 画面の流れ ----

        [UnityTest]
        public IEnumerator TitleHowToAndStartByClickAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            Assert.That(View.Things.Count, Is.Zero);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, ColonyFlow.TitleHowTo));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Start();
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped), "止まった状態で始まる");
            Assert.That(Hud.DayText, Is.EqualTo($"1 日目 / {Flow.Rules.Days}"));
            Assert.That(Hud.StockText, Is.EqualTo($"食事 {Flow.Rules.InitialMeals}　作物 0　木材 {Flow.Run!.Stock(ItemKind.Wood)}"));
            AssertStageMatches();
            yield return Press(Key.Space);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Normal));
            yield return Press(Key.F2);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Fast));
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Speed, (int)GameSpeed.Stopped));
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            yield return Press(Key.Tab);
            Assert.That(Flow.Selected, Is.EqualTo(1));
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Colonist, 2));
            Assert.That(Flow.Selected, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, ColonyFlow.TitleQuit));
            Assert.That(_quits, Is.EqualTo(1));
        }

        // ---- 指示 ----

        [UnityTest]
        public IEnumerator FieldDragShowsPreviewThenPlaces()
        {
            yield return Start();
            yield return Press(Key.Digit5);
            Assert.That(Flow.Tool, Is.EqualTo(ToolKind.Field));
            var from = C(6, 7);
            var to = C(13, 9);
            yield return Drag(from, to, release: false);
            var preview = Flow.Preview(to)!.Value;
            Assert.That(preview.Command, Is.EqualTo(ColonyCommand.Place(StructureKind.Field, from, to)));
            Assert.That(Hud.HintText, Is.EqualTo("離すと畑を作る"));
            Assert.That(View.Marks.Count, Is.EqualTo((8 * 3) + 1), "緑のマスが 24、マウスの枠が 1");
            Assert.That(View.Marks.ColorOf(0), Is.EqualTo(HidamariStage.PreviewOk));
            Assert.That(Flow.Run!.StructureAt(from), Is.EqualTo(StructureKind.None), "離すまで置かない");

            yield return _mouse.Up(_game.ScreenOfCell(to), MouseButton.Left);
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.LastOutcome.Accepted, Is.True);
            for (var y = 7; y <= 9; y++)
            {
                for (var x = 6; x <= 13; x++) { Assert.That(Flow.Run.StructureAt(C(x, y)), Is.EqualTo(StructureKind.Field)); }
            }

            Assert.That(Hud.NoticeText, Is.EqualTo("畑を作りました"));
            AssertStageMatches();
        }

        [UnityTest]
        public IEnumerator RejectedPlacementShowsReason()
        {
            yield return Start();
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Tool, (int)ToolKind.Field));
            Assert.That(Flow.Tool, Is.EqualTo(ToolKind.Field));

            // 草地の上の畑は拒否されて赤いプレビューと理由
            yield return _mouse.Move(_game.ScreenOfCell(C(22, 12)));
            yield return Frames(1);
            Assert.That(Hud.HintText, Does.Contain(Texts.RejectText(Reject.NotSoil)));
            Assert.That(View.Marks.ColorOf(0), Is.EqualTo(HidamariStage.PreviewNg));
            yield return Drag(C(22, 12), C(22, 12));
            Assert.That(Flow.LastOutcome, Is.EqualTo(Outcome.Fail(Reject.NotSoil)));
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.RejectText(Reject.NotSoil)));
            Assert.That(Flow.Run!.StructureAt(C(22, 12)), Is.EqualTo(StructureKind.None));

            // マウスの下の説明
            yield return _mouse.Move(_game.ScreenOfCell(C(8, 8)));
            yield return Frames(1);
            Assert.That(Hud.DetailText, Is.EqualTo("（8, 8） 肥沃な土（畑を作れます）"));
        }

        [UnityTest]
        public IEnumerator RightDragCancelsAndReleaseOverHudCancels()
        {
            yield return Start();
            yield return Send(ColonyCommand.Place(StructureKind.Stockpile, C(14, 11), C(16, 13)));

            // HUD（右の札）の上で離すと取り消し
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(15, 12)));
            yield return _mouse.Down(_game.ScreenOfCell(C(15, 12)), MouseButton.Right);
            Flow.FlushIntents();
            var side = Hud.Root.Q("side").worldBound;
            var overHud = _game.ScreenOfPanel(side.center)!.Value;
            yield return _mouse.MoveKeeping(overHud);
            yield return _mouse.Up(overHud, MouseButton.Right);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Executed, Is.EqualTo(1), "HUD の上で離した取消は送らない");

            // 右ドラッグで矩形を取り消す
            yield return Drag(C(15, 12), C(16, 13), MouseButton.Right);
            Assert.That(Flow.LastOutcome.Accepted, Is.True);
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command, Is.EqualTo(ColonyCommand.Cancel(C(15, 12), C(16, 13))));
            Assert.That(Flow.Run!.StructureAt(C(15, 12)), Is.EqualTo(StructureKind.None));
            Assert.That(Flow.Run.StructureAt(C(14, 11)), Is.EqualTo(StructureKind.Stockpile));
            AssertStageMatches();

            // ドラッグ中の Esc は取り消しで、一時停止にしない
            yield return Drag(C(20, 4), C(22, 4), release: false);
            yield return Press(Key.Escape);
            Assert.That(Flow.DragCell, Is.EqualTo(-1));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            yield return _mouse.Up(_game.ScreenOfCell(C(22, 4)), MouseButton.Left);
            Flow.FlushIntents();
            Assert.That(Flow.Run.StructureAt(C(21, 4)), Is.EqualTo(StructureKind.None));
        }

        [UnityTest]
        public IEnumerator FirstMouseButtonOwnsTheDrag()
        {
            yield return Start();
            yield return Send(ColonyCommand.Place(StructureKind.Stockpile, C(20, 4), C(20, 4)));
            var before = Flow.Executed;

            // 別のフレーム：左で引き始め、押したまま右を押して離しても、左の置き場だけが作られ、右の取消にならない
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(22, 4)));
            yield return _mouse.Down(_game.ScreenOfCell(C(22, 4)), MouseButton.Left);
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(20, 4)));
            yield return _mouse.Down(_game.ScreenOfCell(C(20, 4)), MouseButton.Right);
            Flow.FlushIntents();
            Assert.That((Flow.DragCell, Flow.DragButton), Is.EqualTo((C(22, 4), PointerButton.Left)), "右の押下で上書きしない");
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(23, 5)));
            yield return _mouse.Up(_game.ScreenOfCell(C(23, 5)), MouseButton.Left);
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(20, 4)));
            yield return _mouse.Up(_game.ScreenOfCell(C(20, 4)), MouseButton.Right);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Executed, Is.EqualTo(before + 1));
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command, Is.EqualTo(ColonyCommand.Place(StructureKind.Stockpile, C(22, 4), C(23, 5))));
            Assert.That(Flow.Run!.StructureAt(C(20, 4)), Is.EqualTo(StructureKind.Stockpile), "右を離しても取り消さない");

            // 同じフレーム：右で取消を始めて左を押し、左・右の順に離しても、右の取消だけ
            _mouse.Queue(_game.ScreenOfCell(C(20, 4)), MouseButton.Right, true);
            _mouse.Queue(_game.ScreenOfCell(C(26, 8)), MouseButton.Left, true);
            yield return null;
            _mouse.Queue(_game.ScreenOfCell(C(26, 8)), MouseButton.Left, false);
            _mouse.Queue(_game.ScreenOfCell(C(22, 4)), MouseButton.Right, false);
            yield return null;
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Executed, Is.EqualTo(before + 2));
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command, Is.EqualTo(ColonyCommand.Cancel(C(20, 4), C(22, 4))));
            Assert.That(Flow.Run.StructureAt(C(26, 8)), Is.EqualTo(StructureKind.None), "左を離しても置かない");
            Assert.That(Flow.Run.StructureAt(C(20, 4)), Is.EqualTo(StructureKind.None));
            Assert.That(Flow.Run.StructureAt(C(23, 5)), Is.EqualTo(StructureKind.Stockpile), "取消の矩形の外は残る");
            Assert.That(Flow.DragCell, Is.EqualTo(-1));
        }

        [UnityTest]
        public IEnumerator PriorityTableClicksCycleFromShownValue()
        {
            yield return Start();
            var mina = Flow.Run!.ColonistAt(1);
            var value = (1 * Kinds.JobCount) + (int)JobKind.Haul;
            var before = mina.PriorityOf(JobKind.Haul);
            Assert.That(Hud.PriorityText(1, JobKind.Haul), Is.EqualTo(HidamariHud.PriorityLabel(before)));
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Priority, value));
            Assert.That(mina.PriorityOf(JobKind.Haul), Is.EqualTo((before + 1) % 5));
            Assert.That(Hud.PriorityText(1, JobKind.Haul), Is.EqualTo(HidamariHud.PriorityLabel((before + 1) % 5)));
            Assert.That(Hud.NoticeText, Does.StartWith($"{mina.Name}の運搬を"));

            // 右クリックで 1 つ戻す
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Priority, value), right: true);
            Assert.That(mina.PriorityOf(JobKind.Haul), Is.EqualTo(before));

            // 「しない」まで送ると、その仕事は候補に出ても選ばれない（効用は Core から）
            for (var i = 0; mina.PriorityOf(JobKind.Haul) != 0 && i < 5; i++) { yield return ClickPanel(Hud.ButtonBounds(PickTarget.Priority, value)); }
            Assert.That(Hud.PriorityText(1, JobKind.Haul), Is.EqualTo("しない"));
        }

        // ---- 住民の札と描画 ----

        [UnityTest]
        public IEnumerator ColonistCardShowsCoreReasonCandidatesAndLog()
        {
            yield return Start();
            yield return SendPlan();
            yield return Press(Key.Space);
            Flow.StepTicks(900);
            yield return Frames(2);
            for (var id = 0; id < ColonyConfig.ColonistCount; id++)
            {
                if (Flow.Selected != id) { yield return ClickPanel(Hud.ButtonBounds(PickTarget.Colonist, id)); }
                var c = Flow.Run!.ColonistAt(id);
                Assert.That(Hud.NeedsText, Does.StartWith($"空腹 {Texts.Percent(c.Hunger)}　休息 {Texts.Percent(c.Rest)}"));
                Assert.That(Hud.ActionText, Does.StartWith($"行動：{Texts.ActionName(c.Action)}"));
                var start = c.Log.Last(e => !e.IsEnd);
                Assert.That(Hud.ReasonText, Is.EqualTo("理由：" + Texts.StartText(start)));
                Assert.That(Hud.LogText(0), Does.EndWith(Texts.EntryText(c.Log[c.Log.Count - 1])), "記録は新しい順");

                // 候補は効用の高い順。先頭が選ばれた行動
                var best = c.LastCandidates.OrderByDescending(k => k.Utility).ThenBy(k => k.Action).First();
                Assert.That(Hud.CandidateText(0), Does.Contain($"{Texts.ActionName(best.Action)}　効用 {best.Utility}"));
            }

            AssertStageMatches();
        }

        [UnityTest]
        public IEnumerator NightDarkensUnlitCellsAndTorchKeepsLight()
        {
            yield return Start();
            yield return SendPlan();
            yield return Press(Key.Space);
            var run = Flow.Run!;
            for (var i = 0; i < 5000 && !(run.IsNight && run.IsBuilt(C(10, 10))); i++) { Flow.StepTicks(1); }
            yield return Frames(2);
            Assert.That(run.IsNight && run.IsBuilt(C(10, 10)), Is.True, "たいまつが建って夜になる");
            Assert.That(Hud.ClockText, Does.StartWith("夜"));
            Assert.That(run.LitByTorch(C(10, 10)), Is.True);
            Assert.That(run.LitByTorch(C(30, 20)), Is.False);
            AssertStageMatches();
            Assert.That(View.Night.Count, Is.LessThan(Map.CellCount), "たいまつの周りは暗くしない");
        }

        [UnityTest]
        public IEnumerator StraightPlanWithVirtualMouseWinsAndAgainStartsFresh()
        {
            yield return Start();
            yield return SendPlan();
            yield return Press(Key.Space);
            var run = Flow.Run!;
            for (var i = 0; i < 400 && Flow.Screen == FlowScreen.Playing; i++) { Flow.StepTicks(100); }
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(run.Result, Is.EqualTo(ColonyOutcome.Won));
            Assert.That(run.StateHash(), Is.EqualTo(Playability.Simulate(Flow.Rules, Plans.Plan.Straight, Flow.Seed).Hash), "Core に直接出したときと同じ");
            Assert.That(Visible("result"), Is.True);
            Assert.That(Hud.ResultText, Does.Contain($"{Flow.Rules.Days} 日を生き延びた"));

            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, ColonyFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Run, Is.Not.SameAs(run));
            Assert.That(Flow.Run!.Tick, Is.Zero);
            Assert.That(View.Structures.Count, Is.Zero, "前の試合の設備を描かない");
            Assert.That(Hud.DayText, Is.EqualTo($"1 日目 / {Flow.Rules.Days}"));
            AssertStageMatches();
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = (View.Structures.Count, View.Things.Count, View.Night.Count, View.Marks.Count);
            yield return Start();
            yield return SendPlan();
            yield return Press(Key.Space);
            Flow.StepTicks(3000);
            yield return Frames(2);
            Assert.That(View.Structures.Count, Is.GreaterThan(0));
            Assert.That(View.Night.Count, Is.GreaterThan(0), "夜の暗がりも描いてから戻る");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            var tick = Flow.Run!.Tick;
            Flow.Step(100);
            Assert.That(Flow.Run.Tick, Is.EqualTo(tick), "一時停止の間は進まない");
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, ColonyFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((View.Structures.Count, View.Things.Count, View.Night.Count, View.Marks.Count), Is.EqualTo(startup));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
        }

        [UnityTest]
        public IEnumerator FocusLossPausesAndResumesByHand()
        {
            yield return Start();
            _game.SendMessage("OnApplicationFocus", false);
            yield return Frames(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _game.SendMessage("OnApplicationFocus", true);
            Assert.That(Flow.AcceptsPointerAt(HidamariGame.Now), Is.False, "戻った直後のクリック（ウィンドウを選び直すクリック）は捨てる");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "戻ったら Esc で再開");
            Assert.That(Flow.Executed, Is.Zero);
        }

        /// <summary>素直な計画が回っている間の Tick と 1 フレームの描画（Stage・HUD）を計る。性能の記録用（README）。</summary>
        [UnityTest]
        public IEnumerator RenderCostWithABusyColony()
        {
            yield return Start();
            yield return SendPlan();
            yield return Press(Key.Space);
            Flow.StepTicks(6000);
            var ticks = new List<double>();
            var frames = new List<double>();
            var sw = new Stopwatch();
            for (var i = 0; i < 300 && Flow.Screen == FlowScreen.Playing; i++)
            {
                sw.Restart();
                Flow.StepTicks(1);
                ticks.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                _game.Render();
                frames.Add(sw.Elapsed.TotalMilliseconds);
                yield return null;
            }

            Assert.That(View.Structures.Count, Is.GreaterThan(20), $"設備が建った後を計る（Tick {Flow.Run!.Tick}）");
            ticks.Sort();
            frames.Sort();
            var tick95 = ticks[(int)(ticks.Count * 0.95)];
            var frame95 = frames[(int)(frames.Count * 0.95)];
            Debug.Log($"[HidamariPerf] 設備 {View.Structures.Count}・物 {View.Things.Count}・夜 {View.Night.Count}・印 {View.Marks.Count}：Tick p95 {tick95:0.0000} ms、描画（Stage・HUD）p95 {frame95:0.000} ms（{frames.Count} フレーム）");
            Assert.That(frame95, Is.LessThan(8.0), "1 フレームの描画");
        }
    }
}
