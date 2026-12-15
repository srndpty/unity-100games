using System;
using System.Globalization;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 撮影台本。保存領域をメモリに差し替え、操縦役（Pilot）で掘る・境界に置く・20 個置く・
    /// 保存再読込を通しながら、決めた場面で撮る。実時間と人の入力では進めない。
    /// </summary>
    public sealed class VoxelCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<VoxelGame>();
            capture.Record("tickRate", "60 Hz");
            capture.Record("world", $"{VoxelWorld.SizeX}x{VoxelWorld.SizeY}x{VoxelWorld.SizeZ}");
            capture.Record("chunks", VoxelWorld.ChunkCount.ToString(CultureInfo.InvariantCulture));
            await capture.WaitUntilAsync(() => game.Hud != null, 10);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            capture.Record("seed", game.Settings.FirstSeed.ToString(CultureInfo.InvariantCulture));

            game.Render();
            await capture.ShootAsync("00-title", "タイトル（世界の全景）");

            // あそびかたを見て戻る。
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            await capture.ShootAsync("01-howto", "あそびかた");
            Tap(game, FlowKey.Back);
            // 戻るとカーソルは「あそびかた」に残るので、操縦役が選ぶ「あたらしい世界」へ戻す。
            Tap(game, FlowKey.Up);

            var pilot = new Pilot(game.Flow);
            var shotAtPhase = new System.Collections.Generic.Dictionary<PilotPhase, (string Name, string Note)>
            {
                [PilotPhase.LookDown] = ("02-spawn", "スポーン地点"),
                [PilotPhase.FillHole] = ("03-mine-down", "真下を掘った穴"),
                [PilotPhase.PlaceLine] = ("04-boundary-place", "チャンク境界の列に置いて穴から出た"),
                [PilotPhase.SaveAndReload] = ("05-place-line", "後ろへ歩きながら 20 個置いた"),
            };
            var taken = new System.Collections.Generic.HashSet<PilotPhase>();
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > 60 * 120)
                {
                    throw new InvalidOperationException("撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                if (shotAtPhase.TryGetValue(pilot.Phase, out var shot) && taken.Add(pilot.Phase))
                {
                    if (pilot.Phase == PilotPhase.SaveAndReload)
                    {
                        // 置いた列が見えるよう全景から撮る。
                        game.CameraOverride = (
                            new Vector3(VoxelWorld.SizeX / 2f, 30f, -10f),
                            Quaternion.Euler(42f, 0f, 0f));
                    }

                    game.Render();
                    await capture.ShootAsync(shot.Name, shot.Note);
                    game.CameraOverride = null;
                }
            }

            if (!pilot.Finish())
            {
                throw new InvalidOperationException("撮影の操縦が失敗しました：" + string.Join(" / ", pilot.Failures));
            }

            game.Render();
            await capture.ShootAsync("06-reloaded", "保存して読み込み直した世界");
            Tap(game, FlowKey.Back);
            game.Render();
            await capture.ShootAsync("07-pause", "一時停止（保存メニュー）");

            var run = game.Flow.Run;
            capture.Record("mined", run.MinedCount.ToString(CultureInfo.InvariantCulture));
            capture.Record("placed", run.PlacedCount.ToString(CultureInfo.InvariantCulture));
            capture.Record("worldHash", run.WorldHash().ToString("x8", CultureInfo.InvariantCulture));
            capture.Record("faces", ChunkMesher.CountAllFaces(run.World).ToString(CultureInfo.InvariantCulture));
        }

        private static void Tap(VoxelGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true);
            flow.Key(time, key, false);
            flow.StepOneTick();
        }
    }
}
