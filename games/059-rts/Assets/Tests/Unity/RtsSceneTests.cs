#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Game.App;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
using Space = Game.Core.Space;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読む、046）、確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class RtsSceneTests
    {
        private const string SceneName = "Rts";

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private RtsSettings _settings = null!;
        private RtsGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<RtsSettings>();
            _settings.FinishTicks = 5;
            RtsGame.SetOverridesForTests(3, _settings);
            _quits = 0;
            RtsGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            RtsGame.SetOverridesForTests(null, null);
            RtsGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<RtsGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private RtsFlow Flow => _game.Flow;

        private VisualElement Hud => _game.Hud!.Root;

        private bool Visible(string name) => Hud.Q(name).resolvedStyle.display == DisplayStyle.Flex;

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
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>パネルの点を画面の点にする（RtsGame.PanelPoint の逆。拡縮と平行移動を 2 点から求める）。</summary>
        private Vector2 ScreenOfPanel(Vector2 panel)
        {
            var p = Hud.panel;
            var o = RuntimePanelUtils.ScreenToPanel(p, Vector2.zero);
            var a = RuntimePanelUtils.ScreenToPanel(p, new Vector2(100f, 100f));
            var down = new Vector2((panel.x - o.x) * 100f / (a.x - o.x), (panel.y - o.y) * 100f / (a.y - o.y));
            return new Vector2(down.x, Screen.height - down.y);
        }

        /// <summary>マウスで HUD のボタンを押して 1 Tick 進める。</summary>
        private IEnumerator ClickButton(string name)
        {
            yield return Frames(1);
            var center = _game.Hud!.ButtonCenter(name);
            Assert.That(center, Is.Not.Null, $"ボタン {name} が見えている");
            yield return _mouse.Click(ScreenOfPanel(center!.Value));
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        /// <summary>面の点をマウスでクリックして 1 Tick 進める。</summary>
        private IEnumerator ClickBoard(Vec2i p, bool right = false)
        {
            var screen = _game.ScreenOf(p);
            Assert.That(_game.BoardPointAt(screen), Is.Not.Null, $"{p} が画面で押せる");
            yield return _mouse.Click(screen, right);
            Flow.StepTicks(1);
            yield return Frames(2);
        }

        private IEnumerator StartMatch()
        {
            yield return ClickButton("title-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        private Building Base(int side) => Flow.Match!.Buildings.First(b => b.Side == side && b.Kind == BuildingKind.Base);

        private List<Unit> Workers(int side) => Flow.Match!.Units.Where(u => u.Side == side && u.Kind == UnitKind.Worker).ToList();

        // ---- 画面 ----

        [UnityTest]
        public IEnumerator TitleShowsTheMapAndStartsWithAClick()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("side"), Is.False);
            Assert.That(_game.Stage.UnitRenderers.Count(r => r.enabled), Is.EqualTo(8), "タイトルの飾りの面に作業員 8 人");
            Assert.That(_game.Stage.NodeRenderers.All(r => r.enabled), Is.True);
            yield return StartMatch();
            Assert.That(Visible("title"), Is.False);
            Assert.That(Visible("side"), Is.True);
            Assert.That(Visible("top"), Is.True);
            Assert.That(Hud.Q<Label>("resources").text, Does.Contain("4 / 10"));
        }

        [UnityTest]
        public IEnumerator BoxSelectWithTheMouseThenRightClickMoves()
        {
            yield return StartMatch();
            var hq = Base(RtsFlow.Human);
            var workers = Workers(RtsFlow.Human);
            var a = new Vec2i((hq.Rect.Right * Space.Cell) + 2600, (hq.Rect.Y * Space.Cell) - 1800);
            var b = new Vec2i((hq.Rect.X * Space.Cell) + 400, (hq.Rect.Top * Space.Cell) + 200);
            yield return _mouse.Down(_game.ScreenOf(a));
            _mouse.Move(_game.ScreenOf(b));
            Flow.StepTicks(1);
            yield return Frames(2);
            Assert.That(Flow.DragStart, Is.Not.Null, "ドラッグの途中");
            Assert.That(_game.Stage.Box.enabled, Is.True, "箱選択の枠を描く");
            yield return _mouse.Up(_game.ScreenOf(b));
            Flow.StepTicks(1);
            yield return Frames(2);
            Assert.That(Flow.Selected, Is.EquivalentTo(workers.Select(w => w.Id)));
            Assert.That(_game.Stage.Rings.Count(r => r.enabled), Is.EqualTo(4), "選んだ 4 人に輪");
            Assert.That(_game.Stage.Box.enabled, Is.False);
            Assert.That(Hud.Q<Label>("selection").text, Does.StartWith("4"));

            var goal = Space.Center(14, 12);
            yield return ClickBoard(goal, right: true);
            Assert.That(workers.All(w => w.Order.Kind == OrderKind.Move), Is.True, "右クリックで移動");
            var before = workers.Select(w => w.Position).ToArray();
            yield return Ticks(40);
            Assert.That(workers.Select(w => w.Position), Is.Not.EqualTo(before));
            for (var i = 0; i < workers.Count; i++)
            {
                var slot = System.Array.IndexOf(_game.Stage.DrawnUnits, workers[i].Id);
                Assert.That(slot, Is.GreaterThanOrEqualTo(0));
                var drawn = _game.Stage.UnitRenderers[slot].transform.localPosition;
                Assert.That(Vector3.Distance(drawn, RtsLayout.World(workers[i].Position)), Is.LessThan(0.01f), "その Tick の位置を描く（Alpha = 1）");
            }
        }

        [UnityTest]
        public IEnumerator RightClickOnOreGathersAndTheWorkerDeposits()
        {
            yield return StartMatch();
            var w = Workers(RtsFlow.Human)[0];
            yield return ClickBoard(w.Position);
            Assert.That(Flow.Selected, Is.EqualTo(new[] { w.Id }));
            var node = Flow.Match!.Nodes.Where(n => n.Kind == ResourceKind.Ore).OrderBy(n => Vec2i.DistanceSquared(n.Rect.CenterUnits, w.Position)).First();
            yield return ClickBoard(node.Rect.CenterUnits, right: true);
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Gather));
            var ore = Flow.Match!.TreasuryOf(RtsFlow.Human).Ore;
            for (var i = 0; i < 40 && Flow.Match!.TreasuryOf(RtsFlow.Human).Ore <= ore; i++) { yield return Ticks(10); }
            Assert.That(Flow.Match!.TreasuryOf(RtsFlow.Human).Ore, Is.GreaterThan(ore), "掘って納める");
        }

        [UnityTest]
        public IEnumerator BuildingADepotWithTheKeyShowsTheGhostAndPaysOnce()
        {
            yield return StartMatch();
            var w = Workers(RtsFlow.Human)[0];
            yield return ClickBoard(w.Position);
            yield return Press(Key.V);
            Assert.That(Flow.Mode, Is.EqualTo(PointerMode.Place));
            var site = new CellRect(11, 13, 2, 2);
            _game.HoverOverride = site.CenterUnits;
            yield return Frames(2);
            Assert.That(_game.Stage.Ghost.enabled, Is.True, "配置の影");
            Assert.That(_game.Stage.Ghost.color.g, Is.GreaterThan(_game.Stage.Ghost.color.r), "置ける所は緑");
            _game.HoverOverride = null;
            yield return ClickBoard(site.CenterUnits);
            Assert.That(w.Order.Kind, Is.EqualTo(OrderKind.Build));
            Assert.That((w.Order.CellX, w.Order.CellY), Is.EqualTo((11, 13)));
            var ore = Flow.Match!.TreasuryOf(RtsFlow.Human).Ore;
            for (var i = 0; i < 60 && !Flow.Match!.Buildings.Any(b => b.Kind == BuildingKind.Depot); i++) { yield return Ticks(5); }
            var depot = Flow.Match!.Buildings.First(b => b.Kind == BuildingKind.Depot);
            Assert.That(Flow.Match!.TreasuryOf(RtsFlow.Human).Ore, Is.EqualTo(ore - 75));
            var slot = Flow.Match!.Buildings.ToList().IndexOf(depot);
            Assert.That(_game.Stage.BuildingRenderers[slot].enabled, Is.True);
            Assert.That(_game.Stage.BuildingRenderers[slot].color.a, Is.LessThan(1f), "基礎は半透明");
            for (var i = 0; i < 100 && !depot.Complete; i++) { yield return Ticks(5); }
            Assert.That(depot.Complete, Is.True);
            Assert.That(_game.Stage.BuildingRenderers[slot].color.a, Is.EqualTo(1f));
            Assert.That(Flow.Match!.TreasuryOf(RtsFlow.Human).Payments, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator TrainAndCancelWithHudButtons()
        {
            yield return StartMatch();
            var hq = Base(RtsFlow.Human);
            yield return ClickBoard(hq.Rect.CenterUnits);
            Assert.That(Flow.SelectedBuilding, Is.EqualTo(hq.Id));
            var ore = Flow.Match!.TreasuryOf(RtsFlow.Human).Ore;
            yield return ClickButton("train-worker");
            yield return ClickButton("train-worker");
            Assert.That(hq.Queue.Count, Is.EqualTo(2));
            Assert.That(Visible("queue-1"), Is.True);
            yield return ClickButton("queue-1");
            Assert.That(hq.Queue.Count, Is.EqualTo(1));
            Assert.That(Flow.Match!.TreasuryOf(RtsFlow.Human).Ore, Is.EqualTo(ore - 50));
            yield return Ticks(Flow.Rules.TrainTicks(UnitKind.Worker) + 2);
            Assert.That(Workers(RtsFlow.Human).Count, Is.EqualTo(5));
        }

        // ---- 一時停止・フォーカス・タイトルへ ----

        [UnityTest]
        public IEnumerator PauseStopsTheClockAndTheRefocusClickIsDropped()
        {
            yield return StartMatch();
            yield return Ticks(10);
            var tick = Flow.Match!.Tick;
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            yield return Ticks(20);
            Assert.That(Flow.Match!.Tick, Is.EqualTo(tick));
            _game.SendMessage("OnApplicationFocus", false);
            _game.SendMessage("OnApplicationFocus", true);
            yield return ClickButton("pause-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "ウィンドウを選び直すクリックは捨てる");
            yield return ClickButton("pause-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            yield return Ticks(5);
            Assert.That(Flow.Match!.Tick, Is.EqualTo(tick + 6), "再開のクリックの Tick と 5 Tick");
        }

        [UnityTest]
        public IEnumerator BackToTitleLooksLikeStartup()
        {
            var startup = Snapshot();
            yield return StartMatch();
            var w = Workers(RtsFlow.Human)[0];
            yield return ClickBoard(w.Position);
            yield return ClickBoard(Space.Center(15, 10), right: true);
            yield return Ticks(200);
            Assert.That(Snapshot(), Is.Not.EqualTo(startup));
            yield return Press(Key.Escape);
            Assert.That(Flow.Selected, Is.Empty, "Esc は先に選択を外す");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return ClickButton("pause-1");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Frames(2);
            Assert.That(Snapshot(), Is.EqualTo(startup), "タイトルの面は起動直後と同じ");
            Assert.That(_game.Stage.Rings.Count(r => r.enabled), Is.Zero);
            Assert.That(_game.Stage.Ghost.enabled || _game.Stage.Box.enabled, Is.False);
        }

        private string Snapshot()
        {
            var s = new System.Text.StringBuilder();
            foreach (var r in _game.Stage.UnitRenderers.Where(r => r.enabled)) { s.Append(r.transform.localPosition).Append(';'); }
            foreach (var r in _game.Stage.BuildingRenderers.Where(r => r.enabled)) { s.Append(r.transform.localPosition).Append(';'); }
            s.Append(_game.Stage.NodeRenderers.Count(r => r.enabled));
            return s.ToString();
        }

        // ---- 通し ----

        [UnityTest]
        public IEnumerator ThePilotWinsThroughTheSceneAndRematchStartsFresh()
        {
            // 操縦役は早く攻める組（現行の CPU に 12 戦 12 勝、README の戦略の比較）で、実シーンの入力の経路だけで CPU の本拠地を壊す。
            var pilot = new Pilot(CpuSettings.EarlyAttack());
            yield return StartMatch();
            var serial = Flow.MatchSerial;
            for (var frame = 0; frame < 2000 && Flow.Screen == FlowScreen.Playing; frame++)
            {
                for (var i = 0; i < 20 && Flow.Screen == FlowScreen.Playing; i++)
                {
                    pilot.Drive(Flow, Flow.Enqueue);
                    Flow.StepTicks(1);
                }

                _game.Render();
                yield return null;
                Assert.That(_game.Stage.Overflow, Is.Zero);
            }

            for (var i = 0; i < 20 && Flow.Screen == FlowScreen.Playing; i++) { yield return Ticks(1); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Flow.Outcome, Is.EqualTo(Outcome.Win));
            yield return Frames(2);
            Assert.That(Visible("result"), Is.True);
            Assert.That(Hud.Q<Label>("outcome").text, Is.EqualTo("勝利！"));
            yield return ClickButton("result-0");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.MatchSerial, Is.EqualTo(serial + 1));
            Assert.That(Flow.Match!.Tick, Is.LessThanOrEqualTo(1));
            Assert.That(Flow.Selected, Is.Empty);
        }

        // ---- 計測 ----

        /// <summary>草地の面で両陣営 <paramref name="count"/> / 2 体ずつが攻撃移動でぶつかる試合。</summary>
        private static System.Func<int, Match> Crowd(int count) => seed =>
        {
            var lines = new List<string>();
            for (var i = 0; i < 22; i++) { lines.Add(new string('.', 40)); }
            var setup = new MatchSetup { Map = MapData.Parse(lines), StartingWorkers = false, Ore = new[] { 0, 0 }, Wood = new[] { 0, 0 } };
            setup.Buildings.Add((0, BuildingKind.Base, 1, 1, true));
            setup.Buildings.Add((1, BuildingKind.Base, 36, 18, true));
            for (var i = 0; i < count / 2; i++)
            {
                var kind = (UnitKind)(1 + (i % 3));
                setup.Units.Add((0, kind, Space.Center(6 + (i % 10), 5 + (i / 10))));
                setup.Units.Add((1, kind, Space.Center(33 - (i % 10), 16 - (i / 10))));
            }

            return Match.Custom(GameRules.Default, setup, seed);
        };

        [UnityTest]
        public IEnumerator FrameTimeWithManyUnitsIsMeasured([Values(100, 200)] int count)
        {
            Flow.MatchFactory = Crowd(count);
            Flow.CpuEnabled = false;
            yield return StartMatch();
            var m = Flow.Match!;
            m.Issue(0, Command.AttackMove(m.Units.Where(u => u.Side == 0).Select(u => u.Id), Space.Center(30, 16)));
            m.Issue(1, Command.AttackMove(m.Units.Where(u => u.Side == 1).Select(u => u.Id), Space.Center(9, 5)));
            var step = new List<double>();
            var draw = new List<double>();
            var sw = new Stopwatch();
            for (var frame = 0; frame < 300 && !m.IsOver; frame++)
            {
                sw.Restart();
                Flow.StepTicks(1);
                sw.Stop();
                step.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                _game.Render();
                sw.Stop();
                draw.Add(sw.Elapsed.TotalMilliseconds);
                Assert.That(_game.Stage.Overflow, Is.Zero, "置き場が足りる");
                yield return null;
            }

            step.Sort();
            draw.Sort();
            string P(List<double> x, int q) => x[(x.Count - 1) * q / 100].ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
            Debug.Log($"[Perf] ユニット {count}：Tick（Core と Flow）p50 {P(step, 50)} ms・p95 {P(step, 95)} ms、描画（Stage と HUD）p50 {P(draw, 50)} ms・p95 {P(draw, 95)} ms（{step.Count} フレーム、{Screen.width}×{Screen.height}）");
            Assert.That(double.Parse(P(step, 95), System.Globalization.CultureInfo.InvariantCulture) + double.Parse(P(draw, 95), System.Globalization.CultureInfo.InvariantCulture), Is.LessThan(16.7), "1 フレーム（60fps）に収まる");
        }

        [UnityTest]
        public IEnumerator DrawingTheStageAllocatesNothing()
        {
            Flow.MatchFactory = Crowd(200);
            Flow.CpuEnabled = false;
            yield return StartMatch();
            Flow.StepTicks(5);
            _game.enabled = false;
            var title = Match.Create(GameRules.Default, 59);
            using var recorder = global::Unity.Profiling.ProfilerRecorder.StartNew(global::Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame");
            for (var i = 0; i < 5; i++) { yield return null; }
            var idle = new List<long>();
            for (var i = 0; i < 30; i++)
            {
                yield return null;
                idle.Add(recorder.LastValue);
            }

            var drawn = new List<long>();
            for (var i = 0; i < 30; i++)
            {
                for (var k = 0; k < 10; k++) { _game.Stage.Show(Flow, title, Space.Center(10, 10)); }
                yield return null;
                drawn.Add(recorder.LastValue);
            }

            // 計測の仕組みが割り当てを見つけられることを先に確かめる（027）。
            var probe = new List<long>();
            for (var i = 0; i < 5; i++)
            {
                _ = new byte[4096];
                yield return null;
                probe.Add(recorder.LastValue);
            }

            _game.enabled = true;
            Debug.Log($"[Perf] Stage.Show ×10 のフレームの GC 割り当て：最大 {drawn.Max()} B（何もしないフレームの最大 {idle.Max()} B、4096 B を割り当てたフレームの最小 {probe.Min()} B）");
            Assert.That(probe.Min(), Is.GreaterThanOrEqualTo(4096), "計測が割り当てを見つける");
            Assert.That(drawn.Max(), Is.LessThanOrEqualTo(idle.Max() + 64), "描画は割り当てない");
        }
    }
}
