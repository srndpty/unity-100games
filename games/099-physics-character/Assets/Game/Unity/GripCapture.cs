using System;
using System.Globalization;
using Game.App;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>撮影台本。状態機械の通しとポーズを撮る（物理完走は人間側確認）。</summary>
    public sealed class GripCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<GripGame>();
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            capture.Record("tickRate", "60 Hz");
            capture.Record(
                "sections",
                game.Settings.Rules.SectionCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());

            game.PoseForCapture(0);
            game.Render();
            await capture.ShootAsync("00-title", "タイトル");

            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);

            var pilot = new Pilot(game.Flow);
            var guard = 0;
            var lastSection = -1;
            while (!pilot.Done)
            {
                if (++guard > 600)
                {
                    throw new InvalidOperationException(
                        "撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                if (game.Flow.Screen == FlowScreen.Play && game.Flow.Session.Section != lastSection)
                {
                    lastSection = game.Flow.Session.Section;
                    game.PoseForCapture(lastSection);
                    game.Render();
                    await capture.ShootAsync(
                        $"0{2 + game.Flow.Session.Section}-section{game.Flow.Session.Section}",
                        Texts.SectionName(game.Flow.Session.Section));
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("05-result", "クリア");
        }

        private static void Tap(GripGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
