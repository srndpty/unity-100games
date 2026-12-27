#nullable enable
using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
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

            // エディタの画面で流しても本物のセーブを読まないよう、シーンより先に決める
            WorkshopGame.SetOverridesForTests(null, new MemorySaveStore(), null);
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

        /// <summary>最初の読み込みから隔離されている。本物のセーブには触れず、選んだ保存先の種類とパスだけを見る。</summary>
        [UnityTest]
        public IEnumerator FirstReadUsesTheIsolatedStore()
        {
            var store = new MemorySaveStore { ReadFailure = "ロック中" };
            WorkshopGame.SetOverridesForTests(null, store, null);
            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            Assert.That(game.FirstStore, Is.SameAs(store));
            Assert.That(game.Flow.SaveStatus, Is.EqualTo(SaveSlotStatus.IoFailed), "Awake の読み込みが差し替えた保存先に届く");
            if (Application.isBatchMode)
            {
                WorkshopGame.SetOverridesForTests(null, null, null);
                yield return LoadScene();
                game = Object.FindAnyObjectByType<WorkshopGame>()!;
                Assert.That(game.FirstStore, Is.TypeOf<MemorySaveStore>(), "差し替えを忘れても、バッチ実行ではファイルを使わない");
                Assert.That(game.Clock, Is.TypeOf<SystemClock>(), "時計を止めるのは撮影だけ");
            }

            Assert.That(WorkshopGame.CreateStore(isolated: true), Is.TypeOf<MemorySaveStore>());
            var file = (FileSaveStore)WorkshopGame.CreateStore(isolated: false);
            Assert.That(file.FilePath, Is.EqualTo(System.IO.Path.GetFullPath(
                System.IO.Path.Combine(Application.persistentDataPath, "incremental.sav"))), "通常プレイは従来の場所");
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

        /// <summary>読めないセーブがあるときの Space は読み直しで、押し続け・連打でも新規開始や続きからに当たらない。</summary>
        [UnityTest]
        public IEnumerator UnreadableSaveIsRereadBySpaceAndNeverOverwritten()
        {
            var original = ProgressedSave();
            var store = new MemorySaveStore { Content = original, ReadFailure = "他のプロセスが使用中です" };
            WorkshopGame.SetOverridesForTests(null, store, new FakeClock(BaseUtc + 100));
            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game);
            Assert.That(game.Hud!.TitlePrimaryButton.text, Is.EqualTo("セーブを読み直す"));
            Assert.That(game.Hud.TitleNoticeText, Does.Contain("使用中"));

            yield return _keyboard!.Tap(Key.Space);
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Title));

            // 読めるようになってから押し続けても、読み直すだけ
            store.ReadFailure = null;
            _keyboard.Hold(Key.Space);
            yield return new WaitForSecondsRealtime(1.2f);
            _keyboard.Hold();
            yield return null;
            Assert.That((game.Flow.Screen, game.Flow.FoundSave), Is.EqualTo((ScreenState.Title, true)));
            Assert.That(game.Hud.TitlePrimaryButton.text, Does.Contain("つづきから"));
            Assert.That((store.Content, store.Writes), Is.EqualTo((original, 0)));

            yield return _keyboard.Tap(Key.Space);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(game.Flow.LastOfflineResult!.Value.Produced, Is.EqualTo(100m));
        }

        /// <summary>「さいしょから」は確かめる。Space・Enter・Esc はやめる側、Y とボタンだけが上書きする。</summary>
        [UnityTest]
        public IEnumerator StartNewOverAnExistingSaveAsksFirst()
        {
            var original = ProgressedSave();
            var store = new MemorySaveStore { Content = original };
            WorkshopGame.SetOverridesForTests(null, store, new FakeClock(BaseUtc + 100));
            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game);
            foreach (var key in new[] { Key.Space, Key.Enter, Key.Escape })
            {
                Submit(game.Hud!.StartNewButton);
                ClickAnswer(game.Hud.ConfirmYesButton);
                yield return _keyboard!.Tap(Key.Y);
                Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Confirm), "開いた直後の決定は捨てる");
                Assert.That(game.Hud.ConfirmText, Does.Contain("失われます"));
                yield return new WaitForSecondsRealtime(1.2f);
                yield return _keyboard.Tap(key);
                Assert.That((game.Flow.Screen, store.Content, store.Writes), Is.EqualTo((ScreenState.Title, original, 0)));
                yield return new WaitForSecondsRealtime(1.2f);
            }

            Submit(game.Hud!.StartNewButton);
            yield return new WaitForSecondsRealtime(1.2f);
            ClickAnswer(game.Hud.ConfirmYesButton);
            Assert.That((game.Flow.Screen, store.Writes), Is.EqualTo((ScreenState.Playing, 1)));
            Assert.That(game.Flow.Game!.TotalProduced, Is.EqualTo(0m));
        }

        /// <summary>保留のまま遊んでいる間は理由を出し続け、フォーカス喪失では確認を開かない。</summary>
        [UnityTest]
        public IEnumerator HeldSaveIsShownAndFocusLossDoesNotOpenTheConfirm()
        {
            var original = ProgressedSave();
            var store = new MemorySaveStore { Content = original, ReadFailure = "他のプロセスが使用中です" };
            WorkshopGame.SetOverridesForTests(null, store, new FakeClock(BaseUtc + 100));
            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game);
            Submit(game.Hud!.StartNewButton);
            store.ReadFailure = null;
            game.NotifyFocusForTest(false);
            game.NotifyFocusForTest(true);
            yield return null;
            Assert.That((game.Flow.Screen, store.Content), Is.EqualTo((ScreenState.Playing, original)));
            Assert.That(game.Hud.StatusText, Does.Contain("保存を保留中"));
            yield return _keyboard!.Tap(Key.K);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Confirm));
            yield return new WaitForSecondsRealtime(1.2f);
            yield return _keyboard.Tap(Key.Y);
            Assert.That((game.Flow.Screen, store.Writes), Is.EqualTo((ScreenState.Playing, 1)));
            Assert.That(game.Hud.StatusText, Does.Not.Contain("保存を保留中"));
        }

        /// <summary>
        /// 結果画面の保存状態欄は、保留の理由と次の操作を出す。直前の購入・購入の失敗の文は出さない。
        /// 確認をやめても理由が残り、上書きできたら消える。
        /// </summary>
        [UnityTest]
        public IEnumerator ResultShowsWhyTheSaveIsHeld([Values(true, false)] bool bought)
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 20m;
            var original = IncrementalSaveCodec.Encode(new IncrementalGame(config, BaseUtc));
            var store = new MemorySaveStore { Content = original, ReadFailure = "他のプロセスが使用中です" };
            yield return LoadWithGoal20(store);
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            Submit(game.Hud!.StartNewButton);
            Click(game, bought ? 15 : 14);
            yield return _keyboard!.Tap(Key.Digit1);
            Assert.That(game.Hud.StatusText, Does.Contain(bought ? "購入しました" : "足りません"));
            Click(game, bought ? 5 : 6);
            yield return null;
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Result));
            Assert.That(game.Hud.ResultSaveText, Does.Contain("保存を保留中").And.Contain("読めません").And.Contain("K で"));
            Assert.That(game.Hud.ResultSaveText, Does.Not.Contain("購入").And.Not.Contain("足りません"));

            // 復旧した後の K は確認を開く。やめると、今の理由に替わる
            store.ReadFailure = null;
            yield return PassGuard(game);
            yield return _keyboard.Tap(Key.K);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Confirm));
            yield return PassGuard(game);
            yield return _keyboard.Tap(Key.Escape);
            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Result));
            Assert.That(game.Hud.ResultSaveText, Does.Contain("別のセーブが見つかりました").And.Contain("K で"));
            Assert.That(game.Hud.ResultSaveText, Does.Not.Contain("購入").And.Not.Contain("使用中"));

            yield return PassGuard(game);
            Submit(game.Hud.ResultSaveButton);
            yield return PassGuard(game);
            yield return _keyboard.Tap(Key.Y);
            yield return null;
            Assert.That((game.Flow.Screen, game.Flow.IsResultSaved, store.Writes), Is.EqualTo((ScreenState.Result, true, 1)));
            Assert.That(game.Hud.ResultSaveText, Is.Empty);
        }

        /// <summary>古い「セーブしました」は出さず、今の失敗の理由だけを出す。やり直しが通れば消える。</summary>
        [UnityTest]
        public IEnumerator ResultShowsTheCurrentSaveFailureOnly()
        {
            var store = new MemorySaveStore();
            yield return LoadWithGoal20(store);
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            Submit(game.Hud!.StartNewButton);
            Click(game, 10);
            yield return _keyboard!.Tap(Key.K);
            Assert.That(game.Hud.StatusText, Does.Contain("セーブしました"));
            store.WriteFailure = "ディスクがいっぱいです";
            Click(game, 10);
            yield return null;
            Assert.That(game.Hud.ResultSaveText, Does.Contain("ディスクがいっぱいです").And.Contain("K で"));
            Assert.That(game.Hud.ResultSaveText, Does.Not.Contain("セーブしました"));

            store.WriteFailure = "書き込み権限がありません";
            yield return PassGuard(game);
            yield return _keyboard.Tap(Key.K);
            Assert.That(game.Hud.ResultSaveText, Does.Contain("権限がありません").And.Not.Contain("ディスク"));
            store.WriteFailure = null;
            Submit(game.Hud.ResultSaveButton);
            yield return null;
            Assert.That((game.Flow.IsResultSaved, game.Hud.ResultSaveText), Is.EqualTo((true, "")));
        }

        /// <summary>確認を閉じた直後の Esc・K の連打とボタンの 2 度押しは、下の画面を動かさない。</summary>
        [UnityTest]
        public IEnumerator MashingAfterTheConfirmClosesDoesNothing([Values(true, false)] bool paused)
        {
            var store = new MemorySaveStore { Content = ProgressedSave(), ReadFailure = "他のプロセスが使用中です" };
            WorkshopGame.SetOverridesForTests(null, store, new FakeClock(BaseUtc));
            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game);
            Submit(game.Hud!.StartNewButton);
            store.ReadFailure = null;
            if (paused) { yield return _keyboard!.Tap(Key.Escape); }
            var under = game.Flow.Screen;
            foreach (var mash in new[] { Key.Escape, Key.K, Key.None })
            {
                yield return PassGuard(game);
                yield return _keyboard!.Tap(Key.K);
                Assert.That(game.Flow.Screen, Is.EqualTo(ScreenState.Confirm));
                yield return PassGuard(game);
                if (mash == Key.None)
                {
                    ClickAnswer(game.Hud.ConfirmNoButton);
                    Submit(game.Hud.PauseSaveButton);
                    Submit(game.Hud.ResumeButton);
                }
                else
                {
                    yield return _keyboard.Tap(Key.Escape);
                    for (var i = 0; i < 3; i++)
                    {
                        Assert.That(game.Flow.Screen, Is.EqualTo(under), $"{mash} {i}");
                        yield return _keyboard.Tap(mash);
                    }
                }

                Assert.That(game.Flow.Screen, Is.EqualTo(under), mash.ToString());
            }

            Assert.That(store.Writes, Is.Zero);
            yield return PassGuard(game);
            yield return _keyboard!.Tap(Key.Escape);
            Assert.That(game.Flow.Screen, Is.EqualTo(paused ? ScreenState.Playing : ScreenState.Paused));
        }

        private IEnumerator LoadWithGoal20(MemorySaveStore store)
        {
            _tempSettings = ScriptableObject.CreateInstance<IncrementalSettings>();
            _tempSettings.ResetToDefault();
            _tempSettings.GoalAmount = "20";
            WorkshopGame.SetOverridesForTests(_tempSettings, store, new FakeClock(BaseUtc));
            yield return LoadScene();
            yield return WaitForHud(Object.FindAnyObjectByType<WorkshopGame>()!);
        }

        private static void Click(WorkshopGame game, int times)
        {
            for (var i = 0; i < times; i++) { Assert.That(game.Dispatch(Intent.ClickProduce()), Is.True); }
        }

        private static IEnumerator PassGuard(WorkshopGame game)
        {
            game.Flow.StepFixedTicks(IncrementalConfig.TickRate);
            yield return null;
        }

        // 確認ボタンはフォーカス対象外。押下を伴わない NavigationSubmit を承認に使わない。
        private static void ClickAnswer(UnityEngine.UIElements.Button button)
        {
            var pointer = new Event { type = EventType.MouseDown, mousePosition = button.worldBound.center, button = 0 };
            using (var down = UnityEngine.UIElements.PointerDownEvent.GetPooled(pointer)) { button.SendEvent(down); }
            pointer.type = EventType.MouseUp;
            using var up = UnityEngine.UIElements.PointerUpEvent.GetPooled(pointer);
            button.SendEvent(up);
        }

        private static void Submit(UnityEngine.UIElements.Button button)
        {
            using var submit = UnityEngine.UIElements.NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        private static string ProgressedSave()
        {
            var game = new IncrementalGame(IncrementalConfig.CreateDefault(), BaseUtc);
            for (var i = 0; i < 40; i++)
            {
                game.Click(out _);
                if (i == 14) { game.BuyFacility(0); }
            }

            return IncrementalSaveCodec.Encode(game);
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

        /// <summary>F23：保存の途中の例外は、入力の処理のログに残り、画面には未保存と出る。工房は動き続け、次に書けたら消える。</summary>
        [UnityTest]
        public IEnumerator SaveException_IsShownAsUnsaved()
        {
            var store = new ProbeStore();
            WorkshopGame.SetOverridesForTests(null, store, new FakeClock(BaseUtc));
            yield return LoadScene();
            var game = Object.FindAnyObjectByType<WorkshopGame>()!;
            yield return WaitForHud(game);
            yield return _keyboard!.Tap(Key.Space);
            yield return _keyboard.Tap(Key.Space);
            var (produced, saved, thrown) = (game.Flow.Game!.TotalProduced, store.Content, 0);
            void Count(string message, string trace, LogType type)
            {
                if (type == LogType.Exception && message.Contains("NotSupportedException", System.StringComparison.Ordinal)) { thrown++; }
            }

            Application.logMessageReceived += Count;
            LogAssert.ignoreFailingMessages = true;
            store.ThrowAtWrite = 1;
            yield return _keyboard.Tap(Key.K);
            LogAssert.ignoreFailingMessages = false;
            Application.logMessageReceived -= Count;
            Assert.That(thrown, Is.EqualTo(1), "例外は握りつぶさず、1 回だけ出る");
            Assert.That(game.Hud!.StatusText, Does.Contain("まだ保存できていません"));
            Assert.That((game.Flow.Screen, game.Flow.Game.TotalProduced, store.Content), Is.EqualTo((ScreenState.Playing, produced, saved)));

            yield return _keyboard.Tap(Key.Space);
            Assert.That(game.Flow.Game.TotalProduced, Is.GreaterThan(produced));

            // 工房は実時間で動き続けるので、期待する中身は書けた瞬間に控える（後の状態と比べると、間に進んだ Tick だけ食い違う。F29）
            var (written, ticks, writes) = (default(string), -1L, store.SuccessfulWrites);
            store.AfterWrite = () => (written, ticks) = (IncrementalSaveCodec.Encode(game.Flow.Game!), game.Flow.Game!.OnlineTicks);
            yield return _keyboard.Tap(Key.K);
            Assert.That(game.Hud.StatusText, Does.Contain("セーブしました").And.Not.Contain("まだ保存できていません"));
            for (var limit = Time.realtimeSinceStartup + 5f; game.Flow.Game.OnlineTicks <= ticks && Time.realtimeSinceStartup < limit;) { yield return null; }
            Assert.That(game.Flow.Game.OnlineTicks, Is.GreaterThan(ticks), "保存した後も工房が進んでいる");
            Assert.That(store.SuccessfulWrites, Is.EqualTo(writes + 1));
            Assert.That(written, Is.Not.Null);
            Assert.That(store.Content, Is.EqualTo(written));
        }
    }
}
