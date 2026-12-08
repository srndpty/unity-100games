#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
    /// 実シーンの PlayMode テスト。<c>Time.timeScale = 0</c> で実時間を止め、Tick はテストから進める（015）。
    /// 人の操作は仮想キーボードから送り、確かめたい処理（カーソルの移動・スイング・球種とコースの選択・リリース）をテスト側から呼ばない（013）。
    /// </summary>
    public sealed class SanninSceneTests
    {
        private const string SceneName = "Sannin";
        private const int FirstSeed = 7701;
        private const int MaxTicks = 60 * 60 * 40;

        private TestKeyboard _keyboard = null!;
        private SanninSettings _settings = null!;
        private SanninGame _game = null!;
        private int _quits;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<SanninSettings>();
            SanninGame.SetOverridesForTests(FirstSeed, _settings);
            _quits = 0;
            SanninGame.QuitHandler = () => _quits++;
            _keyboard = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            _game = Object.FindAnyObjectByType<SanninGame>();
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
            SanninGame.SetOverridesForTests(null, null);
            SanninGame.QuitHandler = Application.Quit;
            _keyboard.Dispose();
            Object.Destroy(_settings);
            yield return null;
        }

        private BallFlow Flow => _game.Flow;

        private BallGame Current => _game.Flow.Game!;

        private SanninStage Stage => _game.Stage;

        private SanninHud Hud => _game.Hud!;

        private static IEnumerator Frames(int n)
        {
            for (var i = 0; i < n; i++) { yield return null; }
        }

        private IEnumerator Press(Key key)
        {
            yield return _keyboard.Tap(key);
            yield return Frames(2);
        }

        private static bool Visible(VisualElement e) => e.resolvedStyle.display != DisplayStyle.None && e.style.display != DisplayStyle.None;

        private IEnumerator StartMatch()
        {
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            yield return Press(Key.Space);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        /// <summary>条件が成り立つまで Tick を進める（人の席は何もしない）。</summary>
        private void TickUntil(System.Func<bool> condition, string what)
        {
            for (var i = 0; i < MaxTicks && !condition(); i++) { Flow.StepTick(); }
            Assert.That(condition(), Is.True, what);
            _game.Render();
        }

        /// <summary>球場の部品が Core の今の Tick の状態と同じ位置に描かれているか（補間しない）。</summary>
        private void AssertStageMatchesCore()
        {
            var game = Current;
            var pitchView = SanninView.PitchViewFor(Flow);
            var camera = _game.ViewCamera.transform;
            Assert.That((camera.position - (pitchView ? SanninView.PitchPosition : SanninView.FieldPosition)).sqrMagnitude, Is.LessThan(1e-6f), "カメラの視点");
            var scale = SanninStage.PeopleScale(pitchView);
            var tick = game.PhaseTick;
            var play = game.Phase == BallPhase.InPlay ? game.Play : null;
            var config = game.Config;
            for (var f = 0; f < FieldLayout.Fielders; f++)
            {
                var at = play == null ? FieldLayout.FielderHome((Fielder)f) : play.FielderAt((Fielder)f, tick, config.FielderReactTicks, config.FielderSpeed);
                var t = Stage.FielderOf((Fielder)f).transform;
                Assert.That((t.localPosition - SanninStage.Standing(at, scale)).sqrMagnitude, Is.LessThan(1e-6f), $"野手 {(Fielder)f}");
                Assert.That((t.localScale - SanninStage.Body(scale)).sqrMagnitude, Is.LessThan(1e-6f), $"野手 {(Fielder)f} の大きさ");
            }

            switch (game.Phase)
            {
                case BallPhase.InFlight:
                    var (x, depth, height) = game.Flight!.Value.At(tick);
                    Assert.That(Stage.Ball.gameObject.activeSelf, Is.True);
                    Assert.That((Stage.Ball.localPosition - new Vector3(x / 1000f, height / 1000f, depth / 1000f)).sqrMagnitude, Is.LessThan(1e-6f), "投球中の球");
                    break;
                case BallPhase.InPlay:
                    var (ground, h) = play!.BallAt(tick);
                    Assert.That(Stage.Ball.gameObject.activeSelf, Is.True);
                    Assert.That((Stage.Ball.localPosition - SanninStage.World(ground, h)).sqrMagnitude, Is.LessThan(1e-6f), "打球");
                    break;
            }

            var batting = game.Phase is BallPhase.PitchSelect or BallPhase.Windup or BallPhase.InFlight or BallPhase.PitchResult;
            Assert.That(Stage.Batter.gameObject.activeSelf, Is.EqualTo(batting), "打者は打席の間だけ");
            Assert.That(Stage.Cursor.gameObject.activeSelf, Is.EqualTo(batting), "カーソルは打席の間だけ");
            if (batting)
            {
                Assert.That((Stage.Cursor.localPosition - (SanninStage.Plate(game.Cursor) + new Vector3(0f, 0f, -0.02f))).sqrMagnitude, Is.LessThan(1e-6f), "カーソルの位置");
            }

            // 走者：打球の間は動いている走者（アウト・生還の後は消える）、それ以外は塁の上の人数
            int expected;
            if (play != null)
            {
                expected = play.Runners.Count(m => !((m.OutTick >= 0 && tick >= m.OutTick) || (m.To >= 4 && tick >= m.Arrive)));
            }
            else
            {
                expected = game.Phase is BallPhase.Change or BallPhase.GameOver ? 0 : Enumerable.Range(1, 3).Count(game.Bases.Occupied);
            }

            var shown = Enumerable.Range(0, 4).Count(i => Stage.Runner(i).gameObject.activeSelf);
            Assert.That(shown, Is.EqualTo(expected), $"走者の数（{game.Phase} Tick {tick}）");
        }

        /// <summary>HUD の得点・カウント・塁が Core と同じか。</summary>
        private void AssertHudMatchesCore()
        {
            var game = Current;
            Assert.That(Hud.ScoreLabel.text, Is.EqualTo($"{game.Team(0).Name} {game.Runs(0)} - {game.Runs(1)} {game.Team(1).Name}"));
            var count = Hud.CountLabel.text;
            // 丸は枠の数まで（四球・三振・3 アウト目の瞬間は枠いっぱい）
            Assert.That(count.Count(c => c == '●'), Is.EqualTo(Mathf.Min(game.Balls, 3) + Mathf.Min(game.Strikes, 2) + Mathf.Min(game.Outs, 2)), count);
            for (var b = 1; b <= 3; b++)
            {
                Assert.That(Hud.BaseMark(b).style.backgroundColor.value == SanninHud.BoxOn, Is.EqualTo(game.Bases.Occupied(b)), $"塁 {b}");
            }
        }

        /// <summary>Stage・カメラ・HUD の見た目の写し（タイトルへ戻った表示と起動直後の比較用）。見えている部品の置き方・大きさ・素材と、見えない部品の名前。</summary>
        private string Snapshot()
        {
            var parts = new List<string>();
            foreach (var t in Stage.GetComponentsInChildren<Transform>(true))
            {
                // 見えない部品は「見えない」ことだけ比べる（位置は次に出すときに決まる）
                if (!t.gameObject.activeInHierarchy)
                {
                    parts.Add($"{t.name} hidden");
                    continue;
                }

                var r = t.GetComponent<Renderer>();
                parts.Add($"{t.name} {t.gameObject.activeSelf} {t.localPosition:F4} {t.localScale:F4} {t.localRotation:F4} {(r != null ? r.sharedMaterial.name : "-")}");
            }

            var camera = _game.ViewCamera;
            parts.Add($"camera {camera.transform.position:F4} {camera.transform.rotation:F4} {camera.fieldOfView}");
            parts.Add($"hud {Visible(Hud.TitleWindow)} {Visible(Hud.ResultWindow)} '{Hud.NoticeLabel.text}' '{Hud.ScoreLabel.text}' '{Hud.CountLabel.text}'");
            return string.Join("\n", parts);
        }

        private static string FirstDifference(string a, string b)
        {
            var x = a.Split('\n');
            var y = b.Split('\n');
            for (var i = 0; i < Mathf.Min(x.Length, y.Length); i++)
            {
                if (x[i] != y[i]) { return $"{x[i]} ／ {y[i]}"; }
            }

            return $"行数 {x.Length} ／ {y.Length}";
        }

        [UnityTest]
        public IEnumerator TheTitleShowsTheShippedPrefabAndKeysStartTheMatch()
        {
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(Visible(Hud.TitleWindow), Is.True);
            Assert.That(Stage.Mismatch(), Is.Null, "タイトルの表示は Prefab に置いた表示と同じ");
            Assert.That(Hud.NoticeLabel.text, Is.Empty);
            yield return StartMatch();
            yield return Frames(1);
            Assert.That(Flow.HumanBats, Is.True, "人のチームが先攻");
            Assert.That(Visible(Hud.TitleWindow), Is.False);
            AssertStageMatchesCore();
            AssertHudMatchesCore();
        }

        [UnityTest]
        public IEnumerator TheHumanSteersTheCursorWithArrowsAndSwingsWithSpace()
        {
            yield return StartMatch();
            TickUntil(() => Current.Phase == BallPhase.InFlight && Flow.HumanBats, "CPU が投げる");
            var start = Current.Cursor;

            // 右矢印を押している間だけカーソルが右へ動く
            _keyboard.Hold(Key.RightArrow);
            yield return Frames(2);
            Assert.That(Current.SteerX, Is.EqualTo(1), "押した矢印の向き");
            Flow.StepTick();
            Flow.StepTick();
            Flow.StepTick();
            _game.Render();
            Assert.That(Current.Cursor.X, Is.GreaterThan(start.X), "右へ動く");
            Assert.That(Current.Cursor.Y, Is.EqualTo(start.Y));
            AssertStageMatchesCore();

            _keyboard.Hold();
            yield return Frames(2);
            Assert.That(Current.SteerX, Is.Zero, "離すと止まる");
            var stopped = Current.Cursor;
            Flow.StepTick();
            Flow.StepTick();
            Assert.That(Current.Cursor, Is.EqualTo(stopped));

            // Space でスイング（受付の記録にスイングの命令が残る）
            Assert.That(Flow.CanSwing, Is.True);
            yield return Press(Key.Space);
            Assert.That(Current.SwingTick, Is.GreaterThanOrEqualTo(0), "スイングした");
            Assert.That(Flow.CanSwing, Is.False);
            _game.Render();
            AssertStageMatchesCore();

            // 判定まで進めると、知らせと HUD が Core と同じ
            TickUntil(() => Current.Phase != BallPhase.InFlight, "1 球の判定");
            yield return Frames(1);
            Assert.That(Hud.NoticeLabel.text, Is.Not.Empty, "判定の知らせ");
            AssertHudMatchesCore();
        }

        [UnityTest]
        public IEnumerator TheHumanChoosesAPitchAndReleasesWithTheGauge()
        {
            yield return StartMatch();

            // 表は操縦役に打たせて、人の投球まで進める
            var pilot = new Pilot(Flow);
            for (var i = 0; i < MaxTicks && !Flow.CanStartPitch; i++)
            {
                pilot.Step();
                Flow.Advance(double.NaN);
                Flow.StepTick();
            }

            pilot.Finish();
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(Flow.CanStartPitch, Is.True, "人の投球が来る");
            _game.Render();
            yield return Frames(1);
            Assert.That(SanninView.PitchViewFor(Flow), Is.True);
            Assert.That(Stage.CourseMark.gameObject.activeSelf, Is.True, "狙いの印");

            // 2 でカーブ、上矢印と右矢印でコース
            yield return Press(Key.Digit2);
            Assert.That(Flow.SelectedKind, Is.EqualTo(PitchKind.Curve));
            var before = Flow.SelectedCourse;
            yield return Press(Key.UpArrow);
            yield return Press(Key.RightArrow);
            var course = Flow.SelectedCourse;
            Assert.That(course, Is.Not.EqualTo(before), "矢印でコースが変わる");
            Assert.That(Hud.CourseCell(course).style.backgroundColor.value, Is.EqualTo(SanninHud.BoxOn), "選んだコースの枠");
            Assert.That((Stage.CourseMark.localPosition - (SanninStage.Plate(course.Target) + new Vector3(0f, 0f, -0.01f))).sqrMagnitude, Is.LessThan(1e-6f), "狙いの印の位置");

            // Space で決定 → ゲージ。もう一度 Space でリリース
            yield return Press(Key.Space);
            Assert.That(Current.Phase, Is.EqualTo(BallPhase.Windup));
            Assert.That(Current.PitchKind, Is.EqualTo(PitchKind.Curve));
            Assert.That(Current.Course, Is.EqualTo(course));
            Assert.That(Visible(Hud.Gauge), Is.True, "ゲージが出る");
            for (var i = 0; i < 10; i++) { Flow.StepTick(); }
            _game.Render();
            Assert.That(Hud.GaugeFillElement.style.width.value.value, Is.EqualTo(Current.GaugeValue * 100f / Gauge.Top).Within(0.01f), "ゲージの長さ");
            yield return Press(Key.Space);
            Assert.That(Current.Phase, Is.EqualTo(BallPhase.InFlight), "リリースで球が飛ぶ");
            for (var i = 0; i < 5; i++) { Flow.StepTick(); }
            _game.Render();
            AssertStageMatchesCore();
        }

        [UnityTest]
        public IEnumerator APilotedMatchKeepsTheFieldAndHudInStepAndReturnsToTheStartupTitle()
        {
            var startup = Snapshot();
            yield return StartMatch();
            var pilot = new Pilot(Flow);
            var phases = new HashSet<BallPhase>();
            for (var i = 0; i < MaxTicks && Flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Step();
                Flow.Advance(double.NaN);
                Flow.StepTick();
                if (Flow.Screen != FlowScreen.Playing) { break; }
                _game.Render();
                phases.Add(Current.Phase);
                AssertStageMatchesCore();
                if (i % 30 == 0)
                {
                    yield return null;
                    AssertHudMatchesCore();
                }
            }

            pilot.Finish();
            Assert.That(pilot.Clean, Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(phases, Has.Member(BallPhase.InPlay).And.Member(BallPhase.InFlight).And.Member(BallPhase.Change), "打球・投球・攻守交代を描いた");
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            yield return Frames(2);
            Assert.That(Visible(Hud.ResultWindow), Is.True);
            Assert.That(Hud.OutcomeLabel.text, Is.EqualTo(Texts.Outcome(Current)));
            AssertHudMatchesCore();

            yield return Press(Key.T);
            yield return Frames(1);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            var back = Snapshot();
            Assert.That(back, Is.EqualTo(startup), "タイトルへ戻った表示が起動直後と同じ（021）：" + FirstDifference(back, startup));
        }

        [UnityTest]
        public IEnumerator RematchWithRStartsANewSeedFromTheTop()
        {
            yield return StartMatch();
            var pilot = new Pilot(Flow);
            for (var i = 0; i < MaxTicks && Flow.Screen == FlowScreen.Playing; i++)
            {
                pilot.Step();
                Flow.Advance(double.NaN);
                Flow.StepTick();
            }

            pilot.Finish();
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Result));
            var firstSeed = Flow.Seed;
            yield return Frames(1);
            var lastNotice = Hud.NoticeLabel.text;
            Assert.That(lastNotice, Is.Not.Empty, "結果の知らせ");
            yield return Press(Key.R);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing));
            Assert.That(Flow.Seed, Is.Not.EqualTo(firstSeed), "再戦は新しいシード");
            Assert.That(Current.Inning, Is.Zero);
            Assert.That(Current.Runs(0) + Current.Runs(1), Is.Zero);
            yield return Frames(1);
            Assert.That(Visible(Hud.ResultWindow), Is.False);
            Assert.That(Hud.NoticeLabel.text, Is.Not.EqualTo(lastNotice), "前の試合の知らせを残さない（052）");
            Assert.That(Hud.NoticeLabel.text.Contains(Current.Batter.Name, System.StringComparison.Ordinal), Is.True, "新しい試合の最初の打者：" + Hud.NoticeLabel.text);
            AssertStageMatchesCore();
            AssertHudMatchesCore();
        }

        [UnityTest]
        public IEnumerator EscapePausesTheMatchAndTheClock()
        {
            yield return StartMatch();
            TickUntil(() => Current.Phase == BallPhase.InFlight, "CPU が投げる");
            yield return Press(Key.Escape);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = Current.PhaseTick;
            var ticks = Flow.Ticks;
            Flow.StepTick();
            Assert.That(Current.PhaseTick, Is.EqualTo(tick), "一時停止の間は Tick が進まない");
            Assert.That(Flow.Ticks, Is.EqualTo(ticks));

            yield return Press(Key.Space);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Playing), "Space で「続ける」");
            Assert.That(Current.SwingTick, Is.LessThan(0), "続けるの決定でスイングしない");
            yield return Press(Key.Escape);
            yield return Press(Key.DownArrow);
            yield return Press(Key.Enter);
            Assert.That(Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(_quits, Is.Zero);
        }

        [UnityTest]
        public IEnumerator FastForwardIsToggledWithF()
        {
            yield return StartMatch();
            Assert.That(Flow.Fast, Is.False);
            yield return Press(Key.F);
            Assert.That(Flow.Fast, Is.True);
            yield return Press(Key.F);
            Assert.That(Flow.Fast, Is.False);
        }

        [UnityTest]
        public IEnumerator TheShippedSettingsAssetValidates()
        {
            // 上書きなしでシーンを読み直し、シーンが参照する設定アセットで始まることを確かめる
            SanninGame.SetOverridesForTests(FirstSeed, null);
            yield return SceneManager.LoadSceneAsync(SceneName);
            yield return null;
            var game = Object.FindAnyObjectByType<SanninGame>();
            Assert.That(game.Settings, Is.Not.SameAs(_settings));
            Assert.DoesNotThrow(game.Settings.Validate);
            Assert.That(Playability.Problems(game.Settings.ToBallConfig(), game.Settings.ToFlowConfig()), Is.Empty, "出荷の設定で遊べる");
        }
    }
}
