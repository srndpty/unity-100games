using System;
using System.Globalization;
using Game.App;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>撮影台本。AI 対戦を決着まで進めながら撮る。</summary>
    public sealed class DeductionCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<DeductionGame>();
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            capture.Record("tickRate", "60 Hz");
            capture.Record(
                "players",
                game.Settings.Rules.PlayerCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());

            game.Render();
            await capture.ShootAsync("00-title", "タイトル");

            for (var i = 0; i < 3; i++)
            {
                Tap(game, FlowKey.Down);
            }

            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);

            var pilot = new Pilot(game.Flow);
            var shotPhases = new System.Collections.Generic.HashSet<int>();
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > Pilot.MaxSteps)
                {
                    throw new InvalidOperationException(
                        "撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                if (game.Flow.Screen == FlowScreen.Play &&
                    shotPhases.Add((int)game.Flow.View.Phase))
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"0{2 + (int)game.Flow.View.Phase}-{game.Flow.View.Phase}",
                        Texts.PhaseName(game.Flow.View.Phase));
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("05-result", "結果");
        }

        private static void Tap(DeductionGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
