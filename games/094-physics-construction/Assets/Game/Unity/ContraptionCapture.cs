using System;
using System.Globalization;
using Game.App;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>撮影台本。操縦役で 3 課題を通しながら編集と実行を撮る。</summary>
    public sealed class ContraptionCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<ContraptionGame>();
            capture.Record("tickRate", "60 Hz");
            capture.Record("challenges", game.Settings.Rules.ChallengeCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());

            game.Render();
            await capture.ShootAsync("00-title", "タイトル");

            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);
            Tap(game, FlowKey.Up);

            var pilot = new Pilot(game.Flow);
            var shotEdit = new System.Collections.Generic.HashSet<int>();
            var shotRun = new System.Collections.Generic.HashSet<int>();
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > 60 * 600)
                {
                    throw new InvalidOperationException(
                        "撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                var before = game.Flow.Screen;
                pilot.Step();
                if (before == FlowScreen.Edit && game.Flow.Screen == FlowScreen.Run &&
                    shotEdit.Add(game.Flow.Challenge))
                {
                    // 実行直後の姿を編集の成果として撮る。
                    game.Render();
                    await capture.ShootAsync(
                        $"0{2 + (game.Flow.Challenge * 2)}-challenge{game.Flow.Challenge + 1}-run",
                        $"課題 {game.Flow.Challenge + 1} の実行開始");
                }

                if (game.Flow.Screen == FlowScreen.Run && game.Flow.Simulation != null &&
                    game.Flow.Simulation.Tick > 600 && shotRun.Add(game.Flow.Challenge))
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"0{3 + (game.Flow.Challenge * 2)}-challenge{game.Flow.Challenge + 1}-mid",
                        $"課題 {game.Flow.Challenge + 1} の途中");
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("08-result", "3 課題達成の結果");
            capture.Record("runTicks", game.Flow.TotalRunTicks.ToString(CultureInfo.InvariantCulture));
        }

        private static void Tap(ContraptionGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
