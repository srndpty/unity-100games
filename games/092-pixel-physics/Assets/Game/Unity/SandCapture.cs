using System;
using System.Collections.Generic;
using System.Globalization;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 撮影台本。保存領域をメモリに差し替え、操縦役で水をためる・木を燃やす・砂を積む・
    /// 結果・保存再読込を通しながら、決めた場面で撮る。実時間と人の入力では進めない。
    /// </summary>
    public sealed class SandCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<SandGame>();
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
            capture.Record("tickRate", "60 Hz");
            capture.Record("grid", $"{SandWorld.Width}x{SandWorld.Height}");
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            capture.Record("seed", game.Settings.FirstSeed.ToString(CultureInfo.InvariantCulture));

            game.Render();
            await capture.ShootAsync("00-title", "タイトル（初期地形）");

            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);

            var pilot = new Pilot(game.Flow);
            var shotAtPhase = new Dictionary<Pilot.PilotPhase, (string Name, string Note)>
            {
                [Pilot.PilotPhase.BurnWood] = ("02-pool-water", "水をためた"),
                [Pilot.PilotPhase.PileSand] = ("03-burn-wood", "木を燃やし切った"),
                [Pilot.PilotPhase.WaitResult] = ("04-pile-sand", "砂山を積んだ"),
                [Pilot.PilotPhase.ContinueAndSave] = ("05-result", "目標をすべて達成した結果"),
            };
            var taken = new HashSet<Pilot.PilotPhase>();
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > 60 * 300)
                {
                    throw new InvalidOperationException(
                        "撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                if (shotAtPhase.TryGetValue(pilot.Phase, out var shot) && taken.Add(pilot.Phase))
                {
                    game.Render();
                    await capture.ShootAsync(shot.Name, shot.Note);
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException(
                    "撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("06-reloaded", "保存して読み込み直した世界");
            Tap(game, FlowKey.Back);
            game.Render();
            await capture.ShootAsync("07-pause", "一時停止（保存メニュー）");

            var run = game.Flow.Run!;
            capture.Record("edited", run.World.EditedCells.ToString(CultureInfo.InvariantCulture));
            capture.Record("burned", run.World.BurnedWood.ToString(CultureInfo.InvariantCulture));
            capture.Record("worldHash", run.World.Hash().ToString("x8", CultureInfo.InvariantCulture));
        }

        private static void Tap(SandGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }
    }
}
