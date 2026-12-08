#nullable enable
using System.Collections;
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
    public sealed class IncrementalPlayModeTests
    {
        private const string SceneName = "Workshop";
        private const long BaseUtc = 1_700_000_000;

        private TestKeyboard? _keyboard;
        private IncrementalSettings? _tempSettings;

        [SetUp]
        public void SetUp()
        {
            _keyboard = new TestKeyboard();
        }

        [TearDown]
        public void TearDown()
        {
            WorkshopGame.SetOverridesForTests(null, null, null);
            _keyboard?.Dispose();
            _keyboard = null;
            if (_tempSettings != null)
            {
                Object.DestroyImmediate(_tempSettings);
                _tempSettings = null;
            }
        }

        [UnityTest]
        public IEnumerator KeyboardPlaysBuysFacilityAndRefusesWhenInsufficientFunds()
        {
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            WorkshopGame.SetOverridesForTests(null, store, clock);

            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>();
            Assert.That(game, Is.Not.Null);
            yield return WaitForHud(game!);

            Assert.That(game!.Flow.Screen, Is.EqualTo(ScreenState.Title));
            Assert.That(game.Stage.Mismatch(), Is.Null);

            // Space で新規開始
            yield return _keyboard!.Tap(Key.Space);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Playing));

            // 残高 0 で施設 0 を買おうとして拒否
            var balanceBefore = game.Flow.Game!.Balance;
            var totalBefore = game.Flow.Game.TotalProduced;
            yield return _keyboard.Tap(Key.Digit1);
            Assert.That(game.Flow.Game.OwnedCount(0), Is.EqualTo(0));
            Assert.That(game.Flow.Game.Balance, Is.EqualTo(balanceBefore));
            Assert.That(game.Flow.Game.TotalProduced, Is.EqualTo(totalBefore));
            Assert.That(game.Hud!.StatusText, Does.Contain("足りません"));

            // 15 回クリックして施設 0 を購入
            for (var i = 0; i < 15; i++)
            {
                yield return _keyboard.Tap(Key.Space);
            }

            Assert.That(game.Flow.Game.Balance, Is.GreaterThanOrEqualTo(15m));
            yield return _keyboard.Tap(Key.Digit1);
            Assert.That(game.Flow.Game.OwnedCount(0), Is.EqualTo(1));
            Assert.That(game.Hud.RateText, Does.Contain("1 /秒"));
        }

        [UnityTest]
        public IEnumerator SceneReloadAppliesOfflineOnceAndDoesNotDoubleCount()
        {
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            WorkshopGame.SetOverridesForTests(null, store, clock);

            // 1 回目の起動：施設 0 を購入してセーブ
            yield return LoadScene();
            var game1 = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game1);
            yield return _keyboard!.Tap(Key.Space);
            for (var i = 0; i < 15; i++) { yield return _keyboard.Tap(Key.Space); }
            yield return _keyboard.Tap(Key.Digit1);
            yield return _keyboard.Tap(Key.K);
            Assert.That(game1.Flow.Game!.OwnedCount(0), Is.EqualTo(1));

            // 600 秒経過して再起動（シーン再読み込み）
            clock.Advance(600);
            yield return LoadScene();
            var game2 = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game2);
            Assert.That(game2.Flow.CanContinue, Is.True);
            yield return _keyboard.Tap(Key.Space); // つづきから
            Assert.That(game2.Flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(game2.Flow.LastOfflineResult!.Value.Status, Is.EqualTo(OfflineStatus.Applied));
            Assert.That(game2.Flow.LastOfflineResult!.Value.Produced, Is.EqualTo(600m));
            Assert.That(game2.Hud!.BannerText, Does.Contain("オフライン進行"));
            var balanceAfterFirstReload = game2.Flow.Game!.Balance;

            // 同じ時刻のまま再起動 → 二度加算されない
            yield return LoadScene();
            var game3 = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game3);
            yield return _keyboard.Tap(Key.Space);
            Assert.That(game3.Flow.LastOfflineResult!.Value.Status, Is.EqualTo(OfflineStatus.NoElapsed));
            Assert.That(game3.Flow.LastOfflineResult!.Value.Produced, Is.EqualTo(0m));
            Assert.That(game3.Flow.Game!.Balance, Is.GreaterThanOrEqualTo(balanceAfterFirstReload));
            Assert.That(game3.Flow.Game!.Balance, Is.LessThan(balanceAfterFirstReload + 10m));
        }

        [UnityTest]
        public IEnumerator SceneReloadRejectsNegativeElapsedTime()
        {
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc + 1_000);
            WorkshopGame.SetOverridesForTests(null, store, clock);

            yield return LoadScene();
            var game1 = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game1);
            yield return _keyboard!.Tap(Key.Space);
            for (var i = 0; i < 15; i++) { yield return _keyboard.Tap(Key.Space); }
            yield return _keyboard.Tap(Key.Digit1);
            yield return _keyboard.Tap(Key.K);

            clock.Rewind(300);
            yield return LoadScene();
            var game2 = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game2);
            yield return _keyboard.Tap(Key.Space);
            Assert.That(game2.Flow.LastOfflineResult!.Value.Status, Is.EqualTo(OfflineStatus.RejectedNegative));
            Assert.That(game2.Flow.LastOfflineResult!.Value.Produced, Is.EqualTo(0m));
            Assert.That(game2.Hud!.BannerText, Does.Contain("拒否"));
        }

        [UnityTest]
        public IEnumerator GoalReachedShowsResultAndReplayResetsState()
        {
            _tempSettings = ScriptableObject.CreateInstance<IncrementalSettings>();
            _tempSettings.ResetToDefault();
            _tempSettings.GoalAmount = "5";

            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            WorkshopGame.SetOverridesForTests(_tempSettings, store, clock);

            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game);

            yield return _keyboard!.Tap(Key.Space);
            for (var i = 0; i < 5; i++) { yield return _keyboard.Tap(Key.Space); }

            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Result));
            Assert.That(game.Hud!.ResultSummaryText, Does.Contain("累計生産量"));

            // 到達直後の Space / Enter 連打では結果画面をスキップしない
            yield return _keyboard.Tap(Key.Space);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Result));

            // ガード時間経過後も Space ではスキップせず、Enter で再プレイできる
            game.Flow.StepFixedTicks(IncrementalConfig.TickRate);
            yield return null;
            Assert.That(game.Flow.IsResultInputReady, Is.True);
            yield return _keyboard.Tap(Key.Space);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Result));

            yield return _keyboard.Tap(Key.Enter);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(game.Flow.Game!.TotalProduced, Is.EqualTo(0m));
            Assert.That(game.Hud.BalanceText, Is.EqualTo("歯車: 0"));
        }

        [UnityTest]
        public IEnumerator FocusReturnClickIsSuppressedInBothOrdersForHudAndStage()
        {
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            WorkshopGame.SetOverridesForTests(null, store, clock);

            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Title));

            // 順序 1：フォーカス喪失中にクリックが先に来るケース → HUD の「はじめる」相当が抑止される
            game.NotifyFocusForTest(false);
            Assert.That(game.DispatchFromPointer(Intent.StartNew()), Is.False);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Title));

            // 順序 2：フォーカス復帰通知の直後（同フレームおよび次フレーム）のクリックが抑止される
            game.NotifyFocusForTest(true);
            Assert.That(game.DispatchFromPointer(Intent.StartNew()), Is.False);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Title));
            yield return null;
            Assert.That(game.DispatchFromPointer(Intent.StartNew()), Is.False);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Title));

            // 復帰ガード経過後は通常どおり受け付ける
            yield return null;
            Assert.That(game.DispatchFromPointer(Intent.StartNew()), Is.True);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Playing));

            // プレイ中のフォーカス復帰でも施設購入・歯車クリックの両方が抑止される
            game.NotifyFocusForTest(false);
            game.NotifyFocusForTest(true);
            Assert.That(game.DispatchFromPointer(Intent.ClickProduce()), Is.False);
            Assert.That(game.DispatchFromPointer(Intent.BuyFacility(0)), Is.False);
            Assert.That(game.Flow.Game!.TotalClicks, Is.EqualTo(0));
        }

        private static IEnumerator LoadScene()
        {
            var op = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            Assert.That(op, Is.Not.Null);
            while (!op!.isDone) { yield return null; }
            yield return null;
        }

        private static IEnumerator WaitForHud(WorkshopGame game)
        {
            for (var i = 0; i < 60 && game.Hud == null; i++) { yield return null; }
            Assert.That(game.Hud, Is.Not.Null, "HUD が初期化されませんでした。");
        }
    }
}
