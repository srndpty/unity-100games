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

            Assert.That(flow.Apply(Intent.StartNew()), Is.True);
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
    }
}
