using System;
using System.Globalization;
using Game.App;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>撮影台本。仮想相手と疑似回線で対戦しながら撮る。</summary>
    public sealed class RallyCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<RallyGame>();
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            capture.Record("tickRate", "60 Hz");
            capture.Record("winScore", game.Settings.Rules.WinScore.ToString(CultureInfo.InvariantCulture));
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
            var shotEarly = false;
            var shotMid = false;
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > 60 * 900)
                {
                    throw new InvalidOperationException(
                        "撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                if (game.Flow.Screen != FlowScreen.Play)
                {
                    continue;
                }

                if (!shotEarly && game.Flow.Session.CurrentTick > 300)
                {
                    shotEarly = true;
                    game.Render();
                    await capture.ShootAsync("02-rally", "ラリー中（ロールバック計測表示）");
                }

                if (!shotMid &&
                    game.Flow.Session.State.LeftScore + game.Flow.Session.State.RightScore >= 3)
                {
                    shotMid = true;
                    game.Render();
                    await capture.ShootAsync("03-midgame", "中盤のスコア");
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("04-result", "試合結果");
            capture.Record("hashComparisons", game.Flow.HashComparisons.ToString(CultureInfo.InvariantCulture));
            capture.Record("hashMismatch", game.Flow.HashMismatch.ToString());
            capture.Record("maxRollbackTicks", game.Flow.Session.MaxRollbackTicks.ToString(CultureInfo.InvariantCulture));
            capture.Record("rollbacks", game.Flow.Session.RollbackCount.ToString(CultureInfo.InvariantCulture));
            capture.Record("predictionMisses", game.Flow.Session.PredictionMisses.ToString(CultureInfo.InvariantCulture));
        }

        private static void Tap(RallyGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
