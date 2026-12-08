#nullable enable
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 証跡撮影台本。FakeClock と MemorySaveStore で決定論的に進行し、9 枚のスクリーンショットを撮影する。
    /// </summary>
    public sealed class WorkshopCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        private const long BaseUtc = 1_700_000_000;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<WorkshopGame>();
            if (game == null) { throw new System.InvalidOperationException("WorkshopGame が見つかりません。"); }

            await capture.WaitUntilAsync(() => game.Hud != null, 10f);

            var store = new MemorySaveStore();
            var clock = new FakeClock(BaseUtc);
            game.Reinitialize(store, clock);
            capture.Record("seed", EvidenceCapture.Seed.ToString());
            capture.Record("goalAmount", DecimalMath.FormatExact(game.Flow.Config.GoalAmount));

            // 1. タイトル画面
            await capture.ShootAsync("01-title", "タイトル画面（初回起動）");

            // 2. 遊び方
            game.Dispatch(Intent.OpenHowToPlay());
            await capture.ShootAsync("02-howto", "遊び方画面");

            // 3. 序盤プレイ（クリック＋手回しクランク購入）
            game.Dispatch(Intent.CloseHowToPlay());
            game.Dispatch(Intent.StartNew());
            for (var i = 0; i < 20; i++) { game.Dispatch(Intent.ClickProduce()); }
            game.Dispatch(Intent.BuyFacility(0));
            game.Flow.StepFixedTicks(180);
            game.RenderAll(0f, deterministic: true);
            await capture.ShootAsync("03-early", "序盤プレイ（施設1基購入後）");

            // 4. 中盤プレイ（操縦役で複数施設・強化を購入した状態まで進める）
            for (var step = 0; step < 2_400 && game.Flow.Screen == ScreenState.Playing; step++)
            {
                var intent = Autopilot.Decide(game.Flow);
                if (intent.Kind == IntentKind.BuyFacility || intent.Kind == IntentKind.BuyUpgrade)
                {
                    game.Flow.Apply(intent);
                }
                else if (intent.Kind == IntentKind.ClickProduce && step % 6 == 0)
                {
                    game.Flow.Apply(intent);
                }

                game.Flow.StepFixedTicks(1);
                if (step % IncrementalConfig.TickRate == 0) { clock.Advance(1); }
            }

            game.RenderAll(0f, deterministic: true);
            await capture.ShootAsync("04-midgame", "中盤プレイ（施設・強化購入後）");

            // 5. 購入前の残高検証（残高不足で施設 4 を買おうとして拒否）
            game.Dispatch(Intent.BuyFacility(4));
            await capture.ShootAsync("05-refusal", "残高不足による購入拒否");

            // 6. オフライン進行（保存 → 600 秒経過 → 再起動して続きから）
            game.Dispatch(Intent.ManualSave());
            clock.Advance(600);
            game.Reinitialize(store, clock);
            game.Dispatch(Intent.ContinueSave());
            await capture.ShootAsync("06-offline", "オフライン進行（+600秒精算バナー表示）");

            // 7. 負の経過時間拒否（時計を -300 秒戻して再起動 → 警告バナー表示）
            clock.Rewind(300);
            game.Reinitialize(store, clock);
            game.Dispatch(Intent.ContinueSave());
            await capture.ShootAsync("07-negative-time", "負の経過時間（-300秒）拒否の警告表示");

            // 8. 一時停止メニュー
            clock.Advance(300);
            game.Dispatch(Intent.DismissBanner());
            game.Dispatch(Intent.Pause());
            await capture.ShootAsync("08-paused", "一時停止メニュー");

            // 9. 目標到達（結果画面）
            game.Dispatch(Intent.Resume());
            var guard = 0;
            while (game.Flow.Screen == ScreenState.Playing && guard < Playability.MaxVerificationTicks)
            {
                var intent = Autopilot.Decide(game.Flow);
                if (intent.Kind == IntentKind.BuyFacility || intent.Kind == IntentKind.BuyUpgrade)
                {
                    game.Flow.Apply(intent);
                }
                else if (intent.Kind == IntentKind.ClickProduce && guard % Playability.ClickIntervalTicks == 0)
                {
                    game.Flow.Apply(intent);
                }

                game.Flow.StepFixedTicks(1);
                guard++;
                if (guard % IncrementalConfig.TickRate == 0) { clock.Advance(1); }
            }

            game.Flow.StepFixedTicks(IncrementalConfig.TickRate);
            game.RenderAll(0f, deterministic: true);
            await capture.ShootAsync("09-result", "目標生産量到達の結果画面");
        }
    }
}
