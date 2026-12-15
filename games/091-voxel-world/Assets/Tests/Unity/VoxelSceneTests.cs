using System;
using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの通し：操縦役・境界編集の両チャンク更新・実入力・タイトル復帰。</summary>
    public sealed class VoxelSceneTests
    {
        [UnityTest]
        public IEnumerator PilotCompletesLoopInTheRealScene()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            var pilot = new Pilot(game.Flow);
            var guard = 0;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(60 * 120), "操縦が長すぎる");
                pilot.Step();
                game.Render();
                yield return null;
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(game.Flow.Run.PlacedCount, Is.GreaterThanOrEqualTo(20));
            Assert.That(game.Flow.Run.Goal.PlacedAcrossChunk, Is.True);
            // 描いている面の合計が、Core の可視面の合計と一致する。
            var drawn = 0;
            foreach (var chunk in game.Chunks)
            {
                drawn += chunk.FaceCount;
            }

            Assert.That(drawn, Is.EqualTo(ChunkMesher.CountAllFaces(game.Flow.Run.World)));
        }

        [UnityTest]
        public IEnumerator BoundaryEditUpdatesBothChunkMeshes()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            for (var i = 0; i < 180 && !game.Flow.Run.PlayerGrounded; i++)
            {
                game.Flow.StepOneTick();
            }

            game.Render();
            // スポーンの列 x=32 はチャンク cx=1 と cx=2 の境界。真下を掘ると両側が変わる。
            var left = ChunkAt(game, new ChunkCoord(1, 0, 2));
            var right = ChunkAt(game, new ChunkCoord(2, 0, 2));
            // 面の数は掘る場所によって変わらないことがあるので、頂点の並びで更新を確かめる。
            var leftBefore = Vertices(left);
            var rightBefore = Vertices(right);
            Assert.That(leftBefore, Is.EqualTo(Expected(game.Flow.Run.World, left.Coord)), "掘る前の左は Core と一致");
            Assert.That(rightBefore, Is.EqualTo(Expected(game.Flow.Run.World, right.Coord)), "掘る前の右は Core と一致");
            var time = game.Flow.TimeOf(game.Flow.Tick) + 0.001;
            game.Flow.Look(time, 0, 460);
            game.Flow.StepOneTick();
            Tap(game, FlowKey.Mine);
            game.Render();
            yield return null;
            Assert.That(game.Flow.Run.MinedCount, Is.EqualTo(1));
            Assert.That(Vertices(left), Is.Not.EqualTo(leftBefore), "左のチャンクも更新される");
            Assert.That(Vertices(right), Is.Not.EqualTo(rightBefore), "右のチャンクも更新される");
            Assert.That(Vertices(left), Is.EqualTo(Expected(game.Flow.Run.World, left.Coord)), "掘った後の左は Core と一致");
            Assert.That(Vertices(right), Is.EqualTo(Expected(game.Flow.Run.World, right.Coord)), "掘った後の右は Core と一致");
            Assert.That(
                left.FaceCount,
                Is.EqualTo(ChunkMesher.Build(game.Flow.Run.World, left.Coord).FaceCount));
            Assert.That(
                right.FaceCount,
                Is.EqualTo(ChunkMesher.Build(game.Flow.Run.World, right.Coord).FaceCount));
        }

        private static Vector3[] Vertices(ChunkView chunk) =>
            chunk.GetComponent<MeshFilter>().sharedMesh.vertices;

        private static Vector3[] Expected(VoxelWorld world, ChunkCoord coord)
        {
            var data = ChunkMesher.Build(world, coord);
            var unit = (float)VoxelConfig.UnitsPerBlock;
            var result = new Vector3[data.VertexCount];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = new Vector3(
                    data.Positions[i * 3] / unit,
                    data.Positions[(i * 3) + 1] / unit,
                    data.Positions[(i * 3) + 2] / unit);
            }

            return result;
        }

        [UnityTest]
        public IEnumerator KeyboardStartsWalksAndPauses()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find(manual: false);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
            yield return WaitFor(() => game.Flow.Run.PlayerGrounded);
            game.Flow.Run.PlayerPosition(out _, out _, out var startZ);
            keyboard.Hold(Key.W);
            yield return WaitFor(() =>
            {
                game.Flow.Run.PlayerPosition(out _, out _, out var z);
                return Math.Abs(z - startZ) > VoxelConfig.UnitsPerBlock / 2;
            });
            keyboard.Hold();
            game.Flow.Run.PlayerPosition(out _, out _, out var walkedZ);
            Assert.That(Math.Abs(walkedZ - startZ), Is.GreaterThan(VoxelConfig.UnitsPerBlock / 2), "W で歩く");

            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = game.Flow.Run.Tick;
            yield return null;
            yield return null;
            Assert.That(game.Flow.Run.Tick, Is.EqualTo(tick), "一時停止中は世界が進まない");
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [UnityTest]
        public IEnumerator TitleAfterPlayingShowsMenu()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Assert.That(game.Hud.Title.text, Is.EqualTo(Texts.Title));
            var titleWorld = TerrainGenerator.Generate(game.Settings.FirstSeed);
            AssertShows(game, titleWorld, "起動直後のタイトルは最初のシードの世界");
            Tap(game, FlowKey.Confirm);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
            for (var i = 0; i < 180 && !game.Flow.Run.PlayerGrounded; i++)
            {
                game.Flow.StepOneTick();
            }

            // 足元を掘って、タイトルの世界と違う世界にしてから戻る。
            game.Flow.Look(game.Flow.TimeOf(game.Flow.Tick) + 0.001, 0, 460);
            game.Flow.StepOneTick();
            Tap(game, FlowKey.Mine);
            Assert.That(game.Flow.Run.MinedCount, Is.EqualTo(1));
            Tap(game, FlowKey.Back);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Down);
            Tap(game, FlowKey.Confirm);
            game.Render();
            yield return null;
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(game.Flow.HasSave, Is.True);
            Assert.That(game.Hud.Title.text, Is.EqualTo(Texts.Title));
            Assert.That(game.Hud.Items.childCount, Is.EqualTo(3), "つづきからが増える");
            AssertShows(game, titleWorld, "遊んでから戻ったタイトルも起動直後と同じ世界");
        }

        private static void AssertShows(VoxelGame game, VoxelWorld world, string message)
        {
            foreach (var chunk in game.Chunks)
            {
                Assert.That(Vertices(chunk), Is.EqualTo(Expected(world, chunk.Coord)), $"{message}：{chunk.Coord}");
            }
        }

        private static ChunkView ChunkAt(VoxelGame game, ChunkCoord coord)
        {
            foreach (var chunk in game.Chunks)
            {
                if (chunk.Coord == coord)
                {
                    return chunk;
                }
            }

            throw new InvalidOperationException($"チャンク {coord} がありません。");
        }

        private static void Tap(VoxelGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true);
            flow.Key(time, key, false);
            flow.StepOneTick();
            game.Render();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Chunkfield");
            var game = Object.FindAnyObjectByType<VoxelGame>();
            Assert.That(game, Is.Not.Null, "Chunkfield シーン（VoxelSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static VoxelGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<VoxelGame>();
            game.Manual = manual;
            return game;
        }

        private static IEnumerator WaitFor(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 5;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
        }
    }
}
