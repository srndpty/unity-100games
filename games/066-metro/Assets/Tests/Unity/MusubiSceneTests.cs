#nullable enable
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
using Object = UnityEngine.Object;
using Rect = UnityEngine.Rect;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 入力は仮想キーボードと仮想マウスから送り（HUD のボタンも押した位置で読み、路線は駅の画面の点をドラッグする、046）、
    /// 確かめたい処理をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class MusubiSceneTests
    {
        private const string SceneName = "Musubi";
        private const int C0 = 0;
        private const int T1 = 1;
        private const int C2 = 2;
        private const int S3 = 3;
        private const int T4 = 4;
        private const int C5 = 5;

        private TestKeyboard _keyboard = null!;
        private TestMouse _mouse = null!;
        private MusubiSettings _settings = null!;
        private MusubiGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<MusubiSettings>();
            MusubiGame.SetOverridesForTests(5, _settings);
            _quits = 0;
            MusubiGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            _mouse = new TestMouse();
            yield return LoadScene();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            MusubiGame.SetOverridesForTests(null, null);
            MusubiGame.QuitHandler = Application.Quit;
            _mouse.Dispose();
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private IEnumerator LoadScene()
        {
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<MusubiGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        private MetroFlow Flow => _game.Flow;

        private MusubiStage Stage => _game.Stage;

        private MusubiHud Hud => _game.Hud!;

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
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, MetroFlow.TitleStart));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Visible("top"), Is.True);
            Assert.That(Visible("bottom"), Is.True);
        }

        /// <summary>駅の画面の点を押し、別の駅まで動かし、離す（仮想マウスのドラッグ）。</summary>
        private IEnumerator Drag(int from, int to, bool release = true)
        {
            yield return _mouse.Move(_game.ScreenOfStation(from));
            yield return _mouse.Down(_game.ScreenOfStation(from));
            Flow.FlushIntents();
            yield return _mouse.Move(_game.ScreenOfStation(to));
            yield return Frames(1);
            if (!release) { yield break; }
            yield return _mouse.Up(_game.ScreenOfStation(to));
            Flow.FlushIntents();
            yield return Frames(2);
        }

        private IEnumerator SelectLine(int slot)
        {
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Line, slot));
            Assert.That(Flow.SelectedLine, Is.EqualTo(slot));
        }

        /// <summary>LineRenderer は色を 8 ビットで持つので、1/255 の幅で比べる。</summary>
        private static bool Near(Color a, Color b, bool alpha) =>
            Mathf.Abs(a.r - b.r) < 0.006f && Mathf.Abs(a.g - b.g) < 0.006f && Mathf.Abs(a.b - b.b) < 0.006f && (!alpha || Mathf.Abs(a.a - b.a) < 0.006f);

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (p - (a + (ab * t))).magnitude;
        }

        private IReadOnlyList<int> Stops(int slot) => Flow.Run!.Lines[slot]!.Stops;

        /// <summary>描画が Core と一致するか（路線の点・列車・待つ乗客・乗る乗客・混雑の円弧）。</summary>
        private void AssertDrawingMatchesCore()
        {
            var run = Flow.Run!;
            for (var k = 0; k < MetroConfig.MaxLines; k++)
            {
                var line = run.Lines[k];
                var lr = Stage.Lines[k];
                Assert.That(lr.enabled, Is.EqualTo(line != null), $"路線 {k} の線");
                Assert.That(Stage.Trains[k].enabled, Is.EqualTo(line != null), $"列車 {k}");
                if (line == null) { continue; }
                var points = new Vector3[2 * MetroConfig.MaxStations];
                var count = MusubiStage.LinePoints(run.Rules, line, points);
                Assert.That(lr.positionCount, Is.EqualTo(count));
                for (var i = 0; i < count; i++)
                {
                    Assert.That((lr.GetPosition(i) - points[i]).magnitude, Is.LessThan(1e-4f));
                }

                Assert.That(Stage.ShownRiders(k), Is.EqualTo(line.Train.Riders.Count), $"列車 {k} の乗客");
                var center = MusubiLayout.ToWorld(run.TrainPosition(k));
                Assert.That(((Vector2)(Stage.Trains[k].transform.position - center)).magnitude, Is.LessThan((2 * MusubiStage.LineGap) + 0.01f), $"列車 {k} の位置");

                // 列車は描いた路線の上にいる。駅の近くの折れ角の内側では、区間のずれた線が折れ線の頂点より先へ伸びるので
                // 角の半分の正接の分だけ離れうる（既定の地図で 0.08 未満）。隣の色の線（LineGap 離れる）とは区別できる幅で比べる
                var train = (Vector2)Stage.Trains[k].transform.position;
                var nearest = float.MaxValue;
                for (var i = 0; i + 1 < lr.positionCount; i++) { nearest = Mathf.Min(nearest, DistanceToSegment(train, lr.GetPosition(i), lr.GetPosition(i + 1))); }
                Assert.That(nearest, Is.LessThan(0.6f * MusubiStage.LineGap), $"列車 {k} が描いた路線の上にいない");
            }

            for (var s = 0; s < run.Rules.StationCount; s++)
            {
                var waiting = run.Waiting(s);
                Assert.That(Stage.ShownWaiting(s), Is.EqualTo(Mathf.Min(waiting.Count, MusubiStage.WaitingSlots)), $"駅 {s} の待つ乗客");
                for (var i = 0; i < Stage.ShownWaiting(s); i++)
                {
                    var w = Stage.WaitingAt(s, i);
                    Assert.That(w.sprite, Is.SameAs(Stage.RiderSprite(waiting[i].Target)));
                    Assert.That(w.color, Is.EqualTo(run.Routes.Reaches(waiting[i].Target, s) ? MusubiStage.RiderColor : MusubiStage.StrandedColor));
                }

                var arc = Stage.CrowdArc(s);
                Assert.That(arc.enabled, Is.EqualTo(run.Crowd(s) > 0), $"駅 {s} の混雑の円弧");
            }
        }

        [UnityTest]
        public IEnumerator TitleHowToAndStartByClicksAndKeys()
        {
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("top"), Is.False);
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Title, MetroFlow.TitleHowTo));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Visible("howto"), Is.True);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Start();
            Assert.That(Hud.DayText, Is.EqualTo("1 日目"));
            Assert.That(Hud.DeliveredText, Does.Contain("運んだ 0 人"));
            Assert.That(Hud.LineText(0), Does.Contain("空き"));
        }

        [UnityTest]
        public IEnumerator DragOpensExtendsAndTrimsWithMatchingPreview()
        {
            yield return Start();
            yield return Drag(C0, T1, release: false);
            Assert.That(_game.Dragging, Is.True);
            Assert.That(Stage.Preview.enabled, Is.True);
            Assert.That(Near(Stage.Preview.startColor, MusubiStage.LineColors[0], alpha: false), Is.True, "赤線を引くプレビュー");
            Assert.That(Flow.Run!.Lines[0], Is.Null, "離すまで引かない");
            yield return Frames(1);
            Assert.That(Hud.HintText, Is.EqualTo("離すと赤線を開く"), "引いている間は何をするかを案内する");
            yield return _mouse.Up(_game.ScreenOfStation(T1));
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Stops(0), Is.EqualTo(new[] { C0, T1 }));
            Assert.That(Stage.Preview.enabled, Is.False);
            Assert.That(Hud.LineText(0), Does.Contain("2 駅"));
            Assert.That(Hud.NoticeText, Does.Contain("赤線を開きました"));

            // 端から延ばす・先頭の端からも延ばす・端から隣へ戻すと外す
            yield return Drag(T1, C2);
            yield return Drag(C0, C5);
            Assert.That(Stops(0), Is.EqualTo(new[] { C5, C0, T1, C2 }));
            yield return Drag(C2, T1);
            Assert.That(Stops(0), Is.EqualTo(new[] { C5, C0, T1 }));
            yield return Frames(1);
            AssertDrawingMatchesCore();
        }

        [UnityTest]
        public IEnumerator RejectedEditShowsRedPreviewAndChangesNothing()
        {
            yield return Start();
            yield return Drag(C0, T1);
            yield return Drag(T1, C2);
            yield return SelectLine(1);
            yield return Drag(S3, T4);
            yield return SelectLine(2);
            yield return Drag(C5, T4);
            var hash = Flow.Run!.StateHash();

            // 黄線を選んでいるので、黄線の端でない駅（T1 は赤線の途中）から引くと拒否（赤線を代わりに編集しない）
            yield return Drag(T1, S3, release: false);
            Assert.That(Near(Stage.Preview.startColor, MusubiStage.PreviewNg, alpha: true), Is.True, "拒否される編集は赤");
            yield return Frames(1);
            Assert.That(Hud.HintText, Does.StartWith("黄線を延ばすことはできません"));
            yield return _mouse.Up(_game.ScreenOfStation(S3));
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.LastOutcome.Accepted, Is.False);
            Assert.That(Flow.LastOutcome.Reason, Is.EqualTo(Reject.NotEnd));
            Assert.That(Flow.Run.StateHash(), Is.EqualTo(hash));
            Assert.That(Hud.NoticeText, Does.StartWith("黄線の端の駅から"));
            AssertDrawingMatchesCore();
        }

        [UnityTest]
        public IEnumerator RightClickAndHudReleaseCancelDrag()
        {
            yield return Start();
            yield return Drag(C0, T1, release: false);
            yield return _mouse.Click(_game.ScreenOfStation(T1), right: true);
            yield return _mouse.Up(_game.ScreenOfStation(T1));
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Executed, Is.Zero, "右クリックで取り消し");
            Assert.That(Stage.Preview.enabled, Is.False);

            yield return Drag(C0, T1, release: false);
            var hud = Hud.ButtonBounds(PickTarget.Speed, (int)GameSpeed.Fast);
            yield return _mouse.Up(_game.ScreenOfPanel(hud.center)!.Value);
            Flow.FlushIntents();
            yield return Frames(2);
            Assert.That(Flow.Executed, Is.Zero, "HUD の上で離すと取り消し");
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Normal), "離した所のボタンも押さない");
            Assert.That(Flow.DragStation, Is.EqualTo(-1));
        }

        [UnityTest]
        public IEnumerator LineKeyAndPressInSameFrameKeepEventOrder()
        {
            yield return Start();

            // 同じフレーム：2 のキー → 駅で押す → 青線で新設
            _keyboard.Hold(Key.Digit2);
            _mouse.QueueDown(_game.ScreenOfStation(C0));
            yield return null;
            _keyboard.Hold();
            yield return _mouse.Move(_game.ScreenOfStation(T1));
            yield return _mouse.Up(_game.ScreenOfStation(T1));
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Stops(1), Is.EqualTo(new[] { C0, T1 }), "押す前に選んだ青線");

            // 同じフレーム：赤線を選ぶ → 駅で押す → 3 のキー → 押した時点の選択（空いている赤線）で新設
            yield return SelectLine(0);
            _mouse.QueueDown(_game.ScreenOfStation(C5));
            _keyboard.Hold(Key.Digit3);
            yield return null;
            _keyboard.Hold();
            yield return _mouse.Move(_game.ScreenOfStation(T4));
            yield return _mouse.Up(_game.ScreenOfStation(T4));
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Stops(0), Is.EqualTo(new[] { C5, T4 }), "押した後に選んだ黄線は効かない");
            Assert.That(Flow.Run!.Lines[2], Is.Null);
            Assert.That(Flow.SelectedLine, Is.EqualTo(0), "新設した色を選ぶ");
        }

        [UnityTest]
        public IEnumerator TrainsRidersAndStrandedMarksMatchCore()
        {
            yield return Start();
            yield return Ticks(700);
            Assert.That(Flow.Run!.Counters.Spawned, Is.GreaterThan(3));
            AssertDrawingMatchesCore();
            Assert.That(Stage.WaitingAt(Enumerable.Range(0, 6).First(s => Flow.Run.Waiting(s).Count > 0), 0).color, Is.EqualTo(MusubiStage.StrandedColor), "路線がなければどこへも行けない");

            // 計画の 3 本をドラッグで引き、走らせながら毎回照合する
            foreach (var plan in Dispatcher.PlanFor(Flow.Rules, DispatchStrategy.Network))
            {
                yield return SelectLine(plan.Slot);
                for (var i = 1; i < plan.Stops.Count; i++) { yield return Drag(plan.Stops[i - 1], plan.Stops[i]); }
            }

            var delivered = Flow.Run.Delivered;
            var maxRiders = 0;
            for (var i = 0; i < 120; i++)
            {
                yield return Ticks(15);
                AssertDrawingMatchesCore();
                maxRiders = Mathf.Max(maxRiders, Enumerable.Range(0, 3).Max(k => Flow.Run.Lines[k]!.Train.Riders.Count));
            }

            Assert.That(maxRiders, Is.GreaterThan(0), "乗客を乗せた列車を描いた");
            Assert.That(Flow.Run.Delivered, Is.GreaterThan(delivered));
            Assert.That(Hud.DeliveredText, Does.Contain($"運んだ {MusubiHud.Count(Flow.Run.Delivered)} 人"));
        }

        [UnityTest]
        public IEnumerator CrowdArcGrowsAndOverflowEndsInResultThenReplay()
        {
            yield return Start();
            var run = Flow.Run!;
            for (var i = 0; i < 20_000 && !Enumerable.Range(0, 6).Any(s => run.Crowd(s) > run.Rules.CrowdLimit / 2); i++) { Flow.StepTicks(10); }
            yield return Frames(2);
            var s0 = Enumerable.Range(0, 6).OrderByDescending(s => run.Crowd(s)).First();
            var arc = Stage.CrowdArc(s0);
            Assert.That(arc.enabled, Is.True);
            var half = arc.positionCount;
            Assert.That(half, Is.GreaterThan(MusubiStage.ArcPoints / 2 - 2).And.LessThan(MusubiStage.ArcPoints));
            AssertDrawingMatchesCore();
            for (var i = 0; i < 20_000 && Flow.Screen == FlowScreen.Playing; i++) { Flow.StepTicks(10); }
            yield return Frames(2);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(Visible("result"), Is.True);
            Assert.That(Hud.ResultText, Does.Contain(MusubiHud.StationName(run.Rules, run.LostStation) + " があふれて"));
            Assert.That(Hud.ResultText, Does.Contain($"{run.Day + 1} 日目まで"));
            Assert.That(Stage.CrowdArc(run.LostStation).positionCount, Is.EqualTo(MusubiStage.ArcPoints), "あふれた駅の円弧は 1 周");

            var serial = Flow.Serial;
            yield return ClickPanel(Hud.MenuRowBounds(FlowScreen.Result, MetroFlow.ResultAgain));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Serial, Is.EqualTo(serial + 1));
            Assert.That(Flow.Run, Is.Not.SameAs(run));
            AssertDrawingMatchesCore();
            Assert.That(Enumerable.Range(0, 6).All(s => !Stage.CrowdArc(s).enabled), Is.True, "新しい試合は混雑なし");
        }

        [UnityTest]
        public IEnumerator PilotPlaysByMouseUntilResult()
        {
            yield return Start();
            var pilot = new Dispatcher(Flow.Rules, DispatchStrategy.Grow);
            for (var t = 0; t < 20_000 && Flow.Screen == FlowScreen.Playing; t++)
            {
                foreach (var i in pilot.Next(Flow))
                {
                    switch (i.Kind)
                    {
                        case IntentKind.Pick:
                            Assert.That(i.Target, Is.EqualTo(PickTarget.Line));
                            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Line, i.Value));
                            break;
                        case IntentKind.DragBegin:
                            yield return _mouse.Move(_game.ScreenOfField(i.At));
                            yield return _mouse.Down(_game.ScreenOfField(i.At));
                            Flow.FlushIntents();
                            break;
                        case IntentKind.DragEnd:
                            yield return _mouse.Move(_game.ScreenOfField(i.At));
                            yield return _mouse.Up(_game.ScreenOfField(i.At));
                            Flow.FlushIntents();
                            break;
                        default:
                            Assert.Fail($"操縦役の意図 {i}");
                            break;
                    }
                }

                Flow.StepTicks(10);
                if (t % 30 == 0) { yield return Frames(1); }
            }

            pilot.Verify(Flow);
            Assert.That(pilot.Failures, Is.Empty);
            Assert.That(pilot.Accepted, Is.EqualTo(pilot.Sent));
            Assert.That(pilot.Done, Is.True);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            var run = Flow.Run!;
            Assert.That(run.Day, Is.GreaterThanOrEqualTo(Playability.MinNetworkDays), "途中で 3 本にすれば長く続く");
            yield return Frames(2);
            Assert.That(Hud.ResultText, Does.Contain($"運んだ乗客 {MusubiHud.Count(run.Delivered)} 人"));
            Assert.That(Hud.ResultText, Does.Contain(MusubiHud.StarText(run.Stars)));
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
            Flow.OnFocusChanged(false, MusubiGame.Now);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Flow.OnFocusChanged(true, MusubiGame.Now);
            var resume = Hud.MenuRowBounds(FlowScreen.Paused, MetroFlow.PauseResume);
            yield return _mouse.Click(_game.ScreenOfPanel(resume.center)!.Value);
            Flow.FlushIntents();
            yield return Frames(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused), "戻した直後のクリックは捨てる");

            // Space で時間を止めても路線は引ける（フォーカスを戻した前後のクリックを捨てる間が過ぎてから）
            yield return new WaitForSecondsRealtime(0.25f);
            yield return Press(Key.Escape);
            yield return Press(Key.Space);
            Assert.That(Flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            Assert.That(Hud.Root.Q<Label>("speed").text, Does.Contain("止めています"));
            Flow.Advance(MusubiGame.Now + 5);
            Assert.That(Flow.Run.Ticks, Is.EqualTo(ticks));
            yield return Drag(C0, T1);
            Assert.That(Flow.LastOutcome.Accepted, Is.True);
            Assert.That(Flow.Run.Ticks, Is.EqualTo(ticks));
        }

        [UnityTest]
        public IEnumerator DeleteKeyAndRemoveButtonRetireLines()
        {
            yield return Start();
            yield return Drag(C0, T1);
            yield return SelectLine(1);
            yield return Drag(S3, T4);
            yield return Press(Key.Delete);
            Assert.That(Flow.Run!.Lines[1]!.Retiring, Is.True, "Delete で選んでいる青線を廃止");
            Assert.That(Hud.LineText(1), Does.Contain("廃止中"));
            Assert.That(Hud.ButtonBounds(PickTarget.Remove, 1), Is.EqualTo(Rect.zero), "廃止中の × は出さない");
            yield return ClickPanel(Hud.ButtonBounds(PickTarget.Remove, 0));
            Assert.That(Flow.Run.Lines[0]!.Retiring, Is.True, "× で赤線を廃止");
            for (var i = 0; i < 200 && (Flow.Run.Lines[0] != null || Flow.Run.Lines[1] != null); i++) { yield return Ticks(5); }
            Assert.That(Flow.Run.Lines.All(l => l == null), Is.True, "列車が乗客を降ろすと消える");
            AssertDrawingMatchesCore();
            Assert.That(Hud.LineText(0), Does.Contain("空き"));
        }

        [UnityTest]
        public IEnumerator TitleAfterPlayLooksLikeStartup()
        {
            bool Blank() => Stage.Lines.All(l => !l.enabled) && Stage.Trains.All(t => !t.enabled) && !Stage.Preview.enabled
                && Enumerable.Range(0, 6).All(s => Stage.ShownWaiting(s) == 0 && !Stage.CrowdArc(s).enabled);
            Assert.That(Blank(), Is.True, "起動直後は駅だけ");
            yield return Start();
            yield return Drag(C0, T1);
            for (var i = 0; i < 400 && !Enumerable.Range(0, 6).Any(s => Flow.Run!.Crowd(s) > 0); i++) { Flow.StepTicks(20); }
            yield return Drag(T1, C2, release: false);
            Assert.That(Blank(), Is.False);
            yield return Press(Key.Escape);
            Assert.That(_game.Dragging, Is.False, "Esc はドラッグの取り消し");
            yield return Press(Key.Escape);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Blank(), Is.True, "タイトルへ戻った地図は起動直後と同じ");
            Assert.That(Visible("title"), Is.True);
            Assert.That(Visible("bottom"), Is.False);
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
        public IEnumerator TickAndRenderStayFastWithManyRiders()
        {
            // 3 本の路線で混雑の間際（乗客が最も多い頃）まで進め、Tick と描画の時間を測る（Mono・バッチ実行の目安）
            yield return Start();
            foreach (var plan in Dispatcher.PlanFor(Flow.Rules, DispatchStrategy.Network))
            {
                yield return SelectLine(plan.Slot);
                for (var i = 1; i < plan.Stops.Count; i++) { yield return Drag(plan.Stops[i - 1], plan.Stops[i]); }
            }

            var run = Flow.Run!;
            for (var i = 0; i < 100_000 && !Enumerable.Range(0, 6).Any(s => run.Crowd(s) * 4 > run.Rules.CrowdLimit * 3); i++) { Flow.StepTicks(1); }
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var riders = Enumerable.Range(0, 6).Sum(s => run.Waiting(s).Count) + Enumerable.Range(0, 3).Sum(k => run.Lines[k]!.Train.Riders.Count);
            var probe = run.Clone();
            var tick = new List<double>();
            var sw = new Stopwatch();
            for (var i = 0; i < 600 && !probe.Finished; i++)
            {
                sw.Restart();
                probe.Tick();
                sw.Stop();
                tick.Add(sw.Elapsed.TotalMilliseconds);
            }

            // 編集は受理される（経路表を作り直す）ものだけを測る：列車が触れていない方の端を外す
            var trim = MetroCommand.Trim(0, Stops(0)[Stops(0).Count - 1]);
            if (!run.Check(trim).Accepted) { trim = MetroCommand.Trim(0, Stops(0)[0]); }
            Assert.That(run.Check(trim).Accepted, Is.True, $"測る編集 {trim} が受理されない");
            var edit = new List<double>();
            for (var i = 0; i < 100; i++)
            {
                var c = run.Clone();
                var before = c.EditVersion;
                sw.Restart();
                var outcome = c.Apply(trim);
                sw.Stop();
                Assert.That(outcome.Accepted, Is.True);
                Assert.That(c.EditVersion, Is.GreaterThan(before), "経路表を作り直した");
                edit.Add(sw.Elapsed.TotalMilliseconds);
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
            Debug.Log($"[Perf] 乗客 {riders} 人（{run.Day + 1} 日目）：Tick p95 {P95(tick):F4} ms（{tick.Count}）・編集と経路表の作り直し p95 {P95(edit):F4} ms・描画 p95 {P95(render):F3} ms");
            Assert.That(riders, Is.GreaterThanOrEqualTo(30));
            Assert.That(P95(tick), Is.LessThan(1.0));
            Assert.That(P95(edit), Is.LessThan(1.0));
            Assert.That(P95(render), Is.LessThan(5.0));
        }
    }
}
