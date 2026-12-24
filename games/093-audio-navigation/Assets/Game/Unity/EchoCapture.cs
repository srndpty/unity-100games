using System;
using System.Globalization;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 撮影台本。保存領域をメモリに差し替え、操縦役（反響だけ）で 5 問を通しながら撮る。
    /// 補助表示と音響表示の場面も含める。実時間と人の入力では進めない。
    /// </summary>
    public sealed class EchoCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<EchoGame>();
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            capture.Record("tickRate", "60 Hz");
            capture.Record("stages", game.Settings.Rules.StageCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store, game.Settings.FirstSeed);
            capture.Record("seed", game.Settings.FirstSeed.ToString(CultureInfo.InvariantCulture));

            game.Render();
            await capture.ShootAsync("00-title", "タイトル（迷路の全景）");

            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);
            if (game.Flow.Screen != FlowScreen.Title || game.Flow.Cursor != 0)
            {
                throw new InvalidOperationException("あそびかたから「最初から」を選んだタイトルへ戻れない");
            }

            var pilot = new Pilot(game.Flow, store);
            var shotStages = new System.Collections.Generic.HashSet<int>();
            var assistShot = false;
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > Pilot.MaxTicks)
                {
                    throw new InvalidOperationException(
                        "撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                var run = game.Flow.Run;
                if (run != null && !run.Finished && game.Flow.Screen == FlowScreen.Play &&
                    shotStages.Add(run.Stage))
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"0{2 + run.Stage}-stage{run.Stage + 1}",
                        $"第 {run.Stage + 1} 問の暗闇");
                    if (!assistShot)
                    {
                        assistShot = true;
                        Tap(game, FlowKey.Assist);
                        Tap(game, FlowKey.Debug);
                        game.Render();
                        await capture.ShootAsync("07-assist", "補助表示と音響表示");
                        Tap(game, FlowKey.Assist);
                        Tap(game, FlowKey.Debug);
                    }
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("08-result", "5 問を解いた結果");

            var finished = game.Flow.Run!;
            capture.Record("collisions", finished.TotalCollisions.ToString(CultureInfo.InvariantCulture));
            capture.Record("ticks", finished.TotalTicks.ToString(CultureInfo.InvariantCulture));
            capture.Record("runHash", finished.Hash().ToString("x8", CultureInfo.InvariantCulture));
        }

        private static void Tap(EchoGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
