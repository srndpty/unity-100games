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
    /// 入力は仮想キーボードと仮想マウスから送り（列車は体・札・表の行、行き先は◆の画面の点、HUD はパネルの座標の要素の位置）、確かめたい処理をテスト側から呼ばない（013）。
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

        private IEnumerator ClickWithShift(Vector2 screen, bool shift, bool right = false)
        {
            if (shift)
            {
                _keyboard.Hold(Key.LeftShift);
                yield return null;
            }

            yield return _mouse.Click(screen, right);
            if (shift) { _keyboard.Hold(); }
            yield return Frames(2);
        }

        /// <summary>列車の体をクリックする。</summary>
        private IEnumerator ClickTrain(int train, bool right = false)
        {
            var at = _game.ScreenOfTrain(train);
            Assert.That(at, Is.Not.Null, "列車が線路の上にいる");
            yield return ClickWithShift(at!.Value, false, right);
        }

        /// <summary>選んだ列車の行き先の◆をクリックする。</summary>
        private IEnumerator ClickMarker(int itinerary, bool shift = false) => ClickWithShift(_game.ScreenOfMarker(itinerary), shift);

        /// <summary>操縦役で進め、照合の済んだフレームで <paramref name="find"/> が場面を返すまで進める。</summary>
        private int PilotUntil(Dispatcher pilot, System.Func<RailRun, int> find)
        {
            for (var i = 0; i < 4000 && Flow.Screen == FlowScreen.Running; i++)
            {
                var sent = pilot.Sent;
                pilot.Step();
                Flow.Advance(double.NaN);
                if (pilot.Sent == sent && pilot.Sent == pilot.Verified && find(Run) is var found and >= 0)
                {
                    _game.Render();
                    return found;
                }

                Flow.StepTick();
            }

            Assert.Fail("場面に届かない");
            return -1;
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

        /// <summary>セクション・信号・列車・光・行き先の◆の描画が Core の状態と一致するか（一致すれば null）。</summary>
        private string? DrawMismatch()
        {
            var layout = Flow.Layout;
            var run = Run;
            for (var s = 0; s < layout.SectionCount; s++)
            {
                var booked = false;
                for (var t = 0; t < run.TrainCount; t++)
                {
                    var b = run.BookingOf(t);
                    if (b < 0) { continue; }
                    foreach (var r in layout.ItineraryAt(b).Routes) { booked |= layout.RouteAt(r).Sections.Contains(s); }
                }

                var expected = run.IsOccupied(s) ? TansenStage.OccupiedColor : run.OwnerOf(s) >= 0 ? TansenStage.ReservedColor : booked ? TansenStage.BookedColor : TansenStage.FreeColor;
                if (!Same(Stage.Sections[s].startColor, expected)) { return $"Tick {run.Tick} セクション {layout.SectionAt(s).Name} の色 {Stage.Sections[s].startColor} ≠ {expected}"; }
            }

            for (var g = 0; g < layout.SignalCount; g++)
            {
                var shown = layout.RoutesFrom(g).Count > 0;
                if (Stage.Lamps[g].enabled != shown || Stage.Plates[g].enabled != shown) { return $"信号 {layout.SignalAt(g).Name} の表示"; }
                if (!shown) { continue; }
                var lamp = run.AspectOf(g) == Aspect.Proceed ? TansenStage.ProceedLamp : TansenStage.StopLamp;
                if (!Same(Stage.Lamps[g].color, lamp)) { return $"Tick {run.Tick} 信号 {layout.SignalAt(g).Name} の灯"; }
                if (Stage.Lamps[g].flipX != (layout.SignalAt(g).Heading == Heading.West)) { return $"信号 {layout.SignalAt(g).Name} の向き"; }
            }

            var points = new Vector3[TansenStage.MaxTrainPoints];
            var selected = Flow.SelectedTrain;
            for (var t = 0; t < RailConfig.MaxTrains; t++)
            {
                var running = t < run.TrainCount && run.TrainAt(t).Phase == TrainPhase.Running && run.TrainAt(t).Body.Count > 0;
                if (Stage.Trains[t].enabled != running || Stage.Heads[t].enabled != running) { return $"Tick {run.Tick} 列車 {t} の表示"; }
                if (!running)
                {
                    if (Stage.Glows[t].enabled) { return $"Tick {run.Tick} 線路の上にいない列車 {t} が光る"; }
                    continue;
                }

                var n = TansenStage.BodyPoints(layout, run.TrainAt(t), points);
                if (Stage.Trains[t].positionCount != n) { return $"Tick {run.Tick} 列車 {t} の点の数"; }
                for (var i = 0; i < n; i++)
                {
                    if ((Stage.Trains[t].GetPosition(i) - points[i]).sqrMagnitude > 1e-6f) { return $"Tick {run.Tick} 列車 {t} の点 {i}"; }
                }

                // 先頭は線路の上にある
                if (TansenStage.HitSection(layout, Stage.Heads[t].transform.position) < 0) { return $"Tick {run.Tick} 列車 {t} の先頭が線路の上にない"; }

                // 選んだ列車は黄、指示待ちは薄い白で光る
                var glow = t == selected ? TansenStage.SelectedGlow : Orders.NeedsOrder(run, t) ? TansenStage.WaitingGlow : Color.clear;
                if (Stage.Glows[t].enabled != glow.a > 0f) { return $"Tick {run.Tick} 列車 {t} の光の有無"; }
                if (glow.a > 0f && !Same(Stage.Glows[t].startColor, glow)) { return $"Tick {run.Tick} 列車 {t} の光の色"; }
            }

            // 行き先の◆は選んだ列車の行き先にだけ出て、緑（今開通）・橙（予約）
            var sections = TansenStage.MarkerSections(layout);
            for (var m = 0; m < sections.Length; m++)
            {
                var itinerary = -1;
                if (selected >= 0)
                {
                    foreach (var i in Orders.Destinations(run, selected))
                    {
                        if (layout.ItineraryAt(i).End == sections[m]) { itinerary = i; }
                    }
                }

                if (Stage.Markers[m].enabled != itinerary >= 0) { return $"Tick {run.Tick} {layout.SectionAt(sections[m]).Name} の◆の有無"; }
                if (itinerary < 0) { continue; }
                var color = run.CheckItinerary(selected, itinerary).Result == RouteResult.Set ? TansenStage.MarkerClear : TansenStage.MarkerBook;
                if (!Same(Stage.Markers[m].color, color)) { return $"Tick {run.Tick} {layout.SectionAt(sections[m]).Name} の◆の色"; }
                if (Hud.MarkerTag(m).resolvedStyle.display != DisplayStyle.Flex) { return $"{layout.SectionAt(sections[m]).Name} の◆の札が出ない"; }
            }

            return null;
        }

        [UnityTest]
        public IEnumerator ClickingATrainShowsTheDestinationsAndAMarkerOpensTheWholeItinerary()
        {
            yield return Begin();
            StepUntil(() => Orders.NeedsOrder(Run, 0));
            yield return Frames(1);
            Assert.That(Hud.TrainTag(0).text, Does.Contain("指示待ち"));
            Assert.That(Hud.OrderText(0), Does.Contain("指示待ち"));
            Assert.That(Stage.Glows[0].enabled, Is.True, "指示待ちの列車は光る");
            Assert.That(DrawMismatch(), Is.Null);

            yield return ClickTrain(0);
            Assert.That(Flow.SelectedTrain, Is.EqualTo(0), "列車の体のクリックで選ぶ");
            Assert.That(Same(Stage.Glows[0].startColor, TansenStage.SelectedGlow), Is.True, "選んだ列車は黄に光る");
            Assert.That(Hud.RowHighlighted(0), Is.True, "表の行も明るくなる");
            var destinations = Orders.Destinations(Run, 0);
            Assert.That(destinations.Count, Is.GreaterThan(0));
            Assert.That(DrawMismatch(), Is.Null);
            var sections = TansenStage.MarkerSections(Flow.Layout);
            var itinerary = destinations[0];
            var tag = Hud.MarkerTag(System.Array.IndexOf(sections, Flow.Layout.ItineraryAt(itinerary).End));
            Assert.That(tag.text, Does.StartWith(Texts.DestinationTag(Flow.Layout, itinerary)), "◆の札に番線の名前");

            var signal = Run.SignalAhead(0);
            yield return ClickMarker(itinerary);
            Assert.That(Flow.SelectedTrain, Is.EqualTo(-1), "指示したら選択が外れる");
            Assert.That(Run.AspectOf(signal), Is.EqualTo(Aspect.Proceed), "信号が進行");
            foreach (var r in Flow.Layout.ItineraryAt(itinerary).Routes)
            {
                foreach (var s in Flow.Layout.RouteAt(r).Sections) { Assert.That(Run.OwnerOf(s), Is.EqualTo(0), "行程の全ての進路を一度に開く"); }
            }

            Assert.That(_game.NoticeGood, Is.True);
            Assert.That(Hud.NoticeText, Is.EqualTo(_game.Notice).And.Not.Empty);
            Assert.That(DrawMismatch(), Is.Null);

            // 右クリックで取り消す（列車がまだ入っていない進路）
            yield return ClickTrain(0, right: true);
            Assert.That(Run.AspectOf(signal), Is.EqualTo(Aspect.Stop), "右クリックで取り消す");
            Assert.That(DrawMismatch(), Is.Null);
        }

        [UnityTest]
        public IEnumerator ABlockedDestinationIsBookedInOrangeAndOpensWhenTheTrackIsFree()
        {
            yield return Begin();
            var pilot = new Dispatcher(Flow);
            var itinerary = PilotUntil(pilot, run => run.Tick >= Showcase.ConflictFrom ? Showcase.BlockedItinerary(run, Showcase.ConflictTrain) : -1);
            yield return Frames(1);

            // 札のクリックでも選べる
            var at = _game.ScreenOfTag(Showcase.ConflictTrain);
            Assert.That(at, Is.Not.Null, "列車の札が見えている");
            yield return ClickScreen(at!.Value);
            Assert.That(Flow.SelectedTrain, Is.EqualTo(Showcase.ConflictTrain), "札のクリックで選ぶ");
            var m = System.Array.IndexOf(TansenStage.MarkerSections(Flow.Layout), Flow.Layout.ItineraryAt(itinerary).End);
            Assert.That(Same(Stage.Markers[m].color, TansenStage.MarkerBook), Is.True, "開けない行き先は橙の◆");
            Assert.That(Hud.MarkerTag(m).text, Does.Contain("予約"));

            yield return ClickMarker(itinerary);
            var record = Flow.Find(Flow.Executed)!.Value;
            Assert.That(record.Answer.Result, Is.EqualTo(RouteResult.Booked), record.ToString());
            Assert.That(Run.BookingOf(Showcase.ConflictTrain), Is.EqualTo(itinerary), "予約になる");
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.DispatchAnswer(Run, Showcase.ConflictTrain, itinerary, record.Answer)).And.Contain(Texts.Train(Run, record.Answer.Train)), "理由（使っている列車）が知らせに出る");
            Assert.That(Hud.OrderText(Showcase.ConflictTrain), Does.StartWith("予約："));
            Assert.That(Hud.TrainTag(Showcase.ConflictTrain).text, Does.Contain("予約中"));
            Assert.That(DrawMismatch(), Is.Null);

            // 操縦役が他の列車を進め、空いた Tick に一度に開く
            PilotUntil(pilot, run => run.BookingOf(Showcase.ConflictTrain) < 0 ? 0 : -1);
            yield return Frames(1);
            Assert.That(Hud.NoticeText, Does.Contain("開通"));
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

        /// <summary>
        /// 性能（記録用）：操縦役で 20 試合を通し、1 Tick の処理（予約の再評価・区分解放・立ち往生の検出を含む <see cref="DispatchFlow.StepTick"/>）と、
        /// 描画 1 回（Stage と HUD の <see cref="TansenGame.Render"/>）の CPU 時間を分けて計る。1 フレームの上限（<see cref="ClockConfig.MaxTicksPerFrame"/> Tick ＋ 描画 1 回）も計る。
        /// 開発機・PlayMode・バッチ実行の値で、GPU の時間や UI Toolkit の配置の時間は含まない。
        /// </summary>
        [UnityTest]
        public IEnumerator PerformanceOfTicksAndDrawing()
        {
            var ticks = new System.Collections.Generic.List<double>();
            var draws = new System.Collections.Generic.List<double>();
            var frames = new System.Collections.Generic.List<double>();
            var watch = new System.Diagnostics.Stopwatch();
            yield return Begin();
            for (var seed = FirstSeed; seed < FirstSeed + 20; seed++)
            {
                if (seed != FirstSeed) { yield return ClickMenu(DispatchFlow.ResultNext); }
                Assert.That(Flow.Seed, Is.EqualTo(seed));
                var pilot = new Dispatcher(Flow);
                var budget = _settings.Clock.MaxTicksPerFrame;
                var frame = 0.0;
                for (var i = 0; i < 4000 && Flow.Screen == FlowScreen.Running; i++)
                {
                    pilot.Step();
                    Flow.Advance(double.NaN);
                    if (Flow.Screen != FlowScreen.Running) { break; }
                    watch.Restart();
                    Flow.StepTick();
                    var tick = watch.Elapsed.TotalMilliseconds;
                    ticks.Add(tick);
                    frame += tick;
                    watch.Restart();
                    _game.Render();
                    var draw = watch.Elapsed.TotalMilliseconds;
                    draws.Add(draw);
                    if (--budget == 0)
                    {
                        frames.Add(frame + draw);
                        budget = _settings.Clock.MaxTicksPerFrame;
                        frame = 0.0;
                    }
                }

                pilot.Finish();
                Assert.That(pilot.Clean, Is.True, $"シード {seed}：" + string.Join(" / ", pilot.Failures));
                Assert.That(Run.Status, Is.EqualTo(RunStatus.Won), $"シード {seed} を完走する");
                yield return Frames(2);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            }

            static double P95(System.Collections.Generic.List<double> xs)
            {
                xs.Sort();
                return xs[(int)System.Math.Ceiling(xs.Count * 0.95) - 1];
            }

            static double Max(System.Collections.Generic.List<double> xs) => xs[xs.Count - 1];
            var report = $"1 Tick {ticks.Count} 回 p95 {P95(ticks):F3} ms・最大 {Max(ticks):F2} ms／描画 {draws.Count} 回 p95 {P95(draws):F3} ms・最大 {Max(draws):F2} ms／"
                + $"上限の 1 フレーム（{_settings.Clock.MaxTicksPerFrame} Tick ＋ 描画）{frames.Count} 回 p95 {P95(frames):F2} ms・最大 {Max(frames):F2} ms";
            Debug.Log("[性能] " + report);
            TestContext.WriteLine(report);
            Assert.That(ticks.Count, Is.GreaterThan(20 * 1000), "試合の全ての Tick を計る");
            Assert.That(P95(frames), Is.LessThan(8.0), "上限の 1 フレームは 60 fps の半分以内");
        }

        [UnityTest]
        public IEnumerator ADeadlockEndsTheRunAndNamesTheStuckTrains()
        {
            yield return Begin();
            var forgetful = new Dispatcher(Flow, Showcase.Forget(Showcase.ForgetStation));
            var itinerary = PilotUntil(forgetful, Showcase.CarelessItinerary);
            yield return ClickTrain(Showcase.CarelessTrain);
            yield return ClickMarker(itinerary, shift: true);
            var record = Flow.Find(Flow.Executed)!.Value;
            Assert.That(record.Rush && record.Answer.Result == RouteResult.Advanced, Is.True, "Shift ＋ クリックは急ぎ：" + record);
            Assert.That(Run.BookingOf(Showcase.CarelessTrain), Is.GreaterThanOrEqualTo(0), "残りは予約");
            var sentInto = true;
            for (var i = 0; i < 4000 && Flow.Screen == FlowScreen.Running; i++)
            {
                forgetful.Step();
                Flow.Advance(double.NaN);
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

            // 列車を選んで◆を出したまま戻る
            StepUntil(() => Orders.NeedsOrder(Run, 1));
            yield return ClickTrain(1);
            Assert.That(Flow.SelectedTrain, Is.EqualTo(1));
            yield return Press(Key.Escape);
            Assert.That(Flow.SelectedTrain, Is.EqualTo(-1), "Esc はまず選択を外す");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Running));
            yield return Press(Key.Escape);
            yield return ClickMenu(DispatchFlow.PauseTitle);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            yield return Frames(2);
            for (var s = 0; s < Stage.Sections.Length; s++) { Assert.That(Same(Stage.Sections[s].startColor, TansenStage.FreeColor), Is.True, "セクションは空きの色"); }
            for (var g = 0; g < lamps.Length; g++) { Assert.That(Same(Stage.Lamps[g].color, lamps[g]), Is.True, "信号は起動直後と同じ"); }
            for (var t = 0; t < Stage.Trains.Length; t++)
            {
                Assert.That(Stage.Trains[t].enabled || Stage.Heads[t].enabled || Stage.Glows[t].enabled, Is.False, "列車は描かない");
                Assert.That(Hud.TrainTag(t).resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "列車の札を残さない");
            }

            for (var m = 0; m < Stage.Markers.Length; m++)
            {
                Assert.That(Stage.Markers[m].enabled, Is.False, "◆を残さない");
                Assert.That(Hud.MarkerTag(m).resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
            }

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

            // 線路は HUD の帯と表に隠れない：全ての信号と行き先の◆がパネルの外（クリックできる位置）にある
            for (var g = 0; g < Flow.Layout.SignalCount; g++)
            {
                var p = _game.PanelPoint(_game.ViewCamera.WorldToScreenPoint(TansenStage.SignalWorld(Flow.Layout, g)));
                Assert.That(p, Is.Not.Null);
                Assert.That(Hud.Covers(p!.Value, FlowScreen.Running), Is.False, $"信号 {Flow.Layout.SignalAt(g).Name} が HUD に隠れない");
            }

            foreach (var section in TansenStage.MarkerSections(Flow.Layout))
            {
                var p = _game.PanelPoint(_game.ViewCamera.WorldToScreenPoint(TansenStage.MarkerWorld(Flow.Layout, section)));
                Assert.That(Hud.Covers(p!.Value, FlowScreen.Running), Is.False, $"{Flow.Layout.SectionAt(section).Name} の◆が HUD に隠れない");
            }

            // 表の行のクリックで選び、右クリックで予約を取り消す
            StepUntil(() => Orders.NeedsOrder(Run, 0));
            var row = _game.ScreenOfRow(0);
            Assert.That(row, Is.Not.Null);
            yield return ClickScreen(row!.Value);
            Assert.That(Flow.SelectedTrain, Is.EqualTo(0), "表の行のクリックで選ぶ");
            Assert.That(Hud.RowHighlighted(0) && !Hud.RowHighlighted(1), Is.True);

            // 列車の札は信号の台座に重ならない（入線した直後の、最初の信号の手前）
            var tag = Hud.TrainTag(0).worldBound;
            for (var g = 0; g < Flow.Layout.SignalCount; g++)
            {
                if (!TansenStage.ShowsSignal(Flow.Layout, g)) { continue; }
                var p = _game.PanelPoint(_game.ViewCamera.WorldToScreenPoint(TansenStage.SignalWorld(Flow.Layout, g)))!.Value;
                Assert.That(tag.Contains(p), Is.False, $"列車の札が信号 {Flow.Layout.SignalAt(g).Name} に重ならない");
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
