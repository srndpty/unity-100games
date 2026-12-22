using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class IncrementalAppTests
    {
        private const long BaseUtc = 1_700_000_000;

        [Test]
        public void ScreenTransitionsAndInvalidActionsInPausedOrResult()
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 5m;
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            var flow = new IncrementalFlow(config, store, clock);

            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Title));
            Assert.That(flow.CanContinue, Is.False);
            Assert.That(flow.Apply(Intent.ClickProduce()), Is.False);

            Assert.That(flow.Apply(Intent.OpenHowToPlay()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.HowToPlay));
            Assert.That(flow.Apply(Intent.CloseHowToPlay()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Title));

            Assert.That(flow.Apply(Intent.StartNew()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
            var firstRunId = flow.RunId;

            // 一時停止中のクリック・購入は拒否
            Assert.That(flow.Apply(Intent.Pause()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Paused));
            Assert.That(flow.Apply(Intent.ClickProduce()), Is.False);
            Assert.That(flow.Apply(Intent.BuyFacility(0)), Is.False);
            Assert.That(flow.StepRealTime(1f), Is.EqualTo(0));

            Assert.That(flow.Apply(Intent.Resume()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));

            // 目標到達
            for (var i = 0; i < 5; i++) { Assert.That(flow.Apply(Intent.ClickProduce()), Is.True); }
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Result));

            // 結果画面でのクリック・購入・一時停止は拒否
            var resultHash = flow.Game!.ComputeHash();
            Assert.That(flow.Apply(Intent.ClickProduce()), Is.False);
            Assert.That(flow.Apply(Intent.BuyFacility(0)), Is.False);
            Assert.That(flow.Apply(Intent.Pause()), Is.False);
            Assert.That(flow.Game!.ComputeHash(), Is.EqualTo(resultHash));

            // 目標到達直後の連打（ガード時間内）では StartNew / ReturnToTitle を無視し結果画面に留まる
            Assert.That(flow.IsResultInputReady, Is.False);
            Assert.That(flow.Apply(Intent.StartNew()), Is.False);
            Assert.That(flow.Apply(Intent.ReturnToTitle()), Is.False);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Result));

            // ガード時間（0.8 秒）経過後に再プレイ可能となり、RunId が進み状態がリセットされる
            for (var i = 0; i < 4; i++) { flow.StepRealTime(0.25f); }
            Assert.That(flow.IsResultInputReady, Is.True);
            Assert.That(flow.Apply(Intent.StartNew()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(flow.RunId, Is.GreaterThan(firstRunId));
            Assert.That(flow.Game!.TotalProduced, Is.EqualTo(0m));
        }

        [Test]
        public void RestartDoesNotDoubleCountSameOfflinePeriod()
        {
            var config = IncrementalConfig.CreateDefault();
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);

            // 1 回目のセッション：施設 0 を 1 個買って保存
            var flow1 = new IncrementalFlow(config, store, clock);
            Assert.That(flow1.Apply(Intent.StartNew()), Is.True);
            for (var i = 0; i < 15; i++) { flow1.Apply(Intent.ClickProduce()); }
            Assert.That(flow1.Apply(Intent.BuyFacility(0)), Is.True);
            Assert.That(flow1.Apply(Intent.ManualSave()), Is.True);

            // 600 秒経過して再起動（2 回目のセッション）
            clock.Advance(600);
            var flow2 = new IncrementalFlow(config, store, clock);
            Assert.That(flow2.CanContinue, Is.True);
            Assert.That(flow2.Apply(Intent.ContinueSave()), Is.True);
            Assert.That(flow2.LastOfflineResult.HasValue, Is.True);
            Assert.That(flow2.LastOfflineResult!.Value.Status, Is.EqualTo(OfflineStatus.Applied));
            Assert.That(flow2.LastOfflineResult!.Value.Produced, Is.EqualTo(600m));
            Assert.That(flow2.Game!.Balance, Is.EqualTo(600m));
            var hashAfterFirstRestart = flow2.Game!.ComputeHash();

            // 同じ時刻のまま再起動（3 回目のセッション）→ 二度加算されない
            var flow3 = new IncrementalFlow(config, store, clock);
            Assert.That(flow3.Apply(Intent.ContinueSave()), Is.True);
            Assert.That(flow3.LastOfflineResult!.Value.Status, Is.EqualTo(OfflineStatus.NoElapsed));
            Assert.That(flow3.LastOfflineResult!.Value.Produced, Is.EqualTo(0m));
            Assert.That(flow3.Game!.Balance, Is.EqualTo(600m));
            Assert.That(flow3.Game!.ComputeHash(), Is.EqualTo(hashAfterFirstRestart));
        }

        [Test]
        public void NegativeElapsedTimeOnRestartIsRejectedAndDoesNotRewindTimestamp()
        {
            var config = IncrementalConfig.CreateDefault();
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc + 1_000);

            var flow1 = new IncrementalFlow(config, store, clock);
            flow1.Apply(Intent.StartNew());
            for (var i = 0; i < 15; i++) { flow1.Apply(Intent.ClickProduce()); }
            flow1.Apply(Intent.BuyFacility(0));
            flow1.Apply(Intent.ManualSave());
            var savedHash = flow1.Game!.ComputeHash();

            // 時計を 300 秒巻き戻して再起動
            clock.Rewind(300);
            var flow2 = new IncrementalFlow(config, store, clock);
            Assert.That(flow2.Apply(Intent.ContinueSave()), Is.True);
            Assert.That(flow2.LastOfflineResult!.Value.Status, Is.EqualTo(OfflineStatus.RejectedNegative));
            Assert.That(flow2.LastOfflineResult!.Value.Produced, Is.EqualTo(0m));
            Assert.That(flow2.BannerMessage, Does.Contain("拒否"));
            Assert.That(flow2.Game!.Balance, Is.EqualTo(0m));
            Assert.That(flow2.Game!.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 1_000));
            Assert.That(flow2.Game!.ComputeHash(), Is.EqualTo(savedHash));

            // そのまま保存しても LastSavedUtcSeconds は巻き戻らない
            Assert.That(flow2.Apply(Intent.ManualSave()), Is.True);
            Assert.That(flow2.Game!.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 1_000));

            // 元の時刻へ戻して再起動しても加算 0
            clock.Advance(300);
            var flow3 = new IncrementalFlow(config, store, clock);
            Assert.That(flow3.Apply(Intent.ContinueSave()), Is.True);
            Assert.That(flow3.LastOfflineResult!.Value.Status, Is.EqualTo(OfflineStatus.NoElapsed));
            Assert.That(flow3.Game!.Balance, Is.EqualTo(0m));
        }

        [Test]
        public void WriteFailureDuringOfflinePersistAbortsContinueWithoutDoubleCount()
        {
            var config = IncrementalConfig.CreateDefault();
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);

            var flow1 = new IncrementalFlow(config, store, clock);
            flow1.Apply(Intent.StartNew());
            for (var i = 0; i < 15; i++) { flow1.Apply(Intent.ClickProduce()); }
            flow1.Apply(Intent.BuyFacility(0));
            var originalContent = store.Content;

            clock.Advance(300);
            store.WriteFailure = "ディスクがいっぱいです";

            var flow2 = new IncrementalFlow(config, store, clock);
            Assert.That(flow2.Apply(Intent.ContinueSave()), Is.False);
            Assert.That(flow2.Screen, Is.EqualTo(ScreenState.Title));
            Assert.That(flow2.StatusMessage, Does.Contain("ディスクがいっぱいです"));
            Assert.That(store.Content, Is.EqualTo(originalContent));

            // 書き込み障害が解消すれば正しく 1 回だけ精算される
            store.WriteFailure = null;
            Assert.That(flow2.Apply(Intent.ContinueSave()), Is.True);
            Assert.That(flow2.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(flow2.Game!.Balance, Is.EqualTo(300m));
        }

        [Test]
        public void SaveAndReturnToTitleStaysPausedOnWriteFailure()
        {
            var config = IncrementalConfig.CreateDefault();
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            var flow = new IncrementalFlow(config, store, clock);
            flow.Apply(Intent.StartNew());
            flow.Apply(Intent.Pause());

            store.WriteFailure = "書き込み権限がありません";
            Assert.That(flow.Apply(Intent.SaveAndReturnToTitle()), Is.False);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Paused));
            Assert.That(flow.StatusMessage, Does.Contain("書き込み権限がありません"));

            store.WriteFailure = null;
            Assert.That(flow.Apply(Intent.SaveAndReturnToTitle()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Title));
        }

        [Test]
        public void CorruptedSaveReportsErrorAndAllowsNewGame()
        {
            var config = IncrementalConfig.CreateDefault();
            var store = new MemorySaveStore { Content = "broken-data\n" };
            var clock = new FakeClock(BaseUtc);
            var flow = new IncrementalFlow(config, store, clock);

            Assert.That(flow.SaveStatus, Is.EqualTo(SaveSlotStatus.Corrupted));
            Assert.That(flow.CanContinue, Is.False);
            Assert.That(flow.Apply(Intent.ContinueSave()), Is.False);

            // 壊れたセーブも、確かめてから作り直す（F01）
            for (var i = 0; i < 4; i++) { flow.StepRealTime(0.25f); }
            Assert.That(flow.Apply(Intent.StartNew()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Confirm));
            Assert.That(store.Content, Is.EqualTo("broken-data\n"));
            for (var i = 0; i < 4; i++) { flow.StepRealTime(0.25f); }
            Assert.That(flow.Apply(Intent.ConfirmYes()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(flow.SaveStatus, Is.EqualTo(SaveSlotStatus.Valid));
        }

        [Test]
        public void PlayabilityDefaultConfigReachesGoalWithAutopilot()
        {
            var config = IncrementalConfig.CreateDefault();
            var report = Playability.Verify(config);
            Assert.That(report.Ok, Is.True, report.Reason);
            Assert.That(report.Ticks, Is.GreaterThan(0));
            Assert.That(report.FacilitiesOwned, Is.GreaterThanOrEqualTo(5));
            Assert.That(report.UpgradesPurchased, Is.GreaterThanOrEqualTo(3));
        }

        [Test]
        public void FailedManualSaveDoesNotMutateInMemorySavedTimestamp()
        {
            // P1-2 回帰：通常セーブに失敗しても LastSavedUtcSeconds とハッシュが変わらない
            var config = IncrementalConfig.CreateDefault();
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc + 1_000);
            var flow = new IncrementalFlow(config, store, clock);
            flow.Apply(Intent.StartNew());
            Assert.That(flow.Game!.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 1_000));

            clock.Set(BaseUtc + 1_600);
            store.WriteFailure = "ディスク書き込みエラー";
            var hashBeforeFail = flow.Game.ComputeHash();
            var savedBeforeFail = store.Content;

            Assert.That(flow.Apply(Intent.ManualSave()), Is.False);
            Assert.That(flow.Game.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 1_000));
            Assert.That(flow.Game.ComputeHash(), Is.EqualTo(hashBeforeFail));
            Assert.That(store.Content, Is.EqualTo(savedBeforeFail));

            // その後 1300 に戻して保存成功したとき、未確定の 1600 ではなく 1300 が保存される
            clock.Set(BaseUtc + 1_300);
            store.WriteFailure = null;
            Assert.That(flow.Apply(Intent.ManualSave()), Is.True);
            Assert.That(flow.Game.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 1_300));
            Assert.That(flow.BannerMessage, Is.Empty);
        }

        [Test]
        public void AutoSaveFailureDoesNotRetryEveryTick()
        {
            // P2-1 回帰：保存障害が 15 秒継続してもオートセーブは 10 秒周期の 1 回だけ試行される
            var config = IncrementalConfig.CreateDefault();
            var store = new CountingFailSaveStore();
            var clock = new FakeClock(BaseUtc);
            var flow = new IncrementalFlow(config, store, clock);
            flow.Apply(Intent.StartNew());

            store.WriteAttempts = 0;
            store.FailWrites = true;

            flow.StepFixedTicks(IncrementalConfig.TickRate * 15);
            Assert.That(store.WriteAttempts, Is.EqualTo(1));
        }

        [Test]
        public void ResultSaveFailureCanBeRecoveredFromResultScreen()
        {
            // P2-2 回帰：目標到達時の保存失敗を結果画面で検知し ManualSave で回復できる
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 3m;
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            var flow = new IncrementalFlow(config, store, clock);
            flow.Apply(Intent.StartNew());

            store.WriteFailure = "一時的な書き込み失敗";
            for (var i = 0; i < 3; i++) { flow.Apply(Intent.ClickProduce()); }

            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Result));
            Assert.That(flow.IsResultSaved, Is.False);
            Assert.That(flow.StatusMessage, Does.Contain("一時的な書き込み失敗"));

            // 結果画面から再保存で回復
            store.WriteFailure = null;
            Assert.That(flow.Apply(Intent.ManualSave()), Is.True);
            Assert.That(flow.IsResultSaved, Is.True);
            Assert.That(flow.StatusMessage, Does.Contain("セーブしました"));
        }

        [Test]
        public void ConsumeEventReturnsEachEventOnceAndDoesNotRepeatOnIdleTicks()
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 16m;
            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            var flow = new IncrementalFlow(config, store, clock);
            flow.Apply(Intent.StartNew());

            for (var i = 0; i < 15; i++) { flow.Apply(Intent.ClickProduce()); }
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.Clicked));
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.None));

            Assert.That(flow.Apply(Intent.BuyFacility(0)), Is.True);
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.Purchased));
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.None));

            // 通常の放置 Tick では消費済みイベントを再発行しない
            flow.StepRealTime(0.1f);
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.None));

            // 放置 Tick で目標到達したときだけ GoalReached を 1 回発行する
            for (var i = 0; i < 10 && flow.Screen == ScreenState.Playing; i++)
            {
                flow.StepRealTime(0.2f);
            }

            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Result));
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.GoalReached));
            Assert.That(flow.ConsumeEvent(), Is.EqualTo(FlowEventKind.None));
        }

        private sealed class CountingFailSaveStore : ISaveStore
        {
            public bool FailWrites { get; set; }
            public int WriteAttempts { get; set; }
            private string? _content;

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                failure = "";
                if (_content == null)
                {
                    content = "";
                    return SaveReadStatus.Missing;
                }

                content = _content;
                return SaveReadStatus.Loaded;
            }

            public bool TryWrite(string content, out string failure)
            {
                WriteAttempts++;
                if (FailWrites)
                {
                    failure = "書き込み障害";
                    return false;
                }

                _content = content;
                failure = "";
                return true;
            }

            public bool TryDelete(out string failure)
            {
                _content = null;
                failure = "";
                return true;
            }
        }
    }
}
