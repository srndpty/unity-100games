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
        /// <summary>実行中を撮る Tick（坂を登る途中・溝の上を渡る途中）。</summary>
        private static readonly int[] _runShotTick = { 180, 300, 260 };

        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<ContraptionGame>();
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            capture.Record("tickRate", "60 Hz");
            capture.Record("challenges", game.Settings.Rules.ChallengeCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            var store = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(store);

            game.Render();
            await capture.ShootAsync("00-title", "タイトル");

            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);

            var pilot = new Pilot(game.Flow, store);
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

                pilot.Step();
                var challenge = game.Flow.Challenge;
                if (game.Flow.Screen == FlowScreen.Edit && pilot.Built && shotEdit.Add(challenge))
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"0{2 + (challenge * 2)}-challenge{challenge + 1}-edit",
                        $"課題 {challenge + 1} の機械を組んだ編集画面");
                }

                if (game.Flow.Screen == FlowScreen.Run && game.Flow.Simulation != null &&
                    game.Flow.Simulation.Tick >= _runShotTick[challenge] && shotRun.Add(challenge))
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"0{3 + (challenge * 2)}-challenge{challenge + 1}-run",
                        $"課題 {challenge + 1} の実行中");
                }
            }

            if (shotEdit.Count != 3 || shotRun.Count != 3)
            {
                throw new InvalidOperationException("撮影の場面が足りません。");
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
