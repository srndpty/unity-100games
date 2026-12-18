using System;
using System.Globalization;
using Game.App;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>撮影台本。操縦役で 3 ミッションを通しながら撮る。</summary>
    public sealed class OrbitCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<OrbitGame>();
            capture.Record("tickRate", "60 Hz");
            capture.Record("missions", game.Settings.Rules.MissionCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());

            game.Render();
            await capture.ShootAsync("00-title", $"タイトル（Tick {game.Flow.Tick}）");

            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", $"あそびかた（Tick {game.Flow.Tick}）");
            Tap(game, FlowKey.Back);

            var pilot = new Pilot(game.Flow);
            var shotEarly = new System.Collections.Generic.HashSet<int>();
            var shotOrbit = new System.Collections.Generic.HashSet<int>();
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > 60 * 900)
                {
                    throw new InvalidOperationException(
                        "撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                if (game.Flow.Screen == FlowScreen.Victory && game.Flow.Lap.Complete)
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"{8 + game.Flow.Mission:D2}-mission{game.Flow.Mission + 1}-clear",
                        $"ミッション {game.Flow.Mission + 1} の周回後（Tick {game.Flow.Tick}）");
                }

                if (game.Flow.Screen != FlowScreen.Flight)
                {
                    continue;
                }

                if (game.Flow.Ship.Altitude > 30 && shotEarly.Add(game.Flow.Mission))
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"0{2 + (game.Flow.Mission * 2)}-mission{game.Flow.Mission + 1}-climb",
                        $"ミッション {game.Flow.Mission + 1} の上昇と予測線（Tick {game.Flow.Tick}）");
                }

                if (game.Flow.HoldCount >= OrbitFlow.HoldTicks / 2 && shotOrbit.Add(game.Flow.Mission))
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"0{3 + (game.Flow.Mission * 2)}-mission{game.Flow.Mission + 1}-orbit",
                        $"ミッション {game.Flow.Mission + 1} の軌道（Tick {game.Flow.Tick}）");
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("11-result", $"3 ミッション達成の結果（Tick {game.Flow.Tick}）");
            capture.Record("flightTicks", game.Flow.TotalFlightTicks.ToString(CultureInfo.InvariantCulture));
        }

        private static void Tap(OrbitGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
