using System;
using System.Collections;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    public sealed class PerspectiveSceneTests
    {
        [UnityTest]
        public IEnumerator AllFiveRoomsAreSolvedInTheRealScene()
        {
            yield return Load();
            var game = Find();
            var shots = 0;
            foreach (var point in new PerspectiveWalkthrough(game).Run())
            {
                shots++;
                yield return null;
                if (point.EndsWith("-aim", StringComparison.Ordinal))
                {
                    Assert.That(game.Preview.HasValue, Is.True, point);
                    Assert.That(game.Preview.Value.IsOk, Is.True, point);
                    Assert.That(game.Hud.Hold.text, Does.StartWith("辺"), point);
                }
            }

            Assert.That(shots, Is.EqualTo(PerspectiveWalkthrough.Shots.Length + 2));
            Assert.That(game.Flow.Screen, Is.EqualTo(PerspectiveScreen.Result));
            Assert.That(game.Hud.Title.text, Is.EqualTo("全区画を通過"));
            Assert.That(game.Hud.Records.childCount, Is.EqualTo(RoomCatalog.Count + 1), "見出しと 5 区画の行");
        }

        [UnityTest]
        public IEnumerator HeldBoxKeepsItsApparentSizeWithinOnePixel()
        {
            yield return Load();
            var game = Find();
            var flow = StartPlaying(game);
            var room = flow.Room;
            ViewAngle.LookAt(room.Eye, room.Definition.Boxes[0].Center, out var yaw, out var pitch);
            flow.StepTick(0, 0, new[] { new Intent(IntentKind.Use, yaw, pitch) });
            Assert.That(room.Held, Is.Zero);

            // 段の正面を水平に見たまま歩いて近づくと、箱は近く小さくなるが画面の上では同じ大きさ。
            flow.Look(-flow.Yaw, -flow.Pitch);
            game.Render();
            var far = game.Preview.Value;
            var farPixels = FrontFaceHeight(game, far.Box);
            for (var i = 0; i < 40; i++)
            {
                flow.StepTick(1, 0);
            }

            game.Render();
            var near = game.Preview.Value;
            var nearPixels = FrontFaceHeight(game, near.Box);
            Assert.That(far.IsOk && near.IsOk, Is.True);
            Assert.That((far.Distance - near.Distance) / (double)Vec3i.Meter, Is.GreaterThan(1.5), "距離が変わった");
            Assert.That(near.Box.Size.Y, Is.LessThan(far.Box.Size.Y), "近いほど小さい");
            Assert.That(Mathf.Abs(farPixels - nearPixels), Is.LessThanOrEqualTo(1f), $"{farPixels} px と {nearPixels} px");

            var box = game.ActiveRoom.Box(0);
            Assert.That(RoomLayout.Matches(box, near.Box), Is.True, "描いた箱はプレビューの解そのもの");
        }

        [UnityTest]
        public IEnumerator BlockedPreviewIsRedAndReleaseIsRefusedWithAReason()
        {
            yield return Load();
            var game = Find();
            var flow = StartPlaying(game);
            var room = flow.Room;
            ViewAngle.LookAt(room.Eye, room.Definition.Boxes[0].Center, out var yaw, out var pitch);
            flow.StepTick(0, 0, new[] { new Intent(IntentKind.Use, yaw, pitch) });
            flow.Look(-flow.Yaw, -ViewAngle.MaxPitch - flow.Pitch);
            game.Render();
            Assume.That(game.Preview.Value.IsOk, Is.False, "真下を見ると体に食い込む");
            Assert.That(game.ActiveRoom.Box(0).GetComponent<MeshRenderer>().sharedMaterial.name, Is.EqualTo("Blocked"));
            Assert.That(game.Hud.Hold.text, Does.EndWith("置けない"));
            flow.StepTick(0, 0, new[] { new Intent(IntentKind.Use, flow.Yaw, flow.Pitch) });
            game.Render();
            Assert.That(room.Held, Is.Zero, "持ったまま");
            Assert.That(game.Feedback, Is.EqualTo(PerspectiveHud.Refusal(flow.LastResults[0].Refusal)));
            Assert.That(game.Feedback, Is.Not.Empty);
            for (var i = 0; i < PerspectiveGame.FeedbackTicks; i++)
            {
                flow.StepTick(0, 0);
            }

            game.Render();
            Assert.That(game.Feedback, Is.Empty, "知らせは Tick で消える");
        }

        [UnityTest]
        public IEnumerator KeyboardAndMouseWalkGrabPauseAndResume()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = Find(manual: false);
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == PerspectiveScreen.Playing);
                var flow = game.Flow;
                var startZ = flow.Room.Feet.Z;
                keyboard.Hold(Key.W);
                yield return WaitFor(() => flow.Room.Feet.Z > startZ + Vec3i.Meter / 2);
                keyboard.Hold();
                yield return null;
                yield return null;
                var stopped = flow.Room.Feet.Z;
                yield return null;
                yield return null;
                Assert.That(flow.Room.Feet.Z, Is.EqualTo(stopped), "離したら止まる");

                ViewAngle.LookAt(flow.Room.Eye, Center(flow.Room.BoxAt(0)), out var yaw, out var pitch);
                flow.Look(yaw - flow.Yaw, pitch - flow.Pitch);
                yield return null;
                Assert.That(game.Hud.Reticle.ClassListContains("target"), Is.True, "照準が箱に重なる");
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return WaitFor(() => flow.Room.Held == 0);
                Assert.That(flow.Room.Held, Is.Zero, "左クリックで掴む");
                Assert.That(game.Hud.Hold.text, Does.StartWith("辺"));

                var yawBefore = flow.Yaw;
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(100, 0) });
                yield return null;
                yield return null;
                Assert.That(flow.Yaw, Is.Not.EqualTo(yawBefore), "マウスで視点が回る");

                yield return keyboard.Tap(Key.Escape);
                Assert.That(flow.Paused, Is.True);
                var tick = flow.Room.Tick;
                keyboard.Hold(Key.W);
                yield return null;
                yield return null;
                keyboard.Hold();
                Assert.That(flow.Room.Tick, Is.EqualTo(tick), "止まっている間は進まない");
                Assert.That(game.Hud.Description.text.Contains("ヒント：", StringComparison.Ordinal), Is.False, "開くまでヒントは出さない");
                yield return keyboard.Tap(Key.H);
                Assert.That(flow.HintVisible, Is.True, "H でヒントを開く");
                Assert.That(game.Hud.Description.text.Contains(flow.CurrentDefinition.Hint, StringComparison.Ordinal), Is.True);
                Assert.That(game.Hud.HintButton.text, Does.StartWith("ヒントを閉じる"));
                game.OnApplicationFocus(false);
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                Assert.That(flow.Paused, Is.False, "Enter で再開");
                yield return WaitFor(() => flow.Room.Tick > tick);
                Assert.That(flow.Room.Held, Is.Zero, "再開しても持ったまま");
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest]
        public IEnumerator TitleAfterPlayingLooksLikeStartup()
        {
            yield return Load();
            var game = Find();
            var camera = game.View.transform;
            var startPosition = camera.position;
            var startRotation = camera.rotation;
            var startBox = (game.ActiveRoom.Box(0).localPosition, game.ActiveRoom.Box(0).localScale);
            var title = game.Hud.Title.text;

            var flow = game.Flow;
            flow.Start(0);
            var pilot = new RoutePilot(flow);
            while (!(flow.RoomIndex == 0 && pilot.CurrentStep == "箱の手前へ"))
            {
                pilot.Step();
            }

            game.Render();
            Assert.That(game.ActiveRoom.Box(0).localScale, Is.Not.EqualTo(startBox.localScale), "箱を大きくした");
            Assert.That(flow.Pause(), Is.True);
            game.ReturnToTitle();
            yield return null;
            Assert.That(flow.Screen, Is.EqualTo(PerspectiveScreen.Title));
            Assert.That(camera.position, Is.EqualTo(startPosition));
            Assert.That(camera.rotation, Is.EqualTo(startRotation));
            Assert.That(game.ActiveRoom.Box(0).localPosition, Is.EqualTo(startBox.localPosition));
            Assert.That(game.ActiveRoom.Box(0).localScale, Is.EqualTo(startBox.localScale));
            Assert.That(game.Hud.Title.text, Is.EqualTo(title));
            Assert.That(game.Hud.Menu.resolvedStyle.display, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex));
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("ScaleAtelier");
            var game = Object.FindAnyObjectByType<PerspectiveGame>();
            Assert.That(game, Is.Not.Null);
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static PerspectiveGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<PerspectiveGame>();
            game.Manual = manual;
            return game;
        }

        private static Vec3i Center(Box3i box) =>
            new(box.Min.X + (box.Size.X / 2), box.Min.Y + (box.Size.Y / 2), box.Min.Z + (box.Size.Z / 2));

        private static PerspectiveFlow StartPlaying(PerspectiveGame game)
        {
            var flow = game.Flow;
            Assert.That(flow.Start(0), Is.True);
            while (flow.Screen == PerspectiveScreen.RoomIntro)
            {
                flow.StepTick(0, 0);
            }

            return flow;
        }

        /// <summary>箱の手前の面の、画面の上での高さ（ピクセル）。</summary>
        private static float FrontFaceHeight(PerspectiveGame game, Box3i box)
        {
            var origin = RoomLayout.Origin(game.Flow.RoomIndex);
            var center = RoomLayout.Center(box);
            var size = RoomLayout.Size(box);
            var top = origin + new Vector3(center.x, center.y + (size.y / 2), center.z - (size.z / 2));
            var bottom = origin + new Vector3(center.x, center.y - (size.y / 2), center.z - (size.z / 2));
            return game.View.WorldToScreenPoint(top).y - game.View.WorldToScreenPoint(bottom).y;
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
