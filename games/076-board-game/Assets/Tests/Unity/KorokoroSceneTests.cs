#nullable enable
using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 人の操作は仮想キーボードから送り、確かめたい処理（種類の選択・振る）をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class KorokoroSceneTests
    {
        private const string SceneName = "Korokoro";
        private const int FirstSeed = 7601;
        private const int MaxTicks = 20000;

        private TestKeyboard _keyboard = null!;
        private KorokoroSettings _settings = null!;
        private KorokoroGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<KorokoroSettings>();
            KorokoroGame.SetOverridesForTests(FirstSeed, _settings);
            _quits = 0;
            KorokoroGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<KorokoroGame>();
            Assert.That(_game, Is.Not.Null);
            for (var i = 0; i < 60 && _game.Hud == null; i++) { yield return null; }
            Assert.That(_game.Hud, Is.Not.Null, "HUD が読み込まれる");
            Time.timeScale = 0f;
            yield return Frames(2);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            KorokoroGame.SetOverridesForTests(null, null);
            KorokoroGame.QuitHandler = Application.Quit;
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private PartyFlow Flow => _game.Flow;

        private KorokoroStage Stage => _game.Stage;

        private KorokoroHud Hud => _game.Hud!;

        private static IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++) { yield return null; }
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            yield return Frames(2);
        }

        /// <summary>人の番になるまで（または試合が終わるまで）Tick を進める。</summary>
        private void TickUntilHumanTurn()
        {
            for (var i = 0; i < MaxTicks && Flow.Screen == FlowScreen.Playing && !Flow.CanRoll; i++) { Flow.StepTick(); }
            _game.Render();
        }

        /// <summary>駒・光・サイコロが盤の写しと同じに描かれているか。</summary>
        private void AssertStageMatchesView()
        {
            var board = Flow.Board;
            var view = Flow.View;
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                var expected = KorokoroStage.PieceWorld(board, view.SquareOf(s), s);
                Assert.That((Stage.Pieces[s].transform.position - expected).sqrMagnitude, Is.LessThan(1e-6f), $"座席 {s} の駒");
                Assert.That(Stage.Pieces[s].color.a, Is.EqualTo(view.RestingOf(s) ? KorokoroStage.RestingAlpha : 1f), $"座席 {s} の休みの表示");
            }

            Assert.That(Stage.LandGlowRenderer.enabled, Is.EqualTo(view.LandedSquare >= 0));
            var shown = KorokoroStage.DieShown(Flow);
            Assert.That(Stage.Die.enabled, Is.EqualTo(shown != null));
            for (var i = 0; i < KorokoroStage.Pips; i++)
            {
                Assert.That(Stage.PipRenderers[i].enabled, Is.EqualTo(shown is { } d && KorokoroStage.PipVisible(d.Face, i)), $"目 {i}");
            }
        }

        private void AssertHudMatchesView()
        {
            var view = Flow.View;
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                Assert.That(Hud.CoinsText(s), Is.EqualTo($"コイン {view.CoinsOf(s)}"), $"座席 {s} のコイン");
                Assert.That(Hud.LapsText(s), Is.EqualTo($"{view.LapsOf(s)} 周"), $"座席 {s} の周回");
            }
        }

        /// <summary>タイトルの表示（駒は全員スタート、サイコロと光なし）。</summary>
        private void AssertTitleDisplay()
        {
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Hud.Visible("title"), Is.True);
            Assert.That(Hud.Visible("top"), Is.False);
            Assert.That(Hud.Visible("side"), Is.False);
            Assert.That(Stage.Mismatch(), Is.Null, "Prefab に焼いた試合の始めの表示と同じ");
            Assert.That(Hud.NoticeText, Is.Empty);
        }

        [UnityTest]
        public IEnumerator KeysStartAMatchAndShowTheTurnOrder()
        {
            AssertTitleDisplay();
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            Assert.That(Hud.Visible("howto"), Is.True);
            yield return Press(Key.Space);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Phase, Is.EqualTo(PlayPhase.OrderReveal));
            Assert.That(Hud.Visible("order-reveal"), Is.True);
            var order = Flow.Match!;
            for (var i = 0; i < PartyConfig.Players; i++)
            {
                Assert.That(Hud.OrderRevealText.Contains($"{i + 1}.　{Texts.SeatName(order.OrderAt(i))}", System.StringComparison.Ordinal), Is.True, Hud.OrderRevealText);
            }

            // マスの札は盤の種類と設定の数から
            Assert.That(((UnityEngine.UIElements.Label)Hud.SquareTag(1)).text, Is.EqualTo(Texts.SquareTag(SquareKind.Blue, Flow.Config)));
            yield return Press(Key.Space);
            Assert.That(Flow.Phase, Is.Not.EqualTo(PlayPhase.OrderReveal), "Space で発表を飛ばす");
            Assert.That(Hud.Visible("order-reveal"), Is.False);
        }

        [UnityTest]
        public IEnumerator TheHumanChoosesTheSmallDieAndRollsWithKeys()
        {
            yield return Press(Key.Enter);
            yield return Press(Key.Enter);
            TickUntilHumanTurn();
            yield return Frames(1);
            Assert.That(Flow.CanRoll, Is.True, "人の番が来る");
            Assert.That(Hud.DieBoxOn(DieKind.Normal), Is.True);

            yield return Press(Key.RightArrow);
            Assert.That(Flow.SelectedDie, Is.EqualTo(DieKind.Small));
            Assert.That(Hud.DieBoxOn(DieKind.Small), Is.True);
            Assert.That(Hud.DieBoxOn(DieKind.Normal), Is.False);
            Assert.That(Stage.Die.enabled, Is.True, "選んでいる間は無地のサイコロ");
            Assert.That(Stage.Die.color, Is.EqualTo(KorokoroStage.SmallDie));

            var executed = Flow.Executed;
            var before = Flow.Match!.Player(PartyFlow.HumanSeat);
            yield return Press(Key.Space);
            Assert.That(Flow.Executed, Is.EqualTo(executed + 1), "Space で振る");
            var record = Flow.Find(Flow.Executed)!.Value;
            Assert.That(record.Seat, Is.EqualTo(PartyFlow.HumanSeat));
            Assert.That(record.Die, Is.EqualTo(DieKind.Small));
            Assert.That(record.Result, Is.EqualTo(TurnResult.Done));
            for (var i = 0; i < MaxTicks && !(Flow.View.Mover == PartyFlow.HumanSeat && Flow.View.Face > 0); i++) { Flow.StepTick(); }
            _game.Render();
            Assert.That(Flow.View.Die, Is.EqualTo(DieKind.Small));
            Assert.That(Flow.View.Face, Is.InRange(1, 3), "小さいサイコロの目");
            AssertStageMatchesView();

            // 演出を最後まで進めると、駒は試合の位置に着いている（止まったマスのイベントでずれることもある）
            var face = Flow.View.Face;
            for (var i = 0; i < MaxTicks && Flow.Phase == PlayPhase.Animating; i++)
            {
                Flow.StepTick();
                _game.Render();
                AssertStageMatchesView();
            }

            var after = Flow.Match!.Player(PartyFlow.HumanSeat);
            Assert.That(Flow.View.SquareOf(PartyFlow.HumanSeat), Is.EqualTo(after.Square));
            Assert.That(after.Square == Flow.Board.Ahead(before.Square, face) || Flow.Board.KindAt(Flow.Board.Ahead(before.Square, face)) is SquareKind.Forward or SquareKind.Back or SquareKind.Swap, Is.True);
            yield return Frames(1);
            AssertHudMatchesView();
        }

        [UnityTest]
        public IEnumerator APilotedMatchKeepsTheBoardAndHudInStepAndReturnsToTheStartupTitle()
        {
            yield return Press(Key.Enter);
            yield return Press(Key.Enter);
            var pilot = new Pilot(Flow);
            for (var i = 0; i < MaxTicks && Flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Step();
                Flow.Advance(double.NaN);
                Flow.StepTick();
                _game.Render();
                AssertStageMatchesView();
                if (Flow.Phase == PlayPhase.Choosing) { AssertHudMatchesView(); }
            }

            pilot.Finish();
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            yield return Frames(2);
            AssertHudMatchesView();
            Assert.That(Hud.Visible("result"), Is.True);
            Assert.That(Hud.OutcomeText, Is.EqualTo(Texts.Outcome(Flow.Match!)));
            var standings = Texts.Standings(Flow.Match!);
            for (var i = 0; i < standings.Count; i++) { Assert.That(Hud.StandingText(i), Is.EqualTo(standings[i])); }

            yield return Press(Key.T);
            yield return Frames(1);
            AssertTitleDisplay();
        }

        /// <summary>操縦役で今の試合を結果まで進める（全 Tick を描く）。</summary>
        private void PilotToResult()
        {
            var pilot = new Pilot(Flow);
            for (var i = 0; i < MaxTicks && Flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Step();
                Flow.Advance(double.NaN);
                Flow.StepTick();
                _game.Render();
            }

            pilot.Finish();
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        private void AssertResultMatchesTheMatch()
        {
            var match = Flow.Match!;
            Assert.That(Hud.OutcomeText, Is.EqualTo(Texts.Outcome(match)));
            var standings = Texts.Standings(match);
            for (var i = 0; i < standings.Count; i++) { Assert.That(Hud.StandingText(i), Is.EqualTo(standings[i])); }
            AssertHudMatchesView();
        }

        [UnityTest]
        public IEnumerator RematchWithRShowsTheNewMatchFromTheStart()
        {
            yield return Press(Key.Enter);
            yield return Press(Key.Enter);
            PilotToResult();
            yield return Frames(1);
            AssertResultMatchesTheMatch();
            var firstSeed = Flow.Seed;
            var firstOutcome = Hud.OutcomeText + string.Join("|", Texts.Standings(Flow.Match!));

            // R で新しいシードの試合：駒は全員スタート、コインは初期値、光と目は消え、知らせは新しい手番の順
            yield return Press(Key.R);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Seed, Is.Not.EqualTo(firstSeed), "再戦は新しいシード");
            Assert.That(Flow.Phase, Is.EqualTo(PlayPhase.OrderReveal));
            AssertStageMatchesView();
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                Assert.That(Flow.View.SquareOf(s), Is.Zero);
                Assert.That(Hud.CoinsText(s), Is.EqualTo($"コイン {Flow.Config.StartCoins}"));
            }

            Assert.That(Stage.LandGlowRenderer.enabled, Is.False);
            Assert.That(Stage.Die.enabled, Is.False);
            Assert.That(Hud.Visible("result"), Is.False);
            Assert.That(Hud.NoticeText, Is.EqualTo(Texts.Order(Flow.Match!)));

            // 2 試合目の結果は 2 試合目の数で出る（前の結果の表示を使い回さない、052）
            PilotToResult();
            yield return Frames(1);
            AssertResultMatchesTheMatch();
            Assert.That(Hud.OutcomeText + string.Join("|", Texts.Standings(Flow.Match!)), Is.Not.EqualTo(firstOutcome), "この 2 つのシードは結果が違う");
        }

        [UnityTest]
        public IEnumerator FastForwardIsShownAndToggledWithF()
        {
            yield return Press(Key.Enter);
            yield return Press(Key.Enter);
            Assert.That(Hud.FastText, Is.Empty);
            yield return Press(Key.F);
            Assert.That(Flow.Fast, Is.True);
            Assert.That(Hud.FastText, Is.Not.Empty);
            yield return Press(Key.F);
            Assert.That(Flow.Fast, Is.False);
            Assert.That(Hud.FastText, Is.Empty);
        }

        /// <summary>
        /// 性能（記録用）：操縦役で 20 試合を通し、1 Tick の処理（<see cref="PartyFlow.StepTick"/>。CPU の判断と手番の解決を含む）と、
        /// 描画 1 回（Stage と HUD の <see cref="KorokoroGame.Render"/>）の CPU 時間を分けて計る。1 フレームの上限（<see cref="PlayConfig.MaxTicksPerFrame"/> Tick ＋ 描画 1 回）も計る。
        /// 開発機・PlayMode・バッチ実行の値で、GPU の時間や UI Toolkit の配置の時間は含まない。
        /// </summary>
        [UnityTest]
        public IEnumerator PerformanceOfTicksAndDrawing()
        {
            var ticks = new System.Collections.Generic.List<double>();
            var draws = new System.Collections.Generic.List<double>();
            var frames = new System.Collections.Generic.List<double>();
            var watch = new System.Diagnostics.Stopwatch();
            yield return Press(Key.Enter);
            yield return Press(Key.Enter);
            for (var seed = FirstSeed; seed < FirstSeed + 20; seed++)
            {
                if (seed != FirstSeed) { yield return Press(Key.R); }
                Assert.That(Flow.Seed, Is.EqualTo(seed));
                var pilot = new Pilot(Flow);
                var budget = _settings.Play.MaxTicksPerFrame;
                var frame = 0.0;
                for (var i = 0; i < MaxTicks && Flow.Screen == FlowScreen.Playing; i++)
                {
                    pilot.Step();
                    Flow.Advance(double.NaN);
                    if (Flow.Screen != FlowScreen.Playing) { break; }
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
                        budget = _settings.Play.MaxTicksPerFrame;
                        frame = 0.0;
                    }
                }

                pilot.Finish();
                Assert.That(pilot.Clean, Is.True, $"シード {seed}：" + string.Join(" / ", pilot.Failures));
                yield return Frames(2);
                Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result), $"シード {seed} が結果に着く");
            }

            static double P95(System.Collections.Generic.List<double> xs)
            {
                xs.Sort();
                return xs[(int)System.Math.Ceiling(xs.Count * 0.95) - 1];
            }

            static double Max(System.Collections.Generic.List<double> xs) => xs[xs.Count - 1];
            var report = $"1 Tick {ticks.Count} 回 p95 {P95(ticks):F3} ms・最大 {Max(ticks):F2} ms／描画 {draws.Count} 回 p95 {P95(draws):F3} ms・最大 {Max(draws):F2} ms／"
                + $"上限の 1 フレーム（{_settings.Play.MaxTicksPerFrame} Tick ＋ 描画）{frames.Count} 回 p95 {P95(frames):F2} ms・最大 {Max(frames):F2} ms";
            Debug.Log("[性能] " + report);
            TestContext.WriteLine(report);
            Assert.That(ticks.Count, Is.GreaterThan(20 * 500), "試合の全ての Tick を計る");
            Assert.That(P95(frames), Is.LessThan(8.0), "上限の 1 フレームは 60 fps の半分以内");
        }

        [UnityTest]
        public IEnumerator EscapePausesTheMatchAndTheClock()
        {
            yield return Press(Key.Enter);
            yield return Press(Key.Enter);
            TickUntilHumanTurn();
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Hud.Visible("pause"), Is.True);

            // 一時停止の間は振れない・Tick も進まない
            var executed = Flow.Executed;
            yield return Press(Key.Space);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "Space（決定）でメニューの「続ける」");
            Assert.That(Flow.Executed, Is.EqualTo(executed), "続けるの決定で振らない");
            yield return Press(Key.Escape);
            var version = Flow.View.Version;
            Flow.StepTick();
            Assert.That(Flow.View.Version, Is.EqualTo(version));

            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            yield return Frames(1);
            AssertTitleDisplay();
            Assert.That(_quits, Is.Zero);
        }
    }
}
