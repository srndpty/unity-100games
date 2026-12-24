using System;
using System.Globalization;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>撮影台本。解法 A の通しを撮る。</summary>
    public sealed class ShrineCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<ShrineGame>();
            if (game.FirstStore is not MemorySaveStore)
            {
                // 本物の記録を読むと画像が変わる。ここだけが、バッチ実行でない撮影の隔離を確かめられる
                throw new InvalidOperationException("撮影の始めに、隔離していない保存先を読みました。");
            }

            capture.Record("tickRate", "60 Hz");
            capture.Record(
                "mechanisms",
                game.Settings.Rules.MechanismCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            var records = new MemorySaveStore();
            game.ReinitializeForCaptureOrTests(records);
            game.FreezeCapturePose();

            game.Render();
            await capture.ShootAsync("00-title", "タイトル");

            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);

            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("02-entrance", "祠の入口");
            game.Flow.SelectEffect(Effect.Wind);
            game.CastWithoutTarget();
            game.Render(0.14f);
            await capture.ShootAsync("02b-free-wind", "足元から前方へ風を放つ");
            game.FreezeCapturePose(new Vector3(-6f, 1f, 2.3f));
            game.CaptureCast(Shrine.MetalBox, Effect.Electric);
            await capture.ShootAsync("03-electric", "金属箱から通電");
            game.FreezeCapturePose(new Vector3(-3f, 1f, -3.4f));
            game.CaptureCast(Shrine.Plank, Effect.Water);
            await capture.ShootAsync("04-water", "水で板が浮き上がる");
            game.FreezeCapturePose(new Vector3(5.7f, 1f, 0f));
            game.Flow.ObserveCrossingSupport(CrossingRoute.Bridge);
            game.Flow.ObserveCrossingBank(east: true);
            game.CaptureCast(Shrine.Contact, Effect.Electric);
            game.Render(0.65f);
            await capture.ShootAsync("05-open", "橋を渡ると開いた扉の先に祭壇が見える");
            game.Flow.ReachAltar();
            if (game.Flow.Screen != FlowScreen.Result || game.Flow.Solutions != 1)
            {
                throw new InvalidOperationException("解法Aの撮影台本が完走しませんでした。");
            }

            game.ReinitializeForCaptureOrTests(records);
            Tap(game, FlowKey.Confirm);
            var flow = game.Flow;
            game.FreezeCapturePose(new Vector3(-3f, 1f, 0f));
            game.CaptureCast(Shrine.Bridge, Effect.Fire);
            await capture.ShootAsync("06-burning", "橋が燃える");
            for (var i = 0; i < game.Settings.Rules.BurnTicks; i++)
            {
                flow.StepOneTick();
            }
            game.FreezeCapturePose(new Vector3(-3f, 1f, -4f));
            game.CaptureCast(Shrine.Plank, Effect.Wind);
            await capture.ShootAsync("07-wind", "風で板が動く");
            game.CaptureCast(Shrine.Plank, Effect.Water);
            game.CaptureCast(Shrine.Channel, Effect.Electric);
            game.Render(0.25f);
            await capture.ShootAsync("08-floating", "水路を通電し、浮いた板を渡る");
            game.FreezeCapturePose(new Vector3(6.4f, 1f, -2f));
            flow.ObserveCrossingSupport(CrossingRoute.FloatingPlank);
            flow.ObserveCrossingBank(east: true);
            game.CaptureCast(Shrine.Contact, Effect.Electric);
            flow.ReachAltar();
            if (flow.Screen != FlowScreen.Result || flow.Solutions != 2)
            {
                throw new InvalidOperationException("解法Bの撮影台本が完走しませんでした。");
            }
            game.FreezeCapturePose(new Vector3(11f, 1f, 0f));
            game.Render(0.65f);
            await capture.ShootAsync("09-result", "祭壇に到達、2解法を記録");
        }

        private static void Tap(ShrineGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
