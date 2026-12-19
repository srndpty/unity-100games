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
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの通し：操縦役・実入力・保存往復・属性反映。</summary>
    public sealed class ShrineSceneTests
    {
        [UnityTest]
        public IEnumerator ReturningToTitleRestoresInitialScene()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;

            var player = GameObject.Find("Player").GetComponent<Rigidbody>();
            var box = GameObject.Find("MetalBox").GetComponent<Rigidbody>();
            var door = GameObject.Find("AltarDoor").GetComponent<Collider>();
            var bridge = GameObject.Find("WoodBridge");
            var camera = Camera.main.transform;
            var playerStart = player.position;
            var boxStart = box.position;
            var cameraStart = camera.position;
            var doorStart = door.transform.position;
            var initialHash = game.Flow.Session.World.Hash();

            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            player.position += Vector3.right * 2f;
            box.position += Vector3.right;
            game.Flow.SelectEffect(Effect.Electric);
            game.Flow.ApplyEffect(Shrine.MetalBox);
            game.Flow.ApplyEffect(Shrine.Contact);
            game.Flow.SelectEffect(Effect.Fire);
            game.Flow.ApplyEffect(Shrine.Bridge);
            for (var tick = 0; tick < game.Flow.Config.BurnTicks; tick++)
            {
                game.Flow.Session.World.Advance();
            }
            yield return WaitFor(() => !bridge.activeSelf && !door.enabled);
            Assert.That(Vector3.Distance(camera.position, cameraStart), Is.GreaterThan(0.5f));

            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
            yield return keyboard.Tap(Key.UpArrow);
            yield return WaitFor(() => game.Flow.Cursor == 2);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Title);
            Assert.That(game.Flow.Session.World.Hash(), Is.EqualTo(initialHash));
            Assert.That(bridge.activeSelf && door.enabled, Is.True);
            Assert.That(Vector3.Distance(door.transform.position, doorStart), Is.LessThan(0.01f));
            Assert.That(Vector3.Distance(player.position, playerStart), Is.LessThan(0.01f));
            Assert.That(Vector3.Distance(box.position, boxStart), Is.LessThan(0.01f));
            Assert.That(Vector3.Distance(camera.position, cameraStart), Is.LessThan(0.01f));

            yield return keyboard.Tap(Key.DownArrow);
            yield return WaitFor(() => game.Flow.Cursor == 1);
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.HowTo);
            Assert.That(game.Flow.Session.World.Hash(), Is.EqualTo(initialHash));
            Assert.That(Vector3.Distance(camera.position, cameraStart), Is.LessThan(0.01f));
        }

        [UnityTest]
        public IEnumerator EmptyWindCastDoesNotChangeMaterials()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Target, Is.EqualTo(-1));
            var world = game.Flow.Session.World.Hash();
            yield return keyboard.Tap(Key.Digit3);
            yield return keyboard.Tap(Key.E);
            yield return WaitFor(() => game.ActiveEffects > 0);
            Assert.That(game.ActiveEffects, Is.GreaterThan(0));
            Assert.That(game.Flow.LastEffectFeedback, Is.EqualTo("風を放った"));
            Assert.That(game.Flow.Session.World.Hash(), Is.EqualTo(world));
        }

        [UnityTest]
        public IEnumerator JumpFromGroundAndIgnoreASecondPressInMidair()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            var player = GameObject.Find("Player").GetComponent<Rigidbody>();
            yield return WaitFor(() => player.position.y < 1.02f && Mathf.Abs(player.linearVelocity.y) < 0.1f);
            Assert.That(player.position.y, Is.EqualTo(1f).Within(0.02f));
            Assert.That(player.GetComponentInChildren<Animator>().GetCurrentAnimatorStateInfo(0)
                .IsName("Base Layer.Idle"), Is.True, "開始直後は接地した待機姿勢");
            yield return keyboard.Tap(Key.Space);
            yield return WaitFor(() => player.position.y > 1.15f);
            Assert.That(player.position.y, Is.GreaterThan(1.15f));
            var firstJumpSpeed = player.linearVelocity.y;
            yield return keyboard.Tap(Key.Space);
            yield return new WaitForFixedUpdate();
            Assert.That(player.linearVelocity.y, Is.LessThan(firstJumpSpeed));
        }

        [UnityTest]
        public IEnumerator AimRejectsBlockedDistantAndInactiveTargets()
        {
            yield return Load();
            var game = Find();
            var box = GameObject.Find("MetalBox");
            var player = GameObject.Find("Player").GetComponent<Rigidbody>();
            var source = new Vector3(-7f, 1f, 3f);
            player.position = source;
            Physics.SyncTransforms();
            var ray = new Ray(source, box.transform.position - source);
            Assert.That(game.FindAimedSurface(ray), Is.EqualTo(box.GetComponent<Collider>()));

            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.position = new Vector3(-5.7f, 1f, 3f);
            Physics.SyncTransforms();
            Assert.That(game.FindAimedSurface(ray), Is.Null);
            Object.Destroy(wall);
            yield return null;
            player.position = new Vector3(-14f, 1f, 3f);
            Physics.SyncTransforms();
            Assert.That(game.FindAimedSurface(ray), Is.Null);
            player.position = source;
            box.SetActive(false);
            Physics.SyncTransforms();
            Assert.That(game.FindAimedSurface(ray), Is.Null);
        }

        [UnityTest]
        public IEnumerator CastEffectsAreConsumedOnceAndClearedWithRun()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            game.Flow.SelectEffect(Effect.Fire);
            game.Flow.ApplyEffect(Shrine.Bridge);
            game.Render();
            var emitted = game.ActiveEffects;
            Assert.That(emitted, Is.GreaterThan(0));
            game.Render();
            Assert.That(game.ActiveEffects, Is.EqualTo(emitted));
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Assert.That(game.ActiveEffects, Is.Zero);
        }

        [UnityTest]
        public IEnumerator PilotCompletesInTheRealScene()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            var pilot = new Pilot(game.Flow);
            var guard = 0;
            while (!pilot.Done)
            {
                Assert.That(++guard, Is.LessThan(600), "操縦が長すぎる");
                pilot.Step();
            }

            game.Render();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result));
            var panel = Object.FindAnyObjectByType<PanelRenderer>();
            VisualElement hud = null;
            panel.RegisterUIReloadCallback((_, element, _) => hud = element);
            yield return WaitFor(() => hud != null);
            Assert.That(hud, Is.Not.Null);
            Assert.That(
                hud.Q<Label>("body").text,
                Is.EqualTo(string.Join(
                    "\n", Texts.ResultLines(game.Flow.Clears, game.Flow.Solutions))));
        }

        [UnityTest]
        public IEnumerator RealKeyboardInput()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find(manual: false);
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "Enter で開始");
        }

        [UnityTest]
        public IEnumerator RecordSurvivesReload()
        {
            yield return Load();
            var store = new MemorySaveStore();
            var game = Find();
            game.ReinitializeForCaptureOrTests(store);
            var pilot = new Pilot(game.Flow);
            for (var i = 0; i < 600 && !pilot.Done; i++)
            {
                pilot.Step();
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(store.Content, Is.Not.Null, "クリア後に記録が保存される");
            game.ReinitializeForCaptureOrTests(store);
            Assert.That(game.Flow.Clears, Is.EqualTo(1), "クリア回数が読み戻る");
        }

        [UnityTest]
        public IEnumerator AudioResetReplacesGeneratedTone()
        {
            yield return Load();
            var game = Find();
            var previous = game.Tone;
            game.OnAudioConfigurationChanged(true);
            yield return WaitFor(() => game.Tone != previous);
            yield return null;
            Assert.That(previous == null, Is.True);
            Assert.That(game.Tone, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator FallingRequiresHeldMovementToBeReleased()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);

            var player = GameObject.Find("Player").GetComponent<Rigidbody>();
            keyboard.Hold(Key.W);
            yield return WaitFor(() => player.position.x > -7.8f);
            Assert.That(player.position.x, Is.GreaterThan(-7.8f));
            player.position = new Vector3(0, -4f, 0);
            yield return WaitFor(() => player.position.x <= -7.99f);
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.That(player.position.x, Is.EqualTo(-8f).Within(0.03f));
            keyboard.Hold();
            yield return null;
            yield return null;
            keyboard.Hold(Key.W);
            yield return WaitFor(() => player.position.x > -7.8f);
            Assert.That(player.position.x, Is.GreaterThan(-7.8f));
        }

        [UnityTest]
        public IEnumerator BurningChangesVisualAndBurnedOutHides()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            game.Flow.SelectEffect(Effect.Fire);
            game.Flow.ApplyEffect(Shrine.Torch);
            game.Render();
            var torch = GameObject.Find("Torch");
            Assert.That(torch, Is.Not.Null);
            var properties = new MaterialPropertyBlock();
            torch.GetComponent<MeshRenderer>().GetPropertyBlock(properties);
            var color = properties.GetColor("_BaseColor");
            Assert.That(color.r, Is.GreaterThan(0.9f), "燃焼で赤くなる");
            for (var i = 0; i < game.Settings.Rules.BurnTicks; i++)
            {
                game.Flow.StepOneTick();
            }
            game.Render();
            Assert.That(torch.activeInHierarchy, Is.False, "燃え尽きると描画と衝突が消える");
            yield return null;
        }

        [UnityTest]
        public IEnumerator KeyboardCompletesBothPhysicalRoutes([Values(0, 1, 2)] int scenario)
        {
            var plankRoute = scenario != 0;
            var burnBridge = scenario == 1;
            using var keyboard = new TestKeyboard();
            yield return Load();
            var store = new MemorySaveStore();
            var game = Find();
            game.ReinitializeForCaptureOrTests(store);
            game.Flow.Start(InputState.currentTime);
            game.Manual = false;
            game.OnApplicationFocus(true);
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Enter);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));

            var player = GameObject.Find("Player").GetComponent<Rigidbody>();
            keyboard.Hold(Key.W);
            yield return WaitFor(() => player.position.x > -4.5f);
            keyboard.Hold();
            yield return WaitFor(() => player.linearVelocity.magnitude < 0.2f);
            if (burnBridge)
            {
                yield return UseEffect(keyboard, game, Shrine.Bridge, Key.Digit1);
                yield return WaitFor(() => game.Flow.Session.World.Get(Shrine.Bridge).Gone);
                Assert.That(game.Flow.Session.World.Get(Shrine.Bridge).Gone, Is.True);
            }
            yield return UseEffect(keyboard, game, plankRoute ? Shrine.Channel : Shrine.MetalBox, Key.Digit4);
            Assert.That(game.Flow.Session.SourcePowered, Is.True);
            Assert.That(game.Flow.Session.DoorPowered, Is.False);
            yield return UseEffect(keyboard, game, Shrine.Plank, Key.Digit2);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "歩いて祭壇に着くまで継続");

            if (plankRoute)
            {
                keyboard.Hold(Key.D);
                yield return WaitFor(() => player.position.z < -2.8f);
                keyboard.Hold();
                yield return WaitFor(() => player.linearVelocity.magnitude < 0.2f);
                Assert.That(player.position.z, Is.EqualTo(-4f).Within(0.6f));
            }
            keyboard.Hold(Key.W);
            yield return WaitFor(() => player.position.x > 6f);
            keyboard.Hold();
            Assert.That(player.position.x, Is.GreaterThan(6f));
            if (plankRoute)
            {
                keyboard.Hold(Key.A);
                yield return WaitFor(() => player.position.z > -1.0f);
                keyboard.Hold();
            }

            yield return UseEffect(keyboard, game, Shrine.Contact, Key.Digit4);
            if (!plankRoute)
            {
                yield return UseEffect(keyboard, game, Shrine.Bridge, Key.Digit1);
                yield return WaitFor(() => game.Flow.Session.World.Get(Shrine.Bridge).Gone);
                Assert.That(game.Flow.Session.World.Get(Shrine.Bridge).Gone, Is.True);
            }
            Assert.That(game.Flow.Session.AltarReady, Is.True);
            keyboard.Hold(Key.W);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Result);
            keyboard.Hold();
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result), $"胴体 {player.position}");
            Assert.That(SaveCodec.TryDecode(store.Content, game.Settings.Rules,
                out var clears, out var routes, out _), Is.True);
            Assert.That(clears, Is.EqualTo(1));
            Assert.That(routes, Is.EqualTo(plankRoute ? 2 : 1));
            Assert.That(game.Flow.Route, Is.EqualTo(plankRoute ? CrossingRoute.FloatingPlank : CrossingRoute.Bridge));
            var panel = Object.FindAnyObjectByType<PanelRenderer>();
            VisualElement root = null;
            panel.RegisterUIReloadCallback((_, element, _) => root = element);
            yield return WaitFor(() => root != null);
            Assert.That(root.Q<Label>("body").text, Does.Contain(plankRoute ? "今回の経路　浮いた板" : "今回の経路　木の橋"));
        }

        private static IEnumerator UseEffect(TestKeyboard keyboard, ShrineGame game, int target, Key tool)
        {
            for (var i = 0; i < 8 && game.Target != target; i++)
            {
                yield return keyboard.Tap(Key.Tab);
            }
            Assert.That(game.Target, Is.EqualTo(target));
            yield return keyboard.Tap(tool);
            var pressTime = InputState.currentTime;
            yield return keyboard.Tap(Key.E);
            yield return WaitFor(() => game.Flow.TimeOf(game.Flow.Tick) > pressTime);
            Assert.That(game.Flow.TimeOf(game.Flow.Tick), Is.GreaterThan(pressTime));
        }

        private static void Tap(ShrineGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("ElementShrine");
            var game = Object.FindAnyObjectByType<ShrineGame>();
            Assert.That(game, Is.Not.Null, "ElementShrine シーン（ShrineSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static ShrineGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<ShrineGame>();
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
