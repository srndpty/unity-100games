using System.Collections;
using Game.App;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace Game.Unity.Tests
{
    public sealed class PortalSceneTests
    {
        [UnityTest]
        public IEnumerator AllFiveChambersCanBeSolved()
        {
            yield return SceneManager.LoadSceneAsync("GateRelay");
            var game = Object.FindAnyObjectByType<PortalGame>();
            game.Manual = true;
            var points = 0;
            foreach (var checkpoint in new PortalWalkthrough(game).Run())
            {
                yield return null;
                yield return null;
                points++;
                if (checkpoint == "01-linked-apertures" &&
                    SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    Assert.That(game.RecursionDepth, Is.EqualTo(2));
                    Assert.That(game.RenderRequests, Is.InRange(2, 4));
                }
            }

            Assert.That(points, Is.EqualTo(7));
            Assert.That(game.Screen, Is.EqualTo(PortalScreen.Result));
            yield return ClickTitleButton();
            Assert.That(game.Screen, Is.EqualTo(PortalScreen.Title));
            Assert.That(game.TickCount, Is.Zero);
            game.StartRun();
            Assert.That(game.RoomIndex, Is.Zero);
            Assert.That(game.HasPortal(0), Is.False);
        }

        [UnityTest]
        public IEnumerator RealKeyboardAndMouseReachPlacementPauseAndReset()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return SceneManager.LoadSceneAsync("GateRelay");
                var game = Object.FindAnyObjectByType<PortalGame>();
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Screen == PortalScreen.Playing);
                Assert.That(game.Screen, Is.EqualTo(PortalScreen.Playing));

                game.AimAt(new Vector3(0, 1.28f, 22));
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return WaitFor(() => game.HasPortal(0));
                Assert.That(game.HasPortal(0), Is.True);

                var before = game.TickCount;
                game.AimAt(new Vector3(4, 0.25f, 5));
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return WaitFor(() => game.TickCount > before);
                Assert.That(game.HasPortal(1), Is.False);
                game.OnApplicationFocus(false);
                Assert.That(game.Screen, Is.EqualTo(PortalScreen.Paused));
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                Assert.That(game.Screen, Is.EqualTo(PortalScreen.Paused));
                yield return keyboard.Tap(Key.Enter);
                yield return keyboard.Tap(Key.R);
                yield return WaitFor(() => !game.HasPortal(0));
                Assert.That(game.HasPortal(0), Is.False);

                game.AimAt(new Vector3(0, 1.28f, 22));
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return WaitFor(() => game.HasPortal(0));
                Assert.That(game.HasPortal(0), Is.True);
                yield return keyboard.Tap(Key.Escape);
                Assert.That(game.Screen, Is.EqualTo(PortalScreen.Paused));
                yield return ClickTitleButton();
                Assert.That(game.Screen, Is.EqualTo(PortalScreen.Title));
                Assert.That(game.HasPortal(0), Is.False);
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest]
        public IEnumerator PressAndReleaseQueuedTogetherStillMoveDuringTheirTicks()
        {
            using var keyboard = new TestKeyboard();
            yield return SceneManager.LoadSceneAsync("GateRelay");
            var game = Object.FindAnyObjectByType<PortalGame>();
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Screen == PortalScreen.Playing);

            var initial = game.PlayerPosition;
            var now = InputState.currentTime;
            keyboard.HoldAt(now + 0.08, Key.W);
            keyboard.HoldAt(now + 0.135);
            yield return WaitFor(() => InputState.currentTime > now + 0.19);
            var distance = game.PlayerPosition.z - initial.z;
            Assert.That(distance, Is.InRange(0.17f, 0.33f));
            var afterRelease = game.PlayerPosition;
            yield return WaitFor(() => InputState.currentTime > now + 0.25);
            Assert.That(game.PlayerPosition.z, Is.EqualTo(afterRelease.z).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator TwoVisibleOpeningsUseDifferentRenderTargets()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.Ignore("描画デバイスがないため実機側で検証する。");
            }

            yield return SceneManager.LoadSceneAsync("GateRelay");
            var game = Object.FindAnyObjectByType<PortalGame>();
            game.Manual = true;
            game.StartRun();
            for (var i = 0; i < PortalFlow.IntroTicks; i++)
            {
                game.Step(Vector2.zero);
            }

            game.AimAt(new Vector3(-1.15f, 1.28f, -3));
            game.Command(PortalGame.Action.Blue);
            game.Step(Vector2.zero);
            game.AimAt(new Vector3(1.15f, 1.28f, -3));
            game.Command(PortalGame.Action.Orange);
            game.Step(Vector2.zero);
            game.AimAt(new Vector3(0, 1.28f, -3));
            yield return null;
            yield return null;
            Assert.That(game.RenderRequests, Is.InRange(2, 4));
            Assert.That(game.DistinctRootImages, Is.True);
        }

        [UnityTest]
        public IEnumerator PlacementUsesTheQueuedAimAndRetainsTheOldOpeningOnRejection()
        {
            yield return SceneManager.LoadSceneAsync("GateRelay");
            var game = Object.FindAnyObjectByType<PortalGame>();
            game.Manual = true;
            game.StartRun();
            for (var i = 0; i < PortalFlow.IntroTicks; i++)
            {
                game.Step(Vector2.zero);
            }

            game.AimAt(new Vector3(0, 1.28f, -3));
            game.Command(PortalGame.Action.Blue);
            game.AimAt(new Vector3(0, 1.28f, 22));
            game.Command(PortalGame.Action.Orange);
            game.AimAt(new Vector3(4, 0.2f, 5));
            game.Step(Vector2.zero);
            var blue = game.Placement(0).Value;
            Assert.That(blue.Center.z, Is.EqualTo(-3).Within(0.005f));
            Assert.That(game.Placement(1).Value.Center.z, Is.EqualTo(22).Within(0.005f));

            game.Command(PortalGame.Action.Blue);
            game.Step(Vector2.zero);
            Assert.That(game.Placement(0).Value.Surface, Is.SameAs(blue.Surface));
            Assert.That(game.Placement(0).Value.Center, Is.EqualTo(blue.Center));
        }

        [UnityTest]
        public IEnumerator PortalImageShowsTheCorrectSideAndClipsObjectsBehindTheExit()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.Ignore("描画デバイスがないため実機側で検証する。");
            }

            yield return SceneManager.LoadSceneAsync("GateRelay");
            var game = Object.FindAnyObjectByType<PortalGame>();
            game.Manual = true;
            using var replay = new PortalWalkthrough(game).Run().GetEnumerator();
            while (replay.MoveNext() && replay.Current != "01-linked-apertures")
            {
            }

            var red = Marker(new Vector3(-1.15f, 1.36f, 18.5f), Color.red);
            var green = Marker(new Vector3(0.8f, 1.36f, 24.6f), Color.green);
            var texture = new Texture2D(640, 360, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                yield return null;
                yield return null;
                var linked = game.PortalImage(0);
                Assert.That(linked, Is.Not.Null);
                RenderTexture.active = linked;
                texture.Reinitialize(linked.width, linked.height);
                texture.ReadPixels(new Rect(0, 0, linked.width, linked.height), 0, 0);
                var colors = texture.GetPixels32();
                var redLeft = 0;
                var redRight = 0;
                var greenPixels = 0;
                for (var i = 0; i < colors.Length; i++)
                {
                    var color = colors[i];
                    if (color.r > 200 && color.g < 45 && color.b < 45)
                    {
                        if (i % linked.width < linked.width / 2)
                        {
                            redLeft++;
                        }
                        else
                        {
                            redRight++;
                        }
                    }

                    if (color.g > 200 && color.r < 45 && color.b < 45)
                    {
                        greenPixels++;
                    }
                }

                Assert.That(redRight, Is.GreaterThan(40));
                Assert.That(redLeft, Is.Zero);
                Assert.That(greenPixels, Is.Zero);
            }
            finally
            {
                RenderTexture.active = previous;
                Object.Destroy(texture);
                Object.Destroy(red.GetComponent<Renderer>().sharedMaterial);
                Object.Destroy(green.GetComponent<Renderer>().sharedMaterial);
                Object.Destroy(red);
                Object.Destroy(green);
            }
        }

        [UnityTest]
        public IEnumerator FailedPortalTargetCreationLeavesBothColoredOpeningsVisible()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.Ignore("描画デバイスがないため実機側で検証する。");
            }

            yield return SceneManager.LoadSceneAsync("GateRelay");
            var game = Object.FindAnyObjectByType<PortalGame>();
            game.Manual = true;
            using var replay = new PortalWalkthrough(game).Run().GetEnumerator();
            while (replay.MoveNext() && replay.Current != "01-linked-apertures")
            {
            }

            var settings = ScriptableObject.CreateInstance<PortalSettings>();
            try
            {
                using var views = new PortalViews(game.View, Shader.Find("Gate Relay/Portal Window"), settings, _ => false);
                var pair = new[] { game.Placement(0), game.Placement(1) };
                views.UpdatePortals(pair);
                LogAssert.Expect(LogType.Warning, "ポータル描画を閉じました: ポータルの描画先を作成できませんでした。");
                views.Render(pair);
                Assert.That(views.IsVisible(0) && views.IsVisible(1), Is.True);
                Assert.That(views.Image(0), Is.Null);
                Assert.That(views.Image(1), Is.Null);
                Assert.That(views.Requests, Is.Zero);
            }
            finally
            {
                Object.Destroy(settings);
            }
        }

        private static GameObject Marker(Vector3 position, Color color)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marker.transform.position = position;
            marker.transform.localScale = Vector3.one * 0.65f;
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.SetColor("_BaseColor", color);
            marker.GetComponent<Renderer>().sharedMaterial = material;
            return marker;
        }

        private static IEnumerator ClickTitleButton()
        {
            VisualElement root = null;
            Object.FindAnyObjectByType<PanelRenderer>().RegisterUIReloadCallback((_, elements, _) => root = elements);
            yield return WaitFor(() => root != null);
            Assert.That(root, Is.Not.Null);

            var button = root.Q<Button>("return-to-title");
            Assert.That(button.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            var point = button.worldBound.center;
            using (var down = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, mousePosition = point, button = 0 }))
            {
                down.target = button;
                button.SendEvent(down);
            }

            using (var up = PointerUpEvent.GetPooled(new Event { type = EventType.MouseUp, mousePosition = point, button = 0 }))
            {
                up.target = button;
                button.SendEvent(up);
            }
        }

        private static IEnumerator WaitFor(System.Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 2;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
        }
    }
}
