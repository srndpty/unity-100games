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
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            capture.Record("tickRate", "60 Hz");
            capture.Record("missions", game.Settings.Rules.MissionCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            var cleared = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(cleared);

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

            await ShootProtectedSaveAsync(capture, game, cleared.Content);
            await ShootFailedSaveAsync(capture, game);
            await ShootRereadAsync(capture, game, cleared.Content);
            await ShootNewGameAsync(capture, game, cleared.Content);
        }

        /// <summary>読めないセーブがあるまま始め、達成した後に読めるようになる。</summary>
        private static async Awaitable ShootProtectedSaveAsync(CaptureContext capture, OrbitGame game, string existing)
        {
            game.ReinitializeForCaptureOrTests(new MemorySaveStore { Content = "kind=orbital-mechanics" });
            await ShootAsync(capture, game, "12-broken", "タイトル：壊れたセーブ");

            var store = new MemorySaveStore { Content = existing, ReadFailure = "別のプログラムが使用中です。" };
            game.ReinitializeForCaptureOrTests(store);
            await ShootAsync(capture, game, "13-unreadable", "タイトル：セーブを読めない");

            var flow = game.Flow;
            var pilot = new Pilot(flow);
            await FlyAsync(pilot, () => flow.Screen == FlowScreen.Victory && flow.Lap.Complete);
            await ShootAsync(capture, game, "14-autosave-held", "達成したが自動保存を保留");

            Tap(game, FlowKey.Confirm);
            store.ReadFailure = null;
            Tap(game, FlowKey.Back);
            await ShootAsync(capture, game, "15-paused-unsaved", "一時停止：未保存の達成");
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            Require(flow.Screen == FlowScreen.OverwriteConfirm, "上書きの確認が開かない");
            await ShootAsync(capture, game, "16-overwrite", "上書きの確認");
            Tap(game, FlowKey.Confirm);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            Require(flow.Screen == FlowScreen.DiscardConfirm, "破棄の確認が開かない");
            await ShootAsync(capture, game, "17-discard", "破棄の確認");
            Tap(game, FlowKey.Right);
            Tap(game, FlowKey.Confirm);
            Require(flow.Screen == FlowScreen.Title && store.Content == existing, "破棄で既存のセーブが変わった");
            await ShootAsync(capture, game, "18-found", "タイトル：後から読めたセーブ");
        }

        /// <summary>書き込みに失敗したまま全て達成し、結果画面で保存し直す。</summary>
        private static async Awaitable ShootFailedSaveAsync(CaptureContext capture, OrbitGame game)
        {
            var store = new MemorySaveStore { WriteFailure = "ディスクの空き容量が足りません。" };
            game.ReinitializeForCaptureOrTests(store);
            var flow = game.Flow;
            await FlyAsync(new Pilot(flow), () => flow.Screen == FlowScreen.Result);
            await ShootAsync(capture, game, "19-result-unsaved", "結果：保存できていない");
            store.WriteFailure = null;
            Tap(game, FlowKey.Confirm);
            Require(!flow.SaveFailed && store.Content != null, "再試行で保存できない");
            await ShootAsync(capture, game, "20-result-saved", "結果：保存し直した");
        }

        /// <summary>読めなかったセーブを、タイトルで読み直せた。</summary>
        private static async Awaitable ShootRereadAsync(CaptureContext capture, OrbitGame game, string existing)
        {
            var store = new MemorySaveStore { Content = existing, ReadFailure = "別のプログラムが使用中です。" };
            game.ReinitializeForCaptureOrTests(store);
            game.Render();
            await Awaitable.NextFrameAsync();
            store.ReadFailure = null;
            Tap(game, FlowKey.Confirm);
            Require(game.Flow.Screen == FlowScreen.Title && game.Flow.FoundSave, "読み直しで始まった");
            await ShootAsync(capture, game, "21-reread", "タイトル：読み直せた");
        }

        /// <summary>読めているセーブがあるときの「最初から」。</summary>
        private static async Awaitable ShootNewGameAsync(CaptureContext capture, OrbitGame game, string existing)
        {
            var store = new MemorySaveStore { Content = existing };
            game.ReinitializeForCaptureOrTests(store);
            await ShootAsync(capture, game, "22-known-save", "タイトル：読めているセーブ");
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            Require(game.Flow.Screen == FlowScreen.NewGameConfirm && store.Content == existing, "最初からの確認が開かない");
            await ShootAsync(capture, game, "23-new-game-confirm", "最初から始める確認");
        }

        private static async Awaitable FlyAsync(Pilot pilot, Func<bool> until)
        {
            for (var guard = 1; !until(); guard++)
            {
                Require(guard < 60 * 900 && !pilot.Done, "撮影の操縦が場面に届かない：" + string.Join(" / ", pilot.Failures));
                pilot.Step();
                if (guard % 600 == 0)
                {
                    await Awaitable.NextFrameAsync();
                }
            }
        }

        private static async Awaitable ShootAsync(CaptureContext capture, OrbitGame game, string name, string note)
        {
            game.Render();
            await capture.ShootAsync(name, $"{note}（Tick {game.Flow.Tick}）");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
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
