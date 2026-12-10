#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 082 スノーボードの決定論的証跡撮影台本（全 9 枚）。
    /// タイトル・滑走・カービング・キッカー離陸・Indy Grab・Backflip・クリーン着地・着地失敗（転倒＋得点消滅）・完走結果を撮影する。
    /// </summary>
    public sealed class SnowboardCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<SnowboardGame>();
            if (game == null || game.Flow == null)
            {
                throw new InvalidOperationException("SnowboardGame がシーンに見つかりません。");
            }

            await capture.WaitUntilAsync(() => game.IsHudReady, 10f);
            game.ExternalDriverActive = true;
            var flow = game.Flow;

            var seed = unchecked((uint)EvidenceCapture.Seed);
            if (seed == 0)
            {
                seed = 82001u;
            }
            capture.Record("seed", seed.ToString());
            capture.Record("courseLengthMeters", (flow.Rules.CourseLength / Vec3i.Meter).ToString());

            // 01. タイトル画面
            flow.ReturnToTitle();
            game.SyncVisualsNow();
            await capture.ShootAsync("01-title", "タイトル画面");

            // 02. クリーンラン開始・滑走とカービング
            flow.StartRun(seed);
            var pilot = new SnowboardPilot(PilotMode.CleanTrickRun);

            var capturedSliding = false;
            var capturedCarving = false;
            var capturedLaunch = false;
            var capturedIndyGrab = false;
            var capturedBackflip = false;
            var capturedCleanLanding = false;

            for (var tick = 0; tick < flow.Rules.TimeLimitTicks && flow.Screen == AppScreen.Playing; tick++)
            {
                var cmd = pilot.Decide(flow.Run);
                game.StepControlled(cmd);

                var run = flow.Run;
                if (!capturedSliding && tick == 55)
                {
                    await capture.ShootAsync("02-sliding", $"Tick {tick} 緩斜面滑走（{run.SpeedKmh} km/h）");
                    capturedSliding = true;
                }

                if (!capturedCarving && run.State == RiderState.Grounded && run.CurrentSteer != 0 && tick > 80)
                {
                    await capture.ShootAsync("03-carving", $"Tick {tick} カービング旋回中");
                    capturedCarving = true;
                }

                if (!capturedLaunch && run.State == RiderState.Airborne && run.Trick.AirTicks == 4)
                {
                    await capture.ShootAsync("04-kicker-launch", $"Tick {tick} キッカー離陸・ジャンプ");
                    capturedLaunch = true;
                }

                if (!capturedIndyGrab && run.State == RiderState.Airborne && run.Trick.ActiveGrab == TrickKind.IndyGrab && run.Trick.PendingScore > 0)
                {
                    await capture.ShootAsync("05-trick-indy-grab", $"Tick {tick} Indy Grab 成立（保留 +{run.Trick.PendingScore}）");
                    capturedIndyGrab = true;
                }

                if (!capturedCleanLanding && HasEvent(flow.FrameEvents, RunEventKind.LandedClean) && run.TrickScoreTotal > 0)
                {
                    await capture.ShootAsync("06-clean-landing", $"Tick {tick} クリーン着地（合計 {run.TotalScore}）");
                    capturedCleanLanding = true;
                }

                if (!capturedBackflip && run.State == RiderState.Airborne && run.Trick.CumulativeFlip > 24000 && run.Trick.FlipCompletedCount == 0)
                {
                    await capture.ShootAsync("07-trick-backflip", $"Tick {tick} Backflip 回転中");
                    capturedBackflip = true;
                }
            }

            if (flow.Screen != AppScreen.Finished || flow.Run.Outcome != RunOutcome.Completed)
            {
                throw new InvalidOperationException($"クリーンランが完走しませんでした（Screen={flow.Screen}, Outcome={flow.Run.Outcome}）。");
            }

            // 09. 完走結果画面（先に撮らず、08 の着地失敗を別ランで撮る前に最終スコアを記録）
            var finishScore = flow.Run.TotalScore;
            var finishStars = flow.Run.StarRating;
            capture.Record("cleanRunScore", finishScore.ToString());
            capture.Record("cleanRunStars", finishStars.ToString());
            capture.Record("cleanRunHash", flow.Run.ComputeHash().ToString());
            game.SyncVisualsNow();
            await capture.ShootAsync("09-result-clear", $"ゴール完走・結果画面（Score {finishScore}, Stars {finishStars}）");

            // 08. 着地失敗・転倒（保留得点消滅）を別ランで撮影
            flow.StartRun(seed + 100u);
            var badPilot = new SnowboardPilot(PilotMode.IntentionalBadLanding);
            var capturedWipeout = false;
            for (var tick = 0; tick < 600 && flow.Screen == AppScreen.Playing; tick++)
            {
                var cmd = badPilot.Decide(flow.Run);
                game.StepControlled(cmd);
                if (HasEvent(flow.FrameEvents, RunEventKind.LandedCrash) && flow.Run.LastLostScore > 0)
                {
                    await capture.ShootAsync("08-bad-landing-wipeout", $"着地失敗・転倒（保留得点 {flow.Run.LastLostScore} 消滅）");
                    capturedWipeout = true;
                    break;
                }
            }

            if (!capturedSliding || !capturedCarving || !capturedLaunch || !capturedIndyGrab || !capturedBackflip || !capturedCleanLanding || !capturedWipeout)
            {
                throw new InvalidOperationException(
                    $"必要な撮影場面が不足しています: slide={capturedSliding}, carve={capturedCarving}, launch={capturedLaunch}, indy={capturedIndyGrab}, flip={capturedBackflip}, land={capturedCleanLanding}, wipeout={capturedWipeout}");
            }
        }

        private static bool HasEvent(System.Collections.Generic.IReadOnlyList<RunEvent> events, RunEventKind kind)
        {
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].Kind == kind)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
