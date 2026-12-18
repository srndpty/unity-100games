using System;
using System.Globalization;
using Game.App;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>撮影台本。仮想相手と3問を完走しながら撮る。</summary>
    public sealed class CoopCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<CoopGame>();
            capture.Record("tickRate", "60 Hz");
            capture.Record("puzzles", game.Settings.Rules.PuzzleCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());

            game.Render();
            await capture.ShootAsync("00-title", "タイトル");

            for (var i = 0; i < 4; i++)
            {
                Tap(game, FlowKey.Down);
            }

            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);

            var pilot = new Pilot(game.Flow);
            var shot = new System.Collections.Generic.HashSet<int>();
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > 60 * 900)
                {
                    throw new InvalidOperationException(
                        "撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                if (game.Flow.Screen == FlowScreen.Play &&
                    game.Flow.View.Puzzle < 3 && shot.Add(game.Flow.View.Puzzle))
                {
                    game.Render();
                    await capture.ShootAsync(
                        $"0{2 + game.Flow.View.Puzzle}-puzzle{game.Flow.View.Puzzle + 1}",
                        Texts.PuzzleName(game.Flow.View.Puzzle));
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("05-result", "脱出成功");

            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            if (game.Flow.Screen != FlowScreen.Play || game.Flow.Mode != MatchMode.VirtualOperator)
            {
                throw new InvalidOperationException("撮影で実行係を開始できません。");
            }

            game.Render();
            await capture.ShootAsync("06-operator", "実行係の操作盤");
        }

        private static void Tap(CoopGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
