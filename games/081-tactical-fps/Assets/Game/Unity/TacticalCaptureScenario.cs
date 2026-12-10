using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 081 タクティカル FPS の証跡撮影台本。
    /// タイトル・操作説明・購入フェーズ・ピストル交戦・SMG 連射反動・リロード・ライフル交戦・ラウンド終了・試合結果を
    /// 決定論的シード＋自動操縦でイベント基準に撮影する。
    /// </summary>
    public sealed class TacticalCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<TacticalGame>();
            if (game == null || game.Flow == null)
            {
                throw new InvalidOperationException("TacticalGame がシーンに見つかりません。");
            }

            await capture.WaitUntilAsync(() => game.IsHudReady, 10f);
            game.ExternalDriverActive = true;
            var flow = game.Flow;
            flow.CaptureMode = true;

            var seed = EvidenceCapture.Seed;
            capture.Record("seed", seed.ToString());
            capture.Record("roundsToWin", flow.Rules.RoundsToWin.ToString());

            // 01. タイトル画面
            game.SyncVisualsNow();
            await capture.ShootAsync("01-title", "タイトル画面");

            // 02. 操作説明画面
            flow.OpenHowToPlay();
            game.SyncVisualsNow();
            await capture.ShootAsync("02-how-to-play", "操作説明・ルール画面");

            // 03. ラウンド 1 購入フェーズ
            flow.StartNewMatch(seed);
            game.SyncVisualsNow();
            await capture.ShootAsync("03-buy-phase-r1", "Round 1 購入フェーズ");

            // 04. 戦闘開始・自動操縦で最初の交戦（ピストル射撃）
            var pilot = new TacticalPilot(flow, preferAllWeapons: true);
            var capturedPistolFire = false;
            var capturedReload = false;
            var capturedRoundEnd = false;
            var capturedBuyR2 = false;
            var capturedSmgFire = false;
            var capturedRifleOrLateCombat = false;

            for (var tick = 0; tick < 10000 && flow.Screen == ScreenState.Playing; tick++)
            {
                var viewBefore = flow.CurrentView;
                if (!capturedBuyR2 && viewBefore != null && viewBefore.RoundNumber >= 2 && viewBefore.Phase == RoundPhase.BuyPhase)
                {
                    game.SyncVisualsNow();
                    await capture.ShootAsync("06-buy-phase-r2", $"Round {viewBefore.RoundNumber} 購入フェーズ（クレジット ${viewBefore.Credits}）");
                    capturedBuyR2 = true;
                }

                var input = pilot.StepDecision();
                game.StepControlled(input);
                pilot.ObserveTickOutcome();

                var view = flow.CurrentView;
                if (view == null) { break; }

                if (!capturedPistolFire && view.Phase == RoundPhase.Combat && view.ActiveWeapon == WeaponId.Pistol && input.FirePressed)
                {
                    await capture.ShootAsync("04-combat-pistol", $"Round {view.RoundNumber} Tick {flow.CurrentMatch!.TotalTick} ピストル交戦");
                    capturedPistolFire = true;
                }

                if (!capturedReload && view.Phase == RoundPhase.Combat && view.IsReloading)
                {
                    await capture.ShootAsync("05-reload", $"Round {view.RoundNumber} Tick {flow.CurrentMatch!.TotalTick} リロード中");
                    capturedReload = true;
                }

                if (!capturedRoundEnd && view.Phase == RoundPhase.RoundEnd)
                {
                    await capture.ShootAsync("07-round-end", $"Round {view.RoundNumber} 終了（{view.LastRoundOutcome}）");
                    capturedRoundEnd = true;
                }

                if (!capturedSmgFire && view.Phase == RoundPhase.Combat && view.ActiveWeapon == WeaponId.Smg && input.FireHeld && Math.Abs(view.RecoilPitchOffset) > 120)
                {
                    await capture.ShootAsync("08-combat-smg-recoil", $"Round {view.RoundNumber} Tick {flow.CurrentMatch!.TotalTick} SMG 連射リコイル");
                    capturedSmgFire = true;
                }

                if (!capturedRifleOrLateCombat && view.Phase == RoundPhase.Combat && view.RoundNumber >= 2 && view.VisibleEnemies.Count > 0 && capturedSmgFire)
                {
                    await capture.ShootAsync("09-combat-late", $"Round {view.RoundNumber} Tick {flow.CurrentMatch!.TotalTick} 後半交戦（{view.ActiveWeapon}）");
                    capturedRifleOrLateCombat = true;
                }
            }

            pilot.VerifyFinished();

            // 10. 試合終了画面
            game.SyncVisualsNow();
            capture.Record("finalStateHash", flow.CurrentMatch?.ComputeStateHash().ToString() ?? "0");
            await capture.ShootAsync("10-match-end", $"試合終了（YOU {flow.CurrentMatch?.PlayerRoundsWon} - {flow.CurrentMatch?.EnemyRoundsWon} CPU）");
        }
    }
}
