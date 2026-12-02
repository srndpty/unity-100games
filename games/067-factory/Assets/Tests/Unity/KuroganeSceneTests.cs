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
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読み、建設はマスの画面の点をドラッグする、046）、
    /// 確かめたい処理をテスト側から呼ばない（013）。描画は Core の状態と照合する。
    /// </summary>
    public sealed class KuroganeSceneTests
    {
        private const string SceneName = "Kurogane";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private KuroganeSettings _settings = null!;
        private KuroganeGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<KuroganeSettings>();
            KuroganeGame.SetOverridesForTests(_settings);
            _quits = 0;
            KuroganeGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            KuroganeGame.SetOverridesForTests(null);
            KuroganeGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<KuroganeGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private FactoryFlow Flow => _game.Flow;

        private KuroganeStage View => _game.Stage;

        private KuroganeHud Hud => _game.Hud!;

        private FactoryMap Map => Flow.Rules.Map;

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

        private IEnumerator Ticks(int ticks)
        {
            Flow.StepTicks(ticks);
            yield return Frames(2);
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            Flow.FlushIntents();
            yield return Frames(1);
        }

        private IEnumerator ClickPanel(Rect bounds)
        {
            yield return Frames(1);
            Assert.That(bounds.width, Is.GreaterThan(0f), "見えている");
            yield return _mouse.Click(_game.ScreenOfPanel(bounds.center)!.Value);
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private IEnumerator Start()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, FactoryFlow.TitleStart));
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

        /// <summary>命令を人と同じ入力（道具の札のクリック・R・ドラッグ）で送る。</summary>
        private IEnumerator Send(FactoryCommand c)
        {
            if (Flow.Tool != c.Building) { yield return ClickPanel(Hud.ButtonBounds(PickTarget.Tool, (int)c.Building)); }
            while (Flow.PlaceDir != c.Dir) { yield return Press(Key.R); }
            var executed = Flow.Executed;
            yield return Drag(c.A, c.Kind == CommandKind.Place ? c.A : c.B);
            Assert.That(Flow.Executed, Is.EqualTo(executed + 1), $"{c} が送られる");
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command, Is.EqualTo(c));
            Assert.That(Flow.LastOutcome.Accepted, Is.True, $"{c} {Flow.LastOutcome}");
        }

        /// <summary>描いている建物と物が Core と一致する（建物の数・位置、物の数）。</summary>
        private void AssertStageMatches()
        {
            var run = Flow.Run!;
            var buildings = 0;
            var items = 0;
            for (var cell = 0; cell < Map.CellCount; cell++)
            {
                var b = run.BuildingAt(cell);
                if (b == null) { continue; }
                var center = KuroganeLayout.CellCenter(Map, cell);
                Assert.That(Vector3.Distance(View.Buildings.CenterOf(buildings), center), Is.LessThan(1e-4f), $"建物 {buildings} の位置");
                buildings++;
                items += b.Kind switch
                {
                    BuildingKind.Belt => b.BeltItems.Count,
                    BuildingKind.Splitter => b.Held == null ? 0 : 1,
                    _ => (b.Making == null ? 0 : 1) + Mathf.Min(2, b.Output.Count),
                };
            }

            Assert.That(View.Buildings.Count, Is.EqualTo(buildings));
            Assert.That(View.Items.Count, Is.EqualTo(items));
        }

        // ---- 画面の流れ ----

        [UnityTest]
        public IEnumerator TitleHowToAndStartByClickAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            Assert.That(View.Buildings.Count, Is.Zero);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, FactoryFlow.TitleHowTo));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Start();
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped), "止まった状態で始まる");
            Assert.That(Hud.DeliveredText, Is.EqualTo($"納品 0 / {Flow.Rules.Target}"));
            Assert.That(Hud.BottleneckText, Does.Contain("動かすと計測が始まります"), "動かす前はボトルネックを決めない");
            yield return Press(Key.Space);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Normal));
            yield return Press(Key.F2);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Fast));
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Speed, (int)GameSpeed.Stopped));
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            yield return Press(Key.Tab);
            Assert.That(Flow.Overlay, Is.True);
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, FactoryFlow.TitleQuit));
            Assert.That(_quits, Is.EqualTo(1));
        }

        // ---- 建設と撤去 ----

        [UnityTest]
        public IEnumerator BeltDragShowsPreviewThenPlacesAnLShape()
        {
            yield return Start();
            var from = C(2, 8);
            var to = C(8, 9);
            yield return Drag(from, to, release: false);
            var preview = Flow.Preview(to)!.Value;
            Assert.That(preview.Command, Is.EqualTo(FactoryCommand.PlaceBelts(from, to, true, Dir.Right)));
            Assert.That(Hud.HintText, Is.EqualTo("離すとコンベヤを並べる"));
            var path = BeltPath.Cells(Map, from, to, true, Dir.Right);
            Assert.That(View.Marks.Count, Is.EqualTo((path.Count * 2) + 1), "緑のマスと影の建物がマスごとに 2 つ、マウスの枠が 1 つ");
            Assert.That(View.Marks.ColorOf(0), Is.EqualTo(KuroganeStage.PreviewOk));
            Assert.That(Flow.Run!.CountOf(BuildingKind.Belt), Is.Zero, "離すまで置かない");

            yield return _mouse.Up(_game.ScreenOfCell(to), MouseButton.Left);
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.LastOutcome.Accepted, Is.True);
            foreach (var (cell, dir) in path)
            {
                var b = Flow.Run.BuildingAt(cell);
                Assert.That(b, Is.Not.Null);
                Assert.That(b!.Kind, Is.EqualTo(BuildingKind.Belt));
                Assert.That(b.Dir, Is.EqualTo(dir));
            }

            AssertStageMatches();
        }

        [UnityTest]
        public IEnumerator ToolButtonRotateKeyAndClickPlaceAMachine()
        {
            yield return Start();
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Tool, (int)BuildingKind.Miner));
            Assert.That(Flow.Tool, Is.EqualTo(BuildingKind.Miner));
            Assert.That(Hud.ToolText(2), Is.EqualTo($"3 採掘機 0/{Flow.Rules.MaxMiners}"));
            yield return Press(Key.R);
            Assert.That(Flow.PlaceDir, Is.EqualTo(Dir.Down));

            // 床の上は拒否されて赤いプレビューと理由
            yield return _mouse.Move(_game.ScreenOfCell(C(8, 4)));
            yield return Frames(1);
            Assert.That(Hud.HintText, Does.Contain(FactoryFlow.RejectText(Reject.NotOre)));
            Assert.That(View.Marks.ColorOf(0), Is.EqualTo(KuroganeStage.PreviewNg));
            yield return Drag(C(8, 4), C(8, 4));
            Assert.That(Flow.LastOutcome, Is.EqualTo(Outcome.Fail(Reject.NotOre)));
            Assert.That(Hud.NoticeText, Is.EqualTo(FactoryFlow.RejectText(Reject.NotOre)));
            Assert.That(Flow.Run!.CountOf(BuildingKind.Miner), Is.Zero);

            yield return Drag(C(2, 11), C(2, 11));
            var miner = Flow.Run.BuildingAt(C(2, 11));
            Assert.That(miner, Is.Not.Null);
            Assert.That(miner!.Kind, Is.EqualTo(BuildingKind.Miner));
            Assert.That(miner.Dir, Is.EqualTo(Dir.Down));
            Assert.That(Hud.ToolText(2), Is.EqualTo($"3 採掘機 1/{Flow.Rules.MaxMiners}"));
            Assert.That(Hud.DetailText, Does.StartWith("採掘機（↓）（2, 11）"), "マウスの下の建物の中身");
            AssertStageMatches();
        }

        [UnityTest]
        public IEnumerator RightDragRemovesAndReleaseOverHudCancels()
        {
            yield return Start();
            yield return Drag(C(2, 8), C(9, 8));
            Assert.That(Flow.Run!.CountOf(BuildingKind.Belt), Is.EqualTo(8));

            // HUD（右の表）の上で離すと取り消し
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(3, 8)));
            yield return _mouse.Down(_game.ScreenOfCell(C(3, 8)), MouseButton.Right);
            Flow.FlushIntents();
            var side = Hud.Root.Q("side").worldBound;
            var overHud = _game.ScreenOfPanel(side.center)!.Value;
            yield return _mouse.MoveKeeping(overHud);
            yield return _mouse.Up(overHud, MouseButton.Right);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Executed, Is.EqualTo(1), "HUD の上で離した撤去は送らない");

            // 右ドラッグで矩形を撤去
            yield return Drag(C(3, 8), C(5, 9), MouseButton.Right);
            Assert.That(Flow.LastOutcome.Accepted, Is.True);
            Assert.That(Flow.Run.CountOf(BuildingKind.Belt), Is.EqualTo(5));
            Assert.That(Flow.Run.BuildingAt(C(4, 8)), Is.Null);
            AssertStageMatches();

            // ドラッグ中の Esc は取り消しで、一時停止にしない
            yield return Drag(C(2, 4), C(6, 4), release: false);
            yield return Press(Key.Escape);
            Assert.That(Flow.DragCell, Is.EqualTo(-1));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            yield return _mouse.Up(_game.ScreenOfCell(C(6, 4)), MouseButton.Left);
            Flow.FlushIntents();
            Assert.That(Flow.Run.BuildingAt(C(4, 4)), Is.Null);
        }

        // ---- 描画と計測 ----

        [UnityTest]
        public IEnumerator FirstMouseButtonOwnsTheDrag()
        {
            yield return Start();
            yield return Drag(C(6, 6), C(6, 6));
            Assert.That(Flow.Run!.BuildingAt(C(6, 6)), Is.Not.Null);
            var before = Flow.Executed;

            // 別のフレーム：左で引き始め、押したまま右を押して離しても、左のコンベヤだけが置かれ、右の撤去にならない
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(6, 4)));
            yield return _mouse.Down(_game.ScreenOfCell(C(6, 4)), MouseButton.Left);
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(6, 6)));
            yield return _mouse.Down(_game.ScreenOfCell(C(6, 6)), MouseButton.Right);
            Flow.FlushIntents();
            Assert.That((Flow.DragCell, Flow.DragButton), Is.EqualTo((C(6, 4), PointerButton.Left)), "右の押下で上書きしない");
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(9, 4)));
            yield return _mouse.Up(_game.ScreenOfCell(C(9, 4)), MouseButton.Left);
            yield return _mouse.MoveKeeping(_game.ScreenOfCell(C(6, 6)));
            yield return _mouse.Up(_game.ScreenOfCell(C(6, 6)), MouseButton.Right);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Executed, Is.EqualTo(before + 1));
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command.Kind, Is.EqualTo(CommandKind.PlaceBelts));
            Assert.That(Flow.Run.CountOf(BuildingKind.Belt), Is.EqualTo(5));
            Assert.That(Flow.Run.BuildingAt(C(6, 6)), Is.Not.Null, "右を離しても撤去しない");

            // 同じフレーム：右で撤去を始めて左を押し、左・右の順に離しても、右の撤去だけ
            _mouse.Queue(_game.ScreenOfCell(C(6, 4)), MouseButton.Right, true);
            _mouse.Queue(_game.ScreenOfCell(C(2, 8)), MouseButton.Left, true);
            yield return null;
            _mouse.Queue(_game.ScreenOfCell(C(2, 8)), MouseButton.Left, false);
            _mouse.Queue(_game.ScreenOfCell(C(9, 4)), MouseButton.Right, false);
            yield return null;
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Executed, Is.EqualTo(before + 2));
            Assert.That(Flow.Log[Flow.Log.Count - 1].Command.Kind, Is.EqualTo(CommandKind.Remove));
            Assert.That(Flow.Run.BuildingAt(C(2, 8)), Is.Null, "左を離しても置かない");
            Assert.That(Flow.Run.CountOf(BuildingKind.Belt), Is.EqualTo(1), "(6,4)〜(9,4) だけを撤去した");
            Assert.That(Flow.DragCell, Is.EqualTo(-1));
            AssertStageMatches();
        }

        [UnityTest]
        public IEnumerator BottleneckAndItemsAreDrawnFromCore()
        {
            yield return Start();
            foreach (var c in Blueprints.Commands(Map, Blueprints.Plan.OneAssembler)) { yield return Send(c); }
            yield return Press(Key.Space);
            yield return Press(Key.Tab);
            var run = Flow.Run!;
            for (var i = 0; i < 3000 && !(run.Ticks >= 720 && run.Report() is { Reason: BottleneckReason.CapacityLimited, Bottleneck: Stage.Assemble }); i++) { Flow.StepTicks(1); }
            yield return Frames(2);
            Assert.That(_game.Report!.Bottleneck, Is.EqualTo(Stage.Assemble));
            Assert.That(Hud.BottleneckText, Does.StartWith("ボトルネック：組立"));
            Assert.That(Hud.BottleneckText.Contains("可能性", StringComparison.Ordinal), Is.True, "能力の不足は断定しない");

            // どの工程もあまり動いていないときは工程を名指しせず、つなぎ方を確かめるよう案内する（台数を足すとは言わない）
            var idle = KuroganeHud.DescribeBottleneck(new FactoryReport(_game.Report.Stages, null, BottleneckReason.FlowLimited));
            Assert.That(idle.Contains("つなぎ方", StringComparison.Ordinal), Is.True, idle);
            Assert.That(idle.Contains("台数", StringComparison.Ordinal), Is.False, idle);
            Assert.That(Hud.StageText(Stage.Assemble), Does.StartWith("◀ 組立\t1\t"));
            Assert.That(Hud.StageText(Stage.MineIron), Does.StartWith("採掘（鉄）\t3\t"));
            AssertStageMatches();

            // 組立機に橙の枠、詰まったコンベヤに赤（重ね表示）
            var colors = Enumerable.Range(0, View.Marks.Count).Select(View.Marks.ColorOf).ToList();
            Assert.That(colors, Has.Member(KuroganeStage.BottleneckFrame));
            Assert.That(colors.Any(c => c.r == KuroganeStage.Blocked.r && c.g == KuroganeStage.Blocked.g && c.a < 255), Is.True, "滞留の赤");

            // コンベヤの物の位置は Core の位置から（補間しない）
            for (var cell = 0; cell < Map.CellCount; cell++)
            {
                if (run.BuildingAt(cell) is not { Kind: BuildingKind.Belt } belt || belt.BeltItems.Count == 0) { continue; }
                var expected = (Vector2)KuroganeLayout.CellCenter(Map, cell) + (KuroganeLayout.Vector(belt.Dir) * KuroganeStage.BeltOffset(belt.BeltItems[0].Position));
                var found = Enumerable.Range(0, View.Items.Count).Any(q => Vector2.Distance(View.Items.CenterOf(q), expected) < 1e-4f);
                Assert.That(found, Is.True, $"マス {cell} の先頭の物");
            }

            // Tab で重ね表示を消すと赤が消える
            yield return Press(Key.Tab);
            colors = Enumerable.Range(0, View.Marks.Count).Select(View.Marks.ColorOf).ToList();
            Assert.That(colors.Any(c => c.r == KuroganeStage.Blocked.r && c.g == KuroganeStage.Blocked.g && c.a < 255), Is.False);
        }

        [UnityTest]
        public IEnumerator ForemanPlanWithVirtualMouseWinsAndAgainStartsEmpty()
        {
            yield return Start();
            var plan = Blueprints.Commands(Map, Blueprints.Plan.Balanced);
            foreach (var c in plan) { yield return Send(c); }
            yield return Press(Key.Space);
            var run = Flow.Run!;
            for (var i = 0; i < 5000 && Flow.Screen == FlowScreen.Playing; i++) { Flow.StepTicks(1); }
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(run.Result, Is.EqualTo(FactoryOutcome.Won));
            Assert.That(run.WonAt, Is.EqualTo(Playability.Simulate(Flow.Rules, Blueprints.Plan.Balanced).Ticks), "Core に直接組んだときと同じ");
            Assert.That(Visible("result"), Is.True);
            Assert.That(Hud.ResultText, Does.Contain($"製品 {Flow.Rules.Target} 個を納品"));
            Assert.That(Hud.ResultText, Does.Contain(KuroganeHud.StarText(3)));

            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, FactoryFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Run, Is.Not.SameAs(run));
            Assert.That(View.Buildings.Count, Is.Zero, "前の試合の建物を描かない");
            Assert.That(View.Items.Count, Is.Zero);
            Assert.That(Hud.DeliveredText, Is.EqualTo($"納品 0 / {Flow.Rules.Target}"));
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = (View.Buildings.Count, View.Items.Count, View.Marks.Count);
            yield return Start();
            foreach (var c in Blueprints.Commands(Map, Blueprints.Plan.OneAssembler).Take(12)) { yield return Send(c); }
            yield return Press(Key.Space);
            yield return Ticks(300);
            Assert.That(View.Items.Count, Is.GreaterThan(0));
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            var ticks = Flow.Run!.Ticks;
            Flow.Step(100);
            Assert.That(Flow.Run.Ticks, Is.EqualTo(ticks), "一時停止の間は進まない");
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Paused, FactoryFlow.PauseTitle));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((View.Buildings.Count, View.Items.Count, View.Marks.Count), Is.EqualTo(startup));
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
        }

        [UnityTest]
        public IEnumerator FocusLossPausesAndRegainClickIsDropped()
        {
            yield return Start();
            _game.SendMessage("OnApplicationFocus", false);
            yield return Frames(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            _game.SendMessage("OnApplicationFocus", true);
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "戻ったら Esc で再開");
            Assert.That(Flow.Executed, Is.Zero);
        }

        /// <summary>比を合わせた工場が回っている間の 1 フレームの描画（Stage・HUD・計測）を計る。性能の記録用（README）。</summary>
        [UnityTest]
        public IEnumerator RenderCostWithAFullFactory()
        {
            yield return Start();
            var run = Flow.Run!;
            // 準備：操縦役で組んで 600 Tick 動かす（ここは計らない）
            var foreman = new Foreman(Blueprints.Commands(Map, Blueprints.Plan.Balanced));
            for (var i = 0; i < 400 && !foreman.Finished; i++)
            {
                foreman.Act(Flow);
                Flow.Step(1);
            }

            Assert.That(foreman.Failures, Is.Empty);
            Flow.StepTicks(600);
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

            Assert.That(View.Items.Count, Is.GreaterThan(10), $"物が流れている間を計る（Tick {Flow.Run!.Ticks}、建物 {View.Buildings.Count}）");
            ticks.Sort();
            frames.Sort();
            var tick95 = ticks[(int)(ticks.Count * 0.95)];
            var frame95 = frames[(int)(frames.Count * 0.95)];
            Debug.Log($"[KuroganePerf] 建物 {View.Buildings.Count}・物 {View.Items.Count}・印 {View.Marks.Count}：Tick p95 {tick95:0.0000} ms、描画（計測・Stage・HUD）p95 {frame95:0.000} ms（{frames.Count} フレーム）");
            Assert.That(frame95, Is.LessThan(8.0), "1 フレームの描画");
        }
    }
}
