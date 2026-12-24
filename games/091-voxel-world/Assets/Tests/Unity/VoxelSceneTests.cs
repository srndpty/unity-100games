using System;
using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの通し：操縦役・境界編集の両チャンク更新・実入力・タイトル復帰。</summary>
    public sealed class VoxelSceneTests
    {
        /// <summary>エディタの画面で流しても本物のセーブを読まないよう、シーンより先に保存先を決める。</summary>
        [SetUp]
        public void SetUp() => VoxelGame.SetStoreForTests(new MemorySaveStore());

        [TearDown]
        public void TearDown() => VoxelGame.SetStoreForTests(null);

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
                Assert.That(++guard, Is.LessThan(60 * 600), "操縦が長すぎる");
                pilot.Step();
                game.Render();
                yield return null;
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(game.Flow.Run.PlacedCount, Is.GreaterThanOrEqualTo(20));
            Assert.That(game.Flow.Run.Goal.PlacedAcrossChunk, Is.True);
            Assert.That(game.Flow.Run.Goal.All, Is.True, "6 種を掘って全ての目標を達成した");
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
            game.Flow.Look(time, 0, -460);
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
            game.Flow.Run.PlayerPosition(out var startX, out _, out var startZ);
            var cameraForward = Camera.main.transform.forward;
            keyboard.Hold(Key.W);
            yield return WaitFor(() =>
            {
                game.Flow.Run.PlayerPosition(out _, out _, out var z);
                return Math.Abs(z - startZ) > VoxelConfig.UnitsPerBlock / 2;
            });
            keyboard.Hold();
            game.Flow.Run.PlayerPosition(out var walkedX, out _, out var walkedZ);
            Assert.That(Math.Abs(walkedZ - startZ), Is.GreaterThan(VoxelConfig.UnitsPerBlock / 2), "W で歩く");
            Assert.That(
                ((walkedX - startX) * cameraForward.x) + ((walkedZ - startZ) * cameraForward.z),
                Is.GreaterThan(0),
                "W で画面の奥（カメラの前方）へ進む");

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

        /// <summary>
        /// カメラの前方は Core の視線と一致し、画面中央のレイは照準の枠のブロックを通る（いろいろな向きで）。
        /// 枠の角は Core が返したブロックの位置にある。
        /// </summary>
        [UnityTest]
        public IEnumerator CameraAndTargetBoxFollowTheCoreRay()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
            Tap(game, FlowKey.Confirm);
            for (var i = 0; i < 180 && !game.Flow.Run.PlayerGrounded; i++)
            {
                game.Flow.StepOneTick();
            }

            var camera = Camera.main;
            var box = Object.FindAnyObjectByType<LineRenderer>(FindObjectsInactive.Include);
            var targeted = 0;
            foreach (var (dx, dy) in new[] { (0, -300), (400, -100), (-900, -80), (1500, -250), (300, 200), (0, -460) })
            {
                game.Flow.Look(game.Flow.TimeOf(game.Flow.Tick) + 0.001, dx, dy);
                game.Flow.StepOneTick();
                game.Render();
                var run = game.Flow.Run;
                run.LookDirection(out var lx, out var ly, out var lz);
                var look = new Vector3(lx, ly, lz).normalized;
                Assert.That(Vector3.Dot(camera.transform.forward, look), Is.GreaterThan(0.9999f), $"視線 ({dx},{dy})");
                if (!run.TryTarget(out var hit))
                {
                    Assert.That(box.gameObject.activeSelf, Is.False, $"照準なしなら枠を出さない ({dx},{dy})");
                    continue;
                }

                targeted++;
                var block = new Bounds(new Vector3(hit.X + 0.5f, hit.Y + 0.5f, hit.Z + 0.5f), Vector3.one * 1.01f);
                Assert.That(block.IntersectRay(camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0))), Is.True,
                    $"画面中央のレイが照準のブロック ({hit.X},{hit.Y},{hit.Z}) を通る ({dx},{dy})");
                Assert.That(box.gameObject.activeSelf, Is.True);
                Assert.That(Vector3.Distance(box.GetPosition(0), new Vector3(hit.X, hit.Y, hit.Z)), Is.LessThan(0.01f),
                    $"枠の角が照準のブロックにある ({dx},{dy})");
            }

            Assert.That(targeted, Is.GreaterThanOrEqualTo(3), "照準のある向きを確かめた");
        }

        /// <summary>実際のマウス：上へ動かすと上を向き、ホイールを奥へ回すと前のブロック、手前へ回すと次のブロック。</summary>
        [UnityTest]
        public IEnumerator MouseLooksUpAndWheelSelectsInScreenOrder()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = Find(manual: false);
                game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
                game.Manual = false;
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                Assert.That(game.Flow.Run.Selected, Is.EqualTo(BlockKind.Grass));

                var pitch = game.Flow.Run.Pitch;
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(0, 30) });
                yield return WaitFor(() => game.Flow.Run.Pitch != pitch);
                Assert.That(game.Flow.Run.Pitch, Is.GreaterThan(pitch), "マウスを上へ動かすと上を向く");

                InputSystem.QueueStateEvent(mouse, new MouseState { scroll = new Vector2(0, 120) });
                yield return WaitFor(() => game.Flow.Run.Selected != BlockKind.Grass);
                Assert.That(game.Flow.Run.Selected, Is.EqualTo(BlockKind.Sand), "奥へ回すと前（左）へ。先頭からは末尾へ回る");

                InputSystem.QueueStateEvent(mouse, new MouseState { scroll = new Vector2(0, -120) });
                yield return WaitFor(() => game.Flow.Run.Selected != BlockKind.Sand);
                Assert.That(game.Flow.Run.Selected, Is.EqualTo(BlockKind.Grass), "手前へ回すと次（右）へ");
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        /// <summary>
        /// 実際のマウス：左ボタンを押したまま一時停止し、停止中に離してキーボードで再開すると、
        /// 再開した後の最初の押下で掘れる（停止中の解放が Flow に届く）。
        /// </summary>
        [UnityTest]
        public IEnumerator MouseReleaseWhilePausedLetsNextPressMine()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = Find(manual: false);
                game.ReinitializeForCaptureOrTests(new MemorySaveStore(), game.Settings.FirstSeed);
                game.Manual = false;
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                yield return WaitFor(() => game.Flow.Run.PlayerGrounded);
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(0, -460) });
                yield return WaitFor(() => game.Flow.Run.Pitch < -9000);
                Assert.That(game.Flow.Run.TryTarget(out _), Is.True, "足元を狙っている");

                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return WaitFor(() => game.Flow.Run.MinedCount == 1);
                Assert.That(game.Flow.Run.MinedCount, Is.EqualTo(1), "押すと掘る");

                yield return keyboard.Tap(Key.Escape);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                yield return WaitFor(() => game.Flow.Run.PlayerGrounded && game.Flow.Run.TryTarget(out _));

                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return WaitFor(() => game.Flow.Run.MinedCount == 2);
                Assert.That(game.Flow.Run.MinedCount, Is.EqualTo(2), "停止中に離したので、再開後の最初の押下で掘る");
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return null;
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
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
            game.Flow.Look(game.Flow.TimeOf(game.Flow.Tick) + 0.001, 0, -460);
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
