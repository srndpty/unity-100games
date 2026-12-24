#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 証跡撮影台本。FakeClock と MemorySaveStore で決定論的に進行し、各場面の成立を検証してから 15 枚を撮影する。
    /// </summary>
    public sealed class WorkshopCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        private const long BaseUtc = 1_700_000_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<WorkshopGame>();
            if (game == null) { throw new InvalidOperationException("WorkshopGame が見つかりません。"); }
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);

            await capture.WaitUntilAsync(() => game.Hud != null, 10f);

            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            game.Reinitialize(store, clock);
            capture.Record("seed", EvidenceCapture.Seed.ToString());
            capture.Record("goalAmount", DecimalMath.FormatExact(game.Flow.Rules.GoalAmount));

            // 1. タイトル画面
            Ensure(game.Flow.Screen == ScreenState.Title, "01-title: タイトル画面ではありません。");
            await capture.ShootAsync("01-title", "タイトル画面（初回起動）");

            // 2. 遊び方
            Ensure(game.Dispatch(Intent.OpenHowToPlay()) && game.Flow.Screen == ScreenState.HowToPlay, "02-howto: 遊び方画面へ遷移できませんでした。");
            await capture.ShootAsync("02-howto", "遊び方画面");

            // 3. 序盤プレイ（クリック＋手回しクランク購入）
            Ensure(game.Dispatch(Intent.CloseHowToPlay()), "遊び方を閉じられませんでした。");
            Ensure(game.Dispatch(Intent.StartNew()) && game.Flow.Screen == ScreenState.Playing, "新規開始に失敗しました。");
            for (var i = 0; i < 20; i++) { Ensure(game.Dispatch(Intent.ClickProduce()), "序盤クリックが拒否されました。"); }
            Ensure(game.Dispatch(Intent.BuyFacility(0)), "序盤の施設 0 購入に失敗しました。");
            game.Flow.StepFixedTicks(180);
            game.RenderAll(0f, deterministic: true);
            Ensure(game.Flow.Game != null && game.Flow.Game.OwnedCount(0) >= 1, "03-early: 施設 1 基を所有していません。");
            await capture.ShootAsync("03-early", "序盤プレイ（施設1基購入後）");

            // 4. 中盤プレイ（操縦役で複数施設・強化を購入した状態まで進める）
            for (var step = 0; step < 2_400 && game.Flow.Screen == ScreenState.Playing; step++)
            {
                var intent = Autopilot.Decide(game.Flow);
                if (intent.Kind == IntentKind.BuyFacility || intent.Kind == IntentKind.BuyUpgrade)
                {
                    Ensure(game.Flow.Apply(intent), $"中盤の購入命令 {intent.Kind}({intent.Index}) が拒否されました。");
                }
                else if (intent.Kind == IntentKind.ClickProduce && step % 6 == 0)
                {
                    Ensure(game.Flow.Apply(intent), "中盤のクリック命令が拒否されました。");
                }

                game.Flow.StepFixedTicks(1);
                if (step % IncrementalConfig.TickRate == 0) { clock.Advance(1); }
            }

            game.RenderAll(0f, deterministic: true);
            Ensure(game.Flow.Game != null && game.Flow.Game.TotalFacilitiesOwned() >= 2 && game.Flow.Game.TotalUpgradesPurchased() >= 1, "04-midgame: 複数施設と強化の所有条件を満たしていません。");
            await capture.ShootAsync("04-midgame", "中盤プレイ（施設・強化購入後）");

            // 5. 購入前の残高検証（残高不足で施設 4 を買おうとして拒否）
            Ensure(!game.Dispatch(Intent.BuyFacility(4)), "05-refusal: 施設 4 の購入が拒否されませんでした。");
            Ensure(game.Flow.LastEvent == FlowEventKind.Refused && game.Flow.StatusMessage.Contains("足りません"), "05-refusal: 残高不足による拒否状態になっていません。");
            await capture.ShootAsync("05-refusal", "残高不足による購入拒否");

            // 6. オフライン進行（保存 → 600 秒経過 → 再起動して続きから）
            Ensure(game.Dispatch(Intent.ManualSave()), "06-offline: 事前セーブに失敗しました。");
            clock.Advance(600);
            game.Reinitialize(store, clock);
            Ensure(game.Dispatch(Intent.ContinueSave()), "06-offline: 続きからの読み込みに失敗しました。");
            Ensure(game.Flow.LastOfflineResult.HasValue
                && game.Flow.LastOfflineResult.Value.Status == OfflineStatus.Applied
                && game.Flow.LastOfflineResult.Value.AppliedSeconds == 600
                && game.Flow.LastOfflineResult.Value.Produced > 0m, "06-offline: 600 秒のオフライン精算が成立していません。");
            await capture.ShootAsync("06-offline", "オフライン進行（+600秒精算バナー表示）");

            // 7. 負の経過時間拒否（時計を -300 秒戻して再起動 → 警告バナー表示）
            clock.Rewind(300);
            game.Reinitialize(store, clock);
            Ensure(game.Dispatch(Intent.ContinueSave()), "07-negative-time: 続きからの読み込みに失敗しました。");
            Ensure(game.Flow.LastOfflineResult.HasValue
                && game.Flow.LastOfflineResult.Value.Status == OfflineStatus.RejectedNegative
                && game.Flow.LastOfflineResult.Value.Produced == 0m, "07-negative-time: 負の経過時間の拒否が成立していません。");
            await capture.ShootAsync("07-negative-time", "負の経過時間（-300秒）拒否の警告表示");

            // 8. 一時停止メニュー
            clock.Advance(300);
            game.Dispatch(Intent.DismissBanner());
            Ensure(game.Dispatch(Intent.Pause()) && game.Flow.Screen == ScreenState.Paused, "08-paused: 一時停止画面へ遷移できませんでした。");
            await capture.ShootAsync("08-paused", "一時停止メニュー");

            // 9. 目標到達（結果画面）
            Ensure(game.Dispatch(Intent.Resume()) && game.Flow.Screen == ScreenState.Playing, "09-result: 再開に失敗しました。");
            PlayToGoal(game, clock);
            Ensure(game.Flow.Screen == ScreenState.Result && game.Flow.Game != null && game.Flow.Game.IsGoalReached, "09-result: 目標到達・結果画面に到達していません。");
            game.Flow.StepFixedTicks(IncrementalConfig.TickRate);
            game.RenderAll(0f, deterministic: true);
            await capture.ShootAsync("09-result", "目標生産量到達の結果画面");
            await ShootSaveProtectionAsync(capture, game);
        }

        /// <summary>既存のセーブの守り。別の保存領域で、読めない → 保留 → 復旧 → 確認 → 精算の失敗を順に撮る。</summary>
        private static async Awaitable ShootSaveProtectionAsync(CaptureContext capture, WorkshopGame game)
        {
            var saved = new IncrementalGame(game.Settings.ToConfig(), BaseUtc);
            for (var i = 0; i < 40; i++)
            {
                saved.Click(out _);
                if (i == 14) { Ensure(saved.BuyFacility(0) == RefusalReason.None, "10-unreadable: 用意したセーブの施設を買えませんでした。"); }
            }

            var original = IncrementalSaveCodec.Encode(saved);
            var store = new MemorySaveStore { Content = original, ReadFailure = "別のプロセスが使用中です" };
            var clock = new FakeClock(BaseUtc + 600);
            game.Reinitialize(store, clock);
            Ensure(game.Flow.CanReread && game.Flow.DefaultTitleIntent.Kind == IntentKind.RereadSave, "10-unreadable: 読み直しの案内になっていません。");
            await capture.ShootAsync("10-unreadable", "セーブを読めないタイトル（既定は読み直し）");

            Ensure(game.Dispatch(Intent.StartNew()), "11-held: 保留のまま始められませんでした。");
            for (var i = 0; i < 20; i++) { Ensure(game.Dispatch(Intent.ClickProduce()), "11-held: クリックが拒否されました。"); }
            Ensure(!game.Dispatch(Intent.ManualSave()) && game.Flow.SaveHoldNotice.Length > 0 && store.Writes == 0, "11-held: 保存を保留していません。");
            await capture.ShootAsync("11-held", "読めない間は保存を保留（手動の保存も書かない）");

            store.ReadFailure = null;
            Ensure(!game.Dispatch(Intent.ManualSave()) && game.Flow.Screen == ScreenState.Confirm && game.Flow.FoundSave, "12-overwrite: 確認が開きませんでした。");
            Settle(game);
            await capture.ShootAsync("12-overwrite", "復旧したセーブの上書きを確かめる（初めは「やめる」）");

            Ensure(game.Dispatch(Intent.ConfirmNo()), "13-start-new: 確認をやめられませんでした。");
            Settle(game);
            Ensure(game.Dispatch(Intent.Pause()), "13-start-new: 一時停止できませんでした。");
            Ensure(game.Dispatch(Intent.ReturnToTitle()) && game.Dispatch(Intent.StartNew()) && game.Flow.Confirming == ConfirmKind.StartNew, "13-start-new: 新規開始の確認が開きませんでした。");
            Settle(game);
            await capture.ShootAsync("13-start-new", "「さいしょから」の確認");

            Ensure(game.Dispatch(Intent.ConfirmNo()), "14-settle-failed: 確認をやめられませんでした。");
            Settle(game);
            store.WriteFailure = "ディスクの空き容量が足りません";
            Ensure(!game.Dispatch(Intent.ContinueSave()) && game.Flow.Screen == ScreenState.Title && game.Flow.FoundSave && store.Content == original, "14-settle-failed: 精算の失敗で止まっていません。");
            await capture.ShootAsync("14-settle-failed", "オフライン精算を保存できず、始めずに留まる");

            // 購入の文を残したまま、保留中に目標へ届いた結果画面
            store.WriteFailure = null;
            store.ReadFailure = "別のプロセスが使用中です";
            game.Reinitialize(store, clock);
            Ensure(game.Dispatch(Intent.StartNew()), "15-result-held: 保留のまま始められませんでした。");
            PlayToGoal(game, clock);
            Ensure(game.Flow.Screen == ScreenState.Result && !game.Flow.IsResultSaved && game.Flow.StatusMessage.Contains("購入"), "15-result-held: 購入の文が残ったまま、保留中に目標へ届いていません。");
            Ensure(store.Content == original, "15-result-held: 守っているセーブが変わりました。");
            Settle(game);
            await capture.ShootAsync("15-result-held", "保存を保留したまま目標に届いた結果画面");
        }

        /// <summary>操縦役で、目標に届くか上限まで進める。</summary>
        private static void PlayToGoal(WorkshopGame game, FakeClock clock)
        {
            var guard = 0;
            while (game.Flow.Screen == ScreenState.Playing && guard < Playability.MaxVerificationTicks)
            {
                var intent = Autopilot.Decide(game.Flow);
                if (intent.Kind == IntentKind.BuyFacility || intent.Kind == IntentKind.BuyUpgrade)
                {
                    Ensure(game.Flow.Apply(intent), $"終盤の購入命令 {intent.Kind}({intent.Index}) が拒否されました。");
                }
                else if (intent.Kind == IntentKind.ClickProduce && guard % Playability.ClickIntervalTicks == 0)
                {
                    Ensure(game.Flow.Apply(intent), "終盤のクリック命令が拒否されました。");
                }

                game.Flow.StepFixedTicks(1);
                guard++;
                if (guard % IncrementalConfig.TickRate == 0) { clock.Advance(1); }
            }
        }

        /// <summary>画面が替わった直後の受付停止を過ごす。</summary>
        private static void Settle(WorkshopGame game)
        {
            game.Flow.StepFixedTicks(IncrementalConfig.TickRate);
            game.RenderAll(0f, deterministic: true);
        }

        private static void Ensure(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("[WorkshopCaptureScenario] " + message);
            }
        }
    }
}
