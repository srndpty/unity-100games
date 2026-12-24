#nullable enable
using System.Collections;
using System.Globalization;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Unity.Tests
{
    public sealed class CircuitSceneTests
    {
        private TestKeyboard? _keyboard;
        private CircuitGame? _game;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _keyboard = new TestKeyboard();

            // エディタの画面で流しても本物のセーブを読まないよう、シーンより先に決める
            CircuitGame.UseStoreForTests(new MemorySaveStore());
            yield return SceneManager.LoadSceneAsync("Circuit", LoadSceneMode.Single);
            yield return null;

            _game = Object.FindAnyObjectByType<CircuitGame>();
            Assert.IsNotNull(_game, "CircuitGame がシーンに見つかりません。");

            var wait = 0;
            while (_game!.Hud == null && wait < 60)
            {
                wait++;
                yield return null;
            }

            Assert.IsNotNull(_game.Hud, "HUD が初期化されませんでした。");
            Assert.IsNotNull(_game.Stage, "Stage が接続されていません。");
            Assert.IsNull(_game.Stage!.Mismatch(), "Stage Prefab の整合エラーがあります。");

            _game.Reinitialize(new MemorySaveStore());
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            CircuitGame.UseStoreForTests(null);
            _keyboard?.Dispose();
            _keyboard = null;
            yield return null;
        }

        /// <summary>最初の読み込みから隔離されている。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesTheIsolatedStore()
        {
            var store = new MemorySaveStore { ReadFailure = "ロック中" };
            CircuitGame.UseStoreForTests(store);
            yield return SceneManager.LoadSceneAsync("Circuit", LoadSceneMode.Single);
            var game = Object.FindAnyObjectByType<CircuitGame>()!;
            Assert.That(game.FirstStore, Is.SameAs(store));
            Assert.That(game.Flow.LoadState, Is.EqualTo(SaveLoadState.LoadFailed), "Awake の読み込みが差し替えた保存先に届く");
            if (Application.isBatchMode)
            {
                CircuitGame.UseStoreForTests(null);
                yield return SceneManager.LoadSceneAsync("Circuit", LoadSceneMode.Single);
                game = Object.FindAnyObjectByType<CircuitGame>()!;
                Assert.That(game.FirstStore, Is.TypeOf<MemorySaveStore>(), "差し替えを忘れても、バッチ実行ではファイルを使わない");
            }

            Assert.That(CircuitGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var file = (FileSaveStore)CircuitGame.CreateStore(isolated: false);
            Assert.That(file.FilePath, Is.EqualTo(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.persistentDataPath, "circuit-save.txt"))), "通常プレイは従来の場所");
        }

        [UnityTest]
        public IEnumerator EditTextStepForwardBackAndVerifyWithKeyboard()
        {
            var game = _game!;
            var hud = game.Hud!;
            var kb = _keyboard!;

            Assert.AreEqual(ScreenId.Title, game.Flow.Screen);
            Assert.IsTrue(game.Dispatch(CircuitIntent.StartSelect()));
            Assert.IsTrue(game.Dispatch(CircuitIntent.OpenPuzzle(0)));
            yield return null;

            // TextField 変更コールバック経由でエラー原文を入力し F10 でエラー表示確認
            hud.CodeField.value = "mov out acc";
            yield return null;
            Assert.AreEqual("mov out acc", game.Flow.CurrentSource);

            yield return kb.Tap(Key.F10);
            Assert.AreEqual(ScreenId.Bench, game.Flow.Screen);
            Assert.Greater(game.Flow.DiagnosticCount, 0);
            Assert.IsNotEmpty(hud.ErrorLabel.text);

            // 正解を入力し F10（ステップ進む）→ F9（ステップ戻る）→ F6（検証）
            hud.CodeField.value = "mov in0 acc\nmov acc out";
            yield return null;

            yield return kb.Tap(Key.F10);
            Assert.AreEqual(ScreenId.Trace, game.Flow.Screen);
            Assert.AreEqual(1, game.Flow.TraceCursor);
            var st1 = game.Flow.CurrentTraceState;
            Assert.AreEqual(st1.Pc.ToString(CultureInfo.InvariantCulture), hud.RegPcLabel.text);
            Assert.AreEqual(st1.Acc.ToString(CultureInfo.InvariantCulture), hud.RegAccLabel.text);

            yield return kb.Tap(Key.F9);
            Assert.AreEqual(0, game.Flow.TraceCursor);

            yield return kb.Tap(Key.F6);
            Assert.AreEqual(ScreenId.Result, game.Flow.Screen);
            Assert.IsTrue(game.Flow.LastPassed);
            StringAssert.Contains("合格", hud.ResultTitleLabel.text);
        }

        [UnityTest]
        public IEnumerator InfiniteLoopHaltsAtStepLimitInLiveScene()
        {
            var game = _game!;
            var hud = game.Hud!;
            var kb = _keyboard!;

            game.Dispatch(CircuitIntent.StartSelect());
            game.Dispatch(CircuitIntent.OpenPuzzle(0));
            hud.CodeField.value = "loop:\njmp loop";
            yield return null;

            yield return kb.Tap(Key.F10);
            Assert.AreEqual(ScreenId.Trace, game.Flow.Screen);
            yield return kb.Tap(Key.End);

            Assert.AreEqual(HaltReason.StepLimit, game.Flow.CurrentTraceState.Halt);
            StringAssert.Contains("上限", hud.HaltBannerLabel.text);
        }

        [UnityTest]
        public IEnumerator PilotSolvesAllTenPuzzlesAndPersistsAcrossReload()
        {
            var game = _game!;
            var store = new MemorySaveStore();
            game.Reinitialize(store);
            yield return null;

            var report = Pilot.SolveAll(game.Flow);
            Assert.IsTrue(report.CompletedAll, report.FailureReason);
            Assert.AreEqual(10, game.Flow.Progress.SolvedCount);
            game.RenderAll();
            yield return null;

            // セーブから再初期化して全問クリアとスコアが復元される
            game.Reinitialize(store);
            yield return null;
            Assert.AreEqual(ScreenId.Title, game.Flow.Screen);
            Assert.AreEqual(10, game.Flow.Progress.SolvedCount);
            Assert.IsTrue(game.Flow.Progress.AllSolved);
        }

        [UnityTest]
        public IEnumerator ReturnToTitleMatchesInitialScreen()
        {
            var game = _game!;
            var kb = _keyboard!;

            Assert.AreEqual(ScreenId.Title, game.Flow.Screen);
            game.Dispatch(CircuitIntent.StartSelect());
            Assert.AreEqual(ScreenId.Select, game.Flow.Screen);

            yield return kb.Tap(Key.Escape);
            Assert.AreEqual(ScreenId.Title, game.Flow.Screen);
        }

        [UnityTest]
        public IEnumerator F1TogglesInstructionReferenceFromBenchWithoutLosingCode()
        {
            var game = _game!;
            var hud = game.Hud!;
            var kb = _keyboard!;

            game.Dispatch(CircuitIntent.StartSelect());
            game.Dispatch(CircuitIntent.OpenPuzzle(0));
            hud.CodeField.value = "mov in0 out";
            yield return null;

            yield return kb.Tap(Key.F1);
            Assert.AreEqual(ScreenId.HowTo, game.Flow.Screen);
            Assert.AreEqual(ScreenId.Bench, game.Flow.HowToReturnScreen);

            yield return kb.Tap(Key.F1);
            Assert.AreEqual(ScreenId.Bench, game.Flow.Screen);
            Assert.AreEqual("mov in0 out", game.Flow.CurrentSource);
        }

        [UnityTest]
        public IEnumerator F2OpensAndClosesProgressiveHintsFromBench()
        {
            var game = _game!;
            var hud = game.Hud!;
            var kb = _keyboard!;

            game.Dispatch(CircuitIntent.StartSelect());
            game.Dispatch(CircuitIntent.OpenPuzzle(0));
            hud.CodeField.value = "mov in0 out";
            yield return null;

            yield return kb.Tap(Key.F2);
            Assert.AreEqual(ScreenId.Hint, game.Flow.Screen);
            Assert.AreEqual(1, game.Flow.RevealedHintCount);

            Assert.IsTrue(game.Dispatch(CircuitIntent.RevealNextHint()));
            Assert.AreEqual(2, game.Flow.RevealedHintCount);

            yield return kb.Tap(Key.F2);
            Assert.AreEqual(ScreenId.Bench, game.Flow.Screen);
            Assert.AreEqual("mov in0 out", game.Flow.CurrentSource);
        }

        [UnityTest]
        public IEnumerator FocusRestoreClickRemainsSuppressedUntilNextFreshPointerDown()
        {
            var game = _game!;
            yield return null;

            // フォーカス喪失 → 復帰フレームで押下
            game.NotifyFocusForTest(false);
            Assert.IsFalse(game.CanAcceptClick());

            game.NotifyFocusForTest(true);
            game.NotifyPointerDownForTest();
            Assert.IsFalse(game.CanAcceptClick());

            // 複数フレーム押し続けてから離す（Button.clicked）タイミングでも拒否される
            yield return null;
            yield return null;
            Assert.IsFalse(game.CanAcceptClick());

            // 改めて通常フレームで押下すればクリックを受理する
            game.NotifyPointerDownForTest();
            Assert.IsTrue(game.CanAcceptClick());
        }

        [UnityTest]
        public IEnumerator SceneReloadReinitializesCleanly()
        {
            yield return SceneManager.LoadSceneAsync("Circuit", LoadSceneMode.Single);
            yield return null;
            var reloaded = Object.FindAnyObjectByType<CircuitGame>();
            Assert.IsNotNull(reloaded);
            Assert.AreEqual(ScreenId.Title, reloaded!.Flow.Screen);
        }
    }
}
