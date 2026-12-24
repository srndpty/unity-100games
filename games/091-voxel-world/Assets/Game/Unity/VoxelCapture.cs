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
    /// 保存再読込・6 種を掘る・結果の画面を通しながら、決めた場面で撮る。実時間と人の入力では進めない。
    /// </summary>
    public sealed class VoxelCapture : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = GetComponent<VoxelGame>();
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);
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
                [PilotPhase.Gather] = ("06-reloaded", "保存して読み込み直した世界"),
                [PilotPhase.Resume] = ("07-result", "6 種を掘って全ての目標を達成した結果"),
            };
            var taken = new System.Collections.Generic.HashSet<PilotPhase>();
            var guard = 0;
            while (!pilot.Done)
            {
                if (++guard > 60 * 600)
                {
                    throw new InvalidOperationException("撮影の操縦が長すぎます：" + string.Join(" / ", pilot.Failures));
                }

                pilot.Step();
                if (shotAtPhase.TryGetValue(pilot.Phase, out var shot) && taken.Add(pilot.Phase))
                {
                    if (pilot.Phase == PilotPhase.SaveAndReload)
                    {
                        // 置いた列（スポーンの穴から今の位置まで）を、列の横の斜め上から撮る。
                        game.CameraOverride = LineView(game.Flow.Run!);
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

            // 結果の画面から続けて建築に戻った所で一時停止する。
            Tap(game, FlowKey.Back);
            game.Render();
            await capture.ShootAsync("08-pause", "続けて建築に戻って一時停止（保存メニュー）");

            var run = game.Flow.Run;
            capture.Record("mined", run.MinedCount.ToString(CultureInfo.InvariantCulture));
            capture.Record("placed", run.PlacedCount.ToString(CultureInfo.InvariantCulture));
            capture.Record("worldHash", run.WorldHash().ToString("x8", CultureInfo.InvariantCulture));
            capture.Record("faces", ChunkMesher.CountAllFaces(run.World).ToString(CultureInfo.InvariantCulture));
        }

        private static (Vector3 Position, Quaternion Rotation) LineView(VoxelRun run)
        {
            var unit = (float)VoxelConfig.UnitsPerBlock;
            TerrainGenerator.TryFindSafeSpawn(run.World, out var sx, out _, out var sz);
            run.PlayerPosition(out var px, out var py, out var pz);
            var middle = new Vector3((sx + px) / 2f / unit, py / unit, (sz + pz) / 2f / unit);
            var along = new Vector3(px - sx, 0, pz - sz);
            along = along.sqrMagnitude > 0 ? along.normalized : Vector3.forward;
            var side = new Vector3(-along.z, 0, along.x);
            var position = middle + (side * 14f) + (Vector3.up * 12f);
            return (position, Quaternion.LookRotation(middle - position));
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
