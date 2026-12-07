#nullable enable
using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、運行の Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（信号は灯の画面の点、HUD はパネルの座標の要素の位置）、確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class TansenSceneTests
    {
        private const string SceneName = "Tansen";
        private const int FirstSeed = 7501;

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private TansenSettings _settings = null!;
        private TansenGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<TansenSettings>();
            TansenGame.SetOverridesForTests(FirstSeed, _settings);
            _quits = 0;
            TansenGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            TansenGame.SetOverridesForTests(null, null);
            TansenGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<TansenGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private DispatchFlow Flow => _game.Flow;

        private RailRun Run => Flow.Run!;

        private TansenStage Stage => _game.Stage;

        private TansenHud Hud => _game.Hud!;

        private IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++) { yield return null; }
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            yield return Frames(2);
        }

        private IEnumerator ClickScreen(Vector2 screen, bool right = false)
        {
            yield return _mouse.Click(screen, right);
            yield return Frames(2);
        }

        private IEnumerator ClickMenu(int row)
        {
            yield return Frames(1);
            var at = _game.ScreenOfMenuRow(row);
            Assert.That(at, Is.Not.Null, "メニューの行が見えている");
            yield return ClickScreen(at!.Value);
        }

        private IEnumerator ClickSignal(int signal, bool shift = false)
        {
            if (shift)
            {
                _keyboard.Hold(Key.LeftShift);
                yield return null;
            }

            yield return _mouse.Click(_game.ScreenOfSignal(signal));
            if (shift) { _keyboard.Hold(); }
            yield return Frames(2);
        }

        /// <summary>タイトルの「はじめる」→ 遊び方を Enter で閉じて運行へ。</summary>
        private IEnumerator Begin()
        {
            yield return ClickMenu(DispatchFlow.TitleStart);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Running));
        }

        /// <summary>Tick をテストから進める（実時間は止めてある）。描画も Tick ごとに行う。</summary>
        private void StepUntil(System.Func<bool> done, int max = 5000)
        {
            for (var i = 0; i < max && !done(); i++)
            {
                Flow.StepTick();
                _game.Render();
            }

            Assert.That(done(), Is.True, "条件に届かない");
        }

        /// <summary>色の一致。LineRenderer の色は 8 ビットの Gradient に丸めて保存されるので、1/255 の差を許す。</summary>
        private static bool Same(Color a, Color b) => Mathf.Abs(a.r - b.r) < 0.003f && Mathf.Abs(a.g - b.g) < 0.003f && Mathf.Abs(a.b - b.b) < 0.003f && Mathf.Abs(a.a - b.a) < 0.003f;

        /// <summary>セクション・信号・列車の描画が Core の状態と一致するか（一致すれば null）。</summary>
        private string? DrawMismatch()
        {
            var layout = Flow.Layout;
            var run = Run;
            for (var s = 0; s < layout.SectionCount; s++)
            {
                var expected = run.IsOccupied(s) ? TansenStage.OccupiedColor : run.OwnerOf(s) >= 0 ? TansenStage.ReservedColor : TansenStage.FreeColor;
                var pending = false;
                for (var g = 0; g < layout.SignalCount; g++)
                {
                    if (run.PendingAt(g) >= 0 && layout.RouteAt(run.PendingAt(g)).Sections.Contains(s)) { pending = true; }
                }

                if (!run.IsOccupied(s) && run.OwnerOf(s) < 0 && pending) { expected = TansenStage.PendingColor; }
                if (!Same(Stage.Sections[s].startColor, expected)) { return $"Tick {run.Tick} セクション {layout.SectionAt(s).Name} の色 {Stage.Sections[s].startColor} ≠ {expected}"; }
            }

            for (var g = 0; g < layout.SignalCount; g++)
            {
                var exit = layout.RoutesFrom(g).Count == 0;
                var lamp = exit ? TansenStage.ExitLamp : run.AspectOf(g) == Aspect.Proceed ? TansenStage.ProceedLamp : TansenStage.StopLamp;
                if (!Same(Stage.Lamps[g].color, lamp)) { return $"Tick {run.Tick} 信号 {layout.SignalAt(g).Name} の灯"; }
            }

            var points = new Vector3[TansenStage.MaxTrainPoints];
            for (var t = 0; t < RailConfig.MaxTrains; t++)
            {
                var running = t < run.TrainCount && run.TrainAt(t).Phase == TrainPhase.Running && run.TrainAt(t).Body.Count > 0;
                if (Stage.Trains[t].enabled != running || Stage.Heads[t].enabled != running) { return $"Tick {run.Tick} 列車 {t} の表示"; }
                if (!running) { continue; }
                var n = TansenStage.BodyPoints(layout, run.TrainAt(t), points);
                if (Stage.Trains[t].positionCount != n) { return $"Tick {run.Tick} 列車 {t} の点の数"; }
                for (var i = 0; i < n; i++)
                {
                    if ((Stage.Trains[t].GetPosition(i) - points[i]).sqrMagnitude > 1e-6f) { return $"Tick {run.Tick} 列車 {t} の点 {i}"; }
                }

                // 先頭は時刻表の頭のセクションの上にある
                var head = TansenStage.HitSection(layout, Stage.Heads[t].transform.position);
                if (head < 0) { return $"Tick {run.Tick} 列車 {t} の先頭が線路の上にない"; }
            }

            return null;
        }

        [UnityTest]
        public IEnumerator ClickingAStartSignalShowsDestinationsAndTheDestinationSetsTheRoute()
        {
            yield return Begin();
            StepUntil(() => Run.SignalAhead(0) >= 0);
            var start = Run.SignalAhead(0);
            yield return ClickSignal(start);
            Assert.That(Flow.SelectedSignal, Is.EqualTo(start));
            Assert.That(Stage.Rings[start].enabled, Is.True);
            Assert.That(Same(Stage.Rings[start].color, TansenStage.SelectedRing), Is.True, "始点は黄の輪");
            var route = Flow.Layout.RouteAt(Flow.Layout.RoutesFrom(start)[0]);
            foreach (var r in Flow.Layout.RoutesFrom(start))
            {
                var to = Flow.Layout.RouteAt(r).To;
                Assert.That(Stage.Rings[to].enabled && Same(Stage.Rings[to].color, TansenStage.CandidateRing), Is.True, "行き先の候補は水色の輪");
            }

            yield return ClickSignal(route.To);
            Assert.That(Run.RouteSetAt(start), Is.EqualTo(route.Id), "クリックで進路が開く");
            Assert.That(Flow.SelectedSignal, Is.EqualTo(-1));
            foreach (var s in route.Sections) { Assert.That(Same(Stage.Sections[s].startColor, TansenStage.ReservedColor), Is.True, "予約したセクションは緑"); }
            Assert.That(Same(Stage.Lamps[start].color, TansenStage.ProceedLamp), Is.True, "信号が進行");
            Assert.That(_game.NoticeGood, Is.True);
            Assert.That(Hud.NoticeText, Is.EqualTo(_game.Notice).And.Not.Empty);

            // 右クリックで取り消す（列車がまだ入っていない）
            yield return ClickScreen(_game.ScreenOfSignal(start), right: true);
            Assert.That(Run.RouteSetAt(start), Is.EqualTo(-1), "右クリックで取り消す");
            Assert.That(Same(Stage.Lamps[start].color, TansenStage.StopLamp), Is.True);
            Assert.That(DrawMismatch(), Is.Null);
        }

        [UnityTest]
        public IEnumerator AConflictShowsTheReasonAndShiftClickQueuesTheRoute()
        {
            yield return Begin();
            var pilot = new Dispatcher(Flow);
            var route = -1;
            for (var i = 0; i < 2000 && route < 0; i++)
            {
                var sent = pilot.Sent;
                pilot.Step();
                Flow.Advance(double.NaN);
                if (pilot.Sent == sent && pilot.Sent == pilot.Verified && Run.Tick >= Showcase.ConflictFrom) { route = Showcase.BlockedRoute(Run, Showcase.ConflictTrain); }
                if (route < 0) { Flow.StepTick(); }
            }

            Assert.That(route, Is.GreaterThanOrEqualTo(0), "競合の場面に届く");
            var r = Flow.Layout.RouteAt(route);
            var expected = Texts.RouteAnswer(Run, route, Run.CheckRoute(route));
            if (Flow.SelectedSignal != r.From) { yield return ClickSignal(r.From); }
            yield return ClickSignal(r.To);
            Assert.That(Run.RouteSetAt(r.From), Is.EqualTo(-1), "競合する進路は開かない");
            Assert.That(Hud.NoticeText, Is.EqualTo(expected), "拒否の理由が HUD に出る");
            Assert.That(_game.NoticeGood, Is.False);

            if (Flow.SelectedSignal != r.From) { yield return ClickSignal(r.From); }
            yield return ClickSignal(r.To, shift: true);
            Assert.That(Run.PendingAt(r.From), Is.EqualTo(route), "Shift ＋ クリックで待ちに積む");
            Assert.That(Same(Stage.Rings[r.From].color, TansenStage.PendingRing) && Stage.Rings[r.From].enabled, Is.True, "待ちの信号は橙の輪");
            Assert.That(DrawMismatch(), Is.Null);

            // 解放で開く
            StepUntil(() => Run.RouteSetAt(r.From) == route);
            Assert.That(Stage.Rings[r.From].enabled, Is.False);
            Assert.That(DrawMismatch(), Is.Null);
        }

        [UnityTest]
        public IEnumerator EveryTickOfAPilotRunIsDrawnAsCoreSaysAndTheResultShowsTheGrade()
        {
            yield return Begin();
            var pilot = new Dispatcher(Flow);
            for (var i = 0; i < 4000 && Flow.Screen == FlowScreen.Running; i++)
            {
                pilot.Step();
                Flow.Advance(double.NaN);
                if (Flow.Screen != FlowScreen.Running) { break; }
                Flow.StepTick();
                _game.Render();
                if (Flow.Screen == FlowScreen.Running)
                {
                    var m = DrawMismatch();
                    Assert.That(m, Is.Null, m);
                }
            }

            pilot.Finish();
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Run.Status, Is.EqualTo(RunStatus.Won));
            Assert.That(Hud.OutcomeText, Does.Contain(Texts.Grade(Grade.Of(Run))));
            Assert.That(Hud.Root.Q("result").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
        }

        [UnityTest]
        public IEnumerator ADeadlockEndsTheRunAndNamesTheStuckTrains()
        {
            yield return Begin();
            var forgetful = new Dispatcher(Flow, Showcase.Forget(Showcase.ForgetStation));
            var sentInto = false;
            for (var i = 0; i < 4000 && Flow.Screen == FlowScreen.Running; i++)
            {
                var sent = forgetful.Sent;
                forgetful.Step();
                Flow.Advance(double.NaN);
                if (!sentInto && forgetful.Sent == sent && forgetful.Sent == forgetful.Verified)
                {
                    var route = Showcase.CarelessRoute(Run);
                    if (route >= 0)
                    {
                        var r = Flow.Layout.RouteAt(route);
                        if (Flow.SelectedSignal != r.From) { yield return ClickSignal(r.From); }
                        yield return ClickSignal(r.To);
                        Assert.That(Run.RouteSetAt(r.From), Is.EqualTo(route), "連動は単線へ送る進路を受け付ける");
                        sentInto = true;
                    }
                }

                if (Flow.Screen == FlowScreen.Running) { Flow.StepTick(); }
            }

            forgetful.Finish();
            yield return Frames(2);
            Assert.That(sentInto, Is.True);
            Assert.That(Run.Status, Is.EqualTo(RunStatus.Deadlock));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Hud.OutcomeDetailText + Hud.OutcomeText, Does.Contain(Texts.Outcome(Run)));
            for (var t = 0; t < Run.TrainCount; t++) { Assert.That(Texts.Outcome(Run), Does.Contain(Texts.Train(Run, t))); }

            Assert.That(Hud.DelayText, Does.Contain("敗北").And.Not.Contain("★"), "負けたら星を出さない");

            // 結果の枠は路線より上に収まり、立ち往生した列車を隠さない
            var box = Hud.Root.Q("result-box").worldBound;
            Assert.That(box.height, Is.GreaterThan(100f));
            Assert.That(box.yMax, Is.LessThanOrEqualTo(TansenLayout.FieldTopFromTop(_game.ViewCamera.aspect) + 0.5f), "結果の枠が路線に重ならない");
            for (var r = 0; r < DispatchFlow.ResultItems; r++) { Assert.That(Hud.MenuRowBounds(FlowScreen.Result, r).width, Is.GreaterThan(100f), "結果の項目が潰れていない"); }
        }

        [UnityTest]
        public IEnumerator KeysPauseHaltAndChangeTheSpeed()
        {
            yield return Begin();
            yield return Press(Key.Digit3);
            Assert.That(Flow.SpeedIndex, Is.EqualTo(2));
            Assert.That(Hud.ButtonBounds(PickTarget.Speed, 2).width, Is.GreaterThan(0f));
            yield return Press(Key.Space);
            Assert.That(Flow.Halted, Is.True);
            yield return Press(Key.Space);
            Assert.That(Flow.Halted, Is.False);
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            yield return ClickMenu(DispatchFlow.PauseResume);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Running));

            // HUD のボタンでも速さを変える
            var at = _game.ScreenOfButton(PickTarget.Speed, 0);
            Assert.That(at, Is.Not.Null);
            yield return ClickScreen(at!.Value);
            Assert.That(Flow.SpeedIndex, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator ReturningToTheTitleLooksLikeAFreshStart()
        {
            var lamps = new Color[Stage.Lamps.Length];
            for (var g = 0; g < lamps.Length; g++) { lamps[g] = Stage.Lamps[g].color; }
            var title = Hud.Root.Q("title").resolvedStyle.display;
            yield return Begin();
            var pilot = new Dispatcher(Flow);
            for (var i = 0; i < 400; i++)
            {
                pilot.Step();
                Flow.Advance(double.NaN);
                Flow.StepTick();
            }

            yield return Press(Key.Escape);
            yield return ClickMenu(DispatchFlow.PauseTitle);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Frames(2);
            for (var s = 0; s < Stage.Sections.Length; s++) { Assert.That(Same(Stage.Sections[s].startColor, TansenStage.FreeColor), Is.True, "セクションは空きの色"); }
            for (var g = 0; g < lamps.Length; g++)
            {
                Assert.That(Same(Stage.Lamps[g].color, lamps[g]), Is.True, "信号は起動直後と同じ");
                Assert.That(Stage.Rings[g].enabled, Is.False);
            }

            for (var t = 0; t < Stage.Trains.Length; t++) { Assert.That(Stage.Trains[t].enabled || Stage.Heads[t].enabled, Is.False, "列車は描かない"); }
            foreach (var a in Stage.Arrows) { Assert.That(a.enabled, Is.False); }
            Assert.That(Hud.Root.Q("title").resolvedStyle.display, Is.EqualTo(title));
            Assert.That(Hud.NoticeText, Is.Empty, "前の試合の知らせを残さない");
        }

        [UnityTest]
        public IEnumerator LabelsAndTableRowsAreVisibleOnScreen()
        {
            yield return Begin();
            yield return Frames(2);
            for (var s = 0; s < 4; s++)
            {
                var b = Hud.StationLabel(s).worldBound;
                Assert.That(b.width, Is.GreaterThan(10f), "駅名が潰れていない");
                Assert.That(b.height, Is.GreaterThan(10f));
            }

            for (var t = 0; t < Run.TrainCount; t++)
            {
                var b = Hud.StateLabel(t).worldBound;
                Assert.That(b.width, Is.GreaterThan(40f), "表の行が潰れていない");
                Assert.That(b.height, Is.GreaterThan(10f));
                Assert.That(Hud.StateText(t), Does.Contain(Texts.Train(Run, t)));
            }

            // 線路は HUD の帯と表に隠れない：全ての信号の灯がパネルの外（クリックできる位置）にある
            for (var g = 0; g < Flow.Layout.SignalCount; g++)
            {
                var p = _game.PanelPoint(_game.ScreenOfSignal(g));
                Assert.That(p, Is.Not.Null);
                Assert.That(Hud.Covers(p!.Value, FlowScreen.Running), Is.False, $"信号 {Flow.Layout.SignalAt(g).Name} が HUD に隠れない");
            }
        }

        [UnityTest]
        public IEnumerator QuitFromTheTitleCallsTheQuitHandler()
        {
            yield return ClickMenu(DispatchFlow.TitleQuit);
            yield return Frames(2);
            Assert.That(_quits, Is.EqualTo(1));
        }
    }
}
