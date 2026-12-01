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
using UnityEngine.Tilemaps;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読み、マップはマスの画面の点をドラッグする、046）、
    /// 確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class AkariSceneTests
    {
        private const string SceneName = "Akari";
        private const int Y = 11;

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private AkariSettings _settings = null!;
        private AkariGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<AkariSettings>();
            AkariGame.SetOverridesForTests(5, _settings);
            _quits = 0;
            AkariGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            AkariGame.SetOverridesForTests(null, null);
            AkariGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<AkariGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private CityFlow Flow => _game.Flow;

        private AkariStage Stage => _game.Stage;

        private AkariHud Hud => _game.Hud!;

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
            yield return Frames(2);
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
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, CityFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Visible("top"), Is.True);
            Assert.That(Visible("panel"), Is.True);
            Assert.That(Visible("bottom"), Is.True);
        }

        private IEnumerator SelectTool(BuildTool tool)
        {
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Tool, (int)tool));
            Assert.That(Flow.Tool, Is.EqualTo(tool));
        }

        /// <summary>マスの画面の点を押し、終点まで動かし、離す（仮想マウスのドラッグ）。</summary>
        private IEnumerator DragCells(Vec2i from, Vec2i to, bool release = true)
        {
            yield return _mouse.Move(_game.ScreenOfCell(from.X, from.Y));
            yield return _mouse.Down(_game.ScreenOfCell(from.X, from.Y));
            yield return _mouse.Move(_game.ScreenOfCell(to.X, to.Y));
            yield return Frames(1);
            if (!release) { yield break; }
            yield return _mouse.Up(_game.ScreenOfCell(to.X, to.Y));
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private static Vec2i P(int x, int y) => new(x, y);

        private int Count(Tilemap map)
        {
            var n = 0;
            for (var y = 0; y < CityConfig.Height; y++)
            {
                for (var x = 0; x < CityConfig.Width; x++)
                {
                    if (map.GetTile(new Vector3Int(x, y, 0)) != null) { n++; }
                }
            }

            return n;
        }

        [UnityTest]
        public IEnumerator TitleHowToAndStartByClicksAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, CityFlow.TitleHowTo));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Start();
            Assert.That(Hud.PopulationText, Does.Contain("0 / 2,000"));
            Assert.That(Hud.DateText, Does.StartWith("1 年 1 月"));
        }

        [UnityTest]
        public IEnumerator DragShowsPreviewAndBuildsWithCost()
        {
            yield return Start();
            yield return SelectTool(BuildTool.Road);
            var funds = Flow.Run!.Funds;
            yield return DragCells(P(1, Y), P(10, Y), release: false);
            Assert.That(_game.Drag, Is.Not.Null);
            Assert.That(Stage.PreviewCells.Count, Is.EqualTo(10), "プレビューは置ける 10 マス");
            Assert.That(Flow.Run.Funds, Is.EqualTo(funds), "離すまで建てない");
            yield return _mouse.Up(_game.ScreenOfCell(10, Y));
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Run.Funds, Is.EqualTo(funds - 100));
            Assert.That(Stage.PreviewCells, Is.Empty);
            Assert.That(Flow.Run.Tile(5, Y).Facility, Is.EqualTo(Facility.Road));
            Assert.That(Stage.RoadMap.GetTile(new Vector3Int(5, Y, 0)), Is.EqualTo(Stage.Tiles.Road[2 | 8]), "左右につながった道路の絵");
            Assert.That(Hud.FundsText, Does.Contain(AkariHud.Money(Flow.Run.Funds)));
            Assert.That(Hud.NoticeText, Does.Contain("100 円"));
        }

        [UnityTest]
        public IEnumerator RightClickCancelsDrag()
        {
            yield return Start();
            yield return SelectTool(BuildTool.Residential);
            yield return DragCells(P(2, 3), P(5, 5), release: false);
            Assert.That(Stage.PreviewCells.Count, Is.EqualTo(12));
            yield return _mouse.Click(_game.ScreenOfCell(5, 5), right: true);
            yield return Frames(1);
            Assert.That(_game.Drag, Is.Null);
            Assert.That(Stage.PreviewCells, Is.Empty);
            yield return _mouse.Up(_game.ScreenOfCell(5, 5));
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Executed, Is.Zero, "取り消したドラッグは建てない");
        }

        [UnityTest]
        public IEnumerator UnaffordableRectangleIsRejectedAsAWhole()
        {
            _settings.City.StartFunds = 100;
            yield return LoadScene();
            yield return Start();
            yield return SelectTool(BuildTool.Commercial);
            var hash = Flow.Run!.StateHash();
            yield return DragCells(P(2, 2), P(8, 6));
            Assert.That(Flow.LastOutcome, Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
            Assert.That(Flow.Run.StateHash(), Is.EqualTo(hash));
            Assert.That(Count(Stage.ZoneMap), Is.Zero);
            Assert.That(Hud.NoticeText, Does.Contain("お金が足りません"));
            Assert.That(Hud.NoticeText, Does.Contain("700 円"));
        }

        [UnityTest]
        public IEnumerator NoPowerIconUntilPlantThenWindowsLight()
        {
            yield return Start();
            yield return Press(Key.Digit1);
            yield return DragCells(P(1, Y), P(10, Y));
            yield return Press(Key.Digit3);
            yield return DragCells(P(1, Y + 1), P(4, Y + 1));
            yield return Press(Key.Digit5);
            yield return DragCells(P(5, Y + 1), P(8, Y + 1));
            var home = new Vector3Int(2, Y + 1, 0);
            Assert.That(Stage.IconMap.GetTile(home), Is.EqualTo(Stage.Tiles.NoPower), "停電の印");
            Assert.That(Stage.ZoneMap.GetTile(home), Is.EqualTo(Stage.Tiles.Lot[Zones.Residential]));
            yield return Ticks(Flow.Rules.TicksPerMonth * 3);
            Assert.That(Flow.Run!.Tile(2, Y + 1).Level, Is.Zero, "停電の区画は育たない");

            // マウスを乗せると育たない理由が出る
            yield return _mouse.Move(_game.ScreenOfCell(2, Y + 1));
            yield return Frames(2);
            Assert.That(Hud.HoverText, Does.Contain("電気 ×"));

            yield return Press(Key.Digit6);
            yield return DragCells(P(1, Y + 2), P(1, Y + 2));
            Assert.That(Flow.Run.Connectivity.Powered(CityRules.Index(2, Y + 1)), Is.True);
            Assert.That(Stage.IconMap.GetTile(home), Is.Null, "通電で印が消える");
            Assert.That(Stage.ZoneMap.GetTile(new Vector3Int(1, Y + 2, 0)), Is.EqualTo(Stage.Tiles.Plant));
            for (var m = 0; m < 12 && Flow.Run.Tile(2, Y + 1).Level == 0; m++) { yield return Ticks(Flow.Rules.TicksPerMonth); }
            var level = Flow.Run.Tile(2, Y + 1).Level;
            Assert.That(level, Is.GreaterThan(0), "通電すると育つ");
            Assert.That(Stage.ZoneMap.GetTile(home), Is.EqualTo(Stage.Tiles.Building[AkariTileSet.BuildingIndex(Zones.Residential, level, true)]), "窓の灯った建物");
        }

        [UnityTest]
        public IEnumerator PowerOverlayFollowsKey()
        {
            yield return Start();
            yield return Press(Key.Digit1);
            yield return DragCells(P(1, Y), P(6, Y));
            yield return Press(Key.Digit3);
            yield return DragCells(P(1, Y + 1), P(6, Y + 1));
            yield return Press(Key.Digit6);
            yield return DragCells(P(1, Y + 2), P(1, Y + 2));
            Assert.That(Count(Stage.OverlayMap), Is.Zero);
            yield return Press(Key.P);
            Assert.That(Flow.PowerOverlay, Is.True);
            Assert.That(Count(Stage.OverlayMap), Is.EqualTo(6 + 4), "区画 6 と発電所 4 マス");
            yield return Press(Key.P);
            Assert.That(Count(Stage.OverlayMap), Is.Zero);
        }

        [UnityTest]
        public IEnumerator MayorWinsByMouseDragsThenReplay()
        {
            yield return Start();
            var mayor = new Mayor();
            for (var t = 0; t < 8000 && Flow.Screen == FlowScreen.Playing; t++)
            {
                foreach (var i in mayor.Next(Flow))
                {
                    Assert.That(i.Kind, Is.EqualTo(IntentKind.Drag));
                    if (Flow.Tool != i.Tool) { yield return SelectTool(i.Tool); }
                    yield return DragCells(i.From, i.To);
                }

                Flow.StepTicks(5);
                if (t % 20 == 0) { yield return Frames(1); }
            }

            mayor.Verify(Flow);
            Assert.That(mayor.Failures, Is.Empty);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            var run = Flow.Run!;
            Assert.That(run.Result, Is.EqualTo(CityOutcome.Won));
            yield return Frames(2);
            Assert.That(Visible("result"), Is.True);
            Assert.That(Hud.ResultText, Does.Contain(AkariHud.Count(run.Population)));
            Assert.That(Hud.ResultText, Does.Contain($"{run.WinMonth} か月目"));
            var serial = Flow.Serial;
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, CityFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Serial, Is.EqualTo(serial + 1));
            Assert.That(Count(Stage.ZoneMap), Is.Zero, "新しい町は区画がない");
            Assert.That(Hud.PopulationText, Does.Contain("0 / 2,000"));
        }

        [UnityTest]
        public IEnumerator PauseStopsTimeAndFocusReturnClickIsDropped()
        {
            yield return Start();
            yield return Ticks(10);
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Visible("pause"), Is.True);
            var ticks = Flow.Run!.Ticks;
            yield return Ticks(30);
            Assert.That(Flow.Run.Ticks, Is.EqualTo(ticks), "一時停止の間は進まない");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));

            // フォーカスを失うと一時停止。戻した直後のクリック（ウィンドウを選び直す）は捨てる
            Flow.OnFocusChanged(false, AkariGame.Now);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Flow.OnFocusChanged(true, AkariGame.Now);
            var resume = Hud.MenuRowBounds(FlowScreen.Paused, CityFlow.PauseResume);
            yield return _mouse.Click(_game.ScreenOfPanel(resume.center)!.Value);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻した直後のクリックは捨てる");

            // Space で時間を止めても建設はできる（フォーカスを戻した前後のクリックを捨てる間が過ぎてから）
            yield return new WaitForSecondsRealtime(0.25f);
            yield return Press(Key.Escape);
            yield return Press(Key.Space);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            Flow.Advance(AkariGame.Now + 5);
            Assert.That(Flow.Run.Ticks, Is.EqualTo(ticks));
            yield return Press(Key.Digit1);
            yield return DragCells(P(1, Y), P(3, Y));
            Assert.That(Flow.LastOutcome.Accepted, Is.True);
        }

        [UnityTest]
        public IEnumerator TitleAfterPlayLooksLikeStartup()
        {
            int Layers() => Count(Stage.RoadMap) + Count(Stage.ZoneMap) + Count(Stage.LineMap) + Count(Stage.IconMap) + Count(Stage.OverlayMap) + Count(Stage.PreviewMap);
            var startup = Layers();
            Assert.That(Count(Stage.RoadMap), Is.EqualTo(1), "起動直後は入口の道路だけ");
            yield return Start();
            yield return Press(Key.Digit1);
            yield return DragCells(P(1, Y), P(10, Y));
            yield return Press(Key.Digit3);
            yield return DragCells(P(1, Y + 1), P(4, Y + 1));
            yield return Press(Key.P);
            yield return DragCells(P(2, 3), P(5, 5), release: false);
            Assert.That(Layers(), Is.GreaterThan(startup));
            yield return Press(Key.Escape);
            Assert.That(_game.Drag, Is.Null, "Esc はドラッグの取り消し");
            yield return Press(Key.Escape);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Layers(), Is.EqualTo(startup), "タイトルへ戻った町は起動直後と同じ");
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("panel"), Is.False);
        }

        [UnityTest]
        public IEnumerator ToolKeyAndPressInSameFrameKeepEventOrder()
        {
            yield return Start();

            // 同じフレーム：住宅のキー → マップで押す → 住宅で建つ
            _keyboard.Hold(Key.Digit3);
            _mouse.QueueDown(_game.ScreenOfCell(2, 3));
            yield return null;
            _keyboard.Hold();
            yield return _mouse.Move(_game.ScreenOfCell(4, 3));
            yield return _mouse.Up(_game.ScreenOfCell(4, 3));
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Run!.Tile(3, 3).Facility, Is.EqualTo(Facility.Residential), "押す前に選んだ道具");

            // 同じフレーム：マップで押す → 工業のキー → 押した時点の住宅で建つ
            _mouse.QueueDown(_game.ScreenOfCell(2, 5));
            _keyboard.Hold(Key.Digit5);
            yield return null;
            _keyboard.Hold();
            yield return _mouse.Move(_game.ScreenOfCell(4, 5));
            yield return _mouse.Up(_game.ScreenOfCell(4, 5));
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Run.Tile(3, 5).Facility, Is.EqualTo(Facility.Residential), "押した後に選んだ道具は効かない");
            Assert.That(Flow.Tool, Is.EqualTo(BuildTool.Industrial));
        }

        [UnityTest]
        public IEnumerator ReleasingOverHudCancelsBulldoze()
        {
            yield return Start();
            yield return Press(Key.Digit1);
            yield return DragCells(P(1, Y), P(10, Y));
            yield return Press(Key.Digit0);
            yield return DragCells(P(2, Y), P(8, Y), release: false);
            Assert.That(Stage.PreviewCells.Count, Is.EqualTo(7));
            var hud = Hud.ButtonBounds(PickTarget.Speed, (int)GameSpeed.Fast);
            var over = _game.ScreenOfPanel(hud.center)!.Value;
            yield return _mouse.Up(over);
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Run!.Tile(5, Y).Facility, Is.EqualTo(Facility.Road), "HUD の上で離した撤去は取り消し");
            Assert.That(Flow.Executed, Is.EqualTo(1));
            Assert.That(Flow.DragTool, Is.Null);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Normal), "離した所のボタンも押さない");
        }

        [UnityTest]
        public IEnumerator RoadAndLineCrossTheFordToTheEast()
        {
            yield return Start();
            yield return Press(Key.Digit1);
            yield return DragCells(P(1, Y), P(1, 17));
            yield return DragCells(P(1, 17), P(30, 17));
            yield return Press(Key.Digit2);
            yield return DragCells(P(1, 17), P(30, 17));
            yield return Press(Key.Digit3);
            yield return DragCells(P(26, 18), P(28, 18));
            yield return Press(Key.Digit6);
            yield return DragCells(P(26, 19), P(26, 19));
            var east = CityRules.Index(27, 18);
            Assert.That(Flow.Run!.Connectivity.RoadLinked(CityRules.Index(28, 17)), Is.True, "浅瀬を渡った道路は入口とつながる");
            Assert.That(Flow.Run.Connectivity.RoadAccess(east), Is.True);
            Assert.That(Flow.Run.Connectivity.Powered(east), Is.True);
            Assert.That(Stage.RoadMap.GetTile(new Vector3Int(22, 17, 0)), Is.Not.Null, "浅瀬の上の道路が描かれる");
        }

        [UnityTest]
        public IEnumerator QuitFromTitle()
        {
            yield return Press(Key.UpArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.QuitRequested, Is.True);
            yield return null;
            Assert.That(_quits, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator MonthEndAndRenderStayFast()
        {
            // 区画が 150 を超えた町で、月の境目の Tick と描画の時間を測る（Mono・バッチ実行の目安。描画は全マスの番号の計算を含む）
            var rules = CityRules.Create(new CityConfig { GoalPopulation = 1_000_000 });
            yield return Start();
            var month = new List<double>();
            var plain = new List<double>();
            var sw = new Stopwatch();
            var probe = new CityRun(rules, 7);
            for (var i = 0; i < 20_000 && probe.Connectivity.Zones < 150 && !probe.Finished; i++)
            {
                if (probe.Ticks % 5 == 0 && Mayor.Decide(probe, MayorStrategy.Balanced) is { } cmd) { probe.Build(cmd.Tool, cmd.From, cmd.To); }
                probe.Tick();
            }

            Assert.That(probe.Connectivity.Zones, Is.GreaterThanOrEqualTo(150));
            for (var i = 0; i < 900 && !probe.Finished; i++)
            {
                var monthEnd = probe.TickInMonth == rules.TicksPerMonth - 1;
                sw.Restart();
                probe.Tick();
                sw.Stop();
                (monthEnd ? month : plain).Add(sw.Elapsed.TotalMilliseconds);
            }

            var render = new List<double>();
            for (var i = 0; i < 60; i++)
            {
                sw.Restart();
                _game.Render();
                sw.Stop();
                render.Add(sw.Elapsed.TotalMilliseconds);
                yield return null;
            }

            double P95(List<double> v) => v.OrderBy(x => x).ElementAt((int)(v.Count * 0.95));
            Debug.Log($"[Perf] 区画 {probe.Connectivity.Zones}：月の境目 p95 {P95(month):F3} ms（{month.Count}）・ふつうの Tick p95 {P95(plain):F4} ms・描画 p95 {P95(render):F3} ms");
            Assert.That(month.Count, Is.GreaterThanOrEqualTo(20));
            Assert.That(P95(month), Is.LessThan(5.0));
            Assert.That(P95(render), Is.LessThan(10.0));
        }
    }
}
