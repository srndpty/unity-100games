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
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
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

            await ShootUnreadableRecord(capture, game);
        }

        /// <summary>読めない記録と未保存のクリア：結果・タイトル・つくりなおしの確認とその後。</summary>
        private static async Awaitable ShootUnreadableRecord(CaptureContext capture, CoopGame game)
        {
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = "壊れた成績" });
            var pilot = new Pilot(game.Flow);
            pilot.RunToEnd();
            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("07-unsaved-result", "読めない記録と未保存のクリア（結果画面）");
            Select(game, "タイトルへ", FlowScreen.Title);
            await capture.ShootAsync("08-unsaved-title", "未保存のクリア（タイトル）");
            Select(game, Texts.RemakeItem, FlowScreen.RemakeConfirm);
            await capture.ShootAsync("09-remake-question", "つくりなおしの確認（既定はやめる）");
            Select(game, "つくりなおす", FlowScreen.RemakeConfirm);
            if (game.Flow.Notice != null)
            {
                throw new InvalidOperationException("撮影で記録をつくりなおせません：" + game.Flow.Notice);
            }

            await capture.ShootAsync("10-remade", "つくりなおした後");
        }

        private static void Select(CoopGame game, string label, FlowScreen expected)
        {
            var index = Array.IndexOf(game.Flow.CurrentItems, label);
            for (var i = 0; i < game.Flow.CurrentItems.Length && game.Flow.Cursor != index; i++)
            {
                Tap(game, FlowKey.Down);
            }

            Tap(game, FlowKey.Confirm);
            if (index < 0 || game.Flow.Screen != expected)
            {
                throw new InvalidOperationException($"撮影で「{label}」を選べません。");
            }

            game.Render();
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
