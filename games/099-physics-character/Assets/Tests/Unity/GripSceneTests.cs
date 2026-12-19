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
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    /// <summary>実シーンでの通し：操縦役・実入力・保存往復・掴み Joint。</summary>
    public sealed class GripSceneTests
    {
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
                    "\n",
                    Texts.ResultLines(
                        game.Flow.Session.ElapsedTicks,
                        game.Flow.BestTicks,
                        game.Flow.Clears))));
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
        public IEnumerator GripCreatesAndReleasesJoint()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            var target = GameObject.Find("Box").GetComponent<GripTarget>();
            Assert.That(target, Is.Not.Null, "掴める対象がある");
            // 手を対象の近くへ寄せてから掴む。
            var hand = GameObject.Find("LeftHand").GetComponent<Rigidbody>();
            hand.position = target.transform.position + Vector3.up * 0.3f;
            Assert.That(game.TryGrip(Hand.Left, target), Is.True);
            Assert.That(game.HasJoint(Hand.Left), Is.True, "Joint が結ばれる");
            game.ReleaseHand(Hand.Left);
            yield return null;
            Assert.That(game.HasJoint(Hand.Left), Is.False, "離すと Joint 解放");
        }

        [UnityTest]
        public IEnumerator DestroyedTargetReleasesJoint()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            var target = GameObject.Find("Grip 0-1").GetComponent<GripTarget>();
            var hand = GameObject.Find("LeftHand").GetComponent<Rigidbody>();
            hand.position = target.transform.position + Vector3.up * 0.3f;
            Assert.That(game.TryGrip(Hand.Left, target), Is.True);
            Object.Destroy(target.gameObject);

            yield return WaitFor(() => !game.HasJoint(Hand.Left));
            Assert.That(game.HasJoint(Hand.Left), Is.False);
            Assert.That(game.Flow.Session.StateOf(Hand.Left), Is.EqualTo(GripState.Free));
        }

        [UnityTest]
        public IEnumerator RunawayBodyReturnsToCheckpoint()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            Tap(game, FlowKey.Confirm);
            var body = GameObject.Find("Body").GetComponent<Rigidbody>();
            body.position = Vector3.down * 100f;

            yield return WaitFor(() => game.Flow.Session.Resets == 1);
            Assert.That(game.Flow.Session.Resets, Is.EqualTo(1));
            Assert.That(Vector3.Distance(body.position, new Vector3(-6, 2, 0)), Is.LessThan(0.3f));
        }

        [UnityTest]
        public IEnumerator FixedWallGripLiftsTheBody()
        {
            yield return Load();
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            Tap(game, FlowKey.Confirm);
            var body = GameObject.Find("Body").GetComponent<Rigidbody>();
            var hand = GameObject.Find("LeftHand").GetComponent<Rigidbody>();
            var grip = GameObject.Find("Grip 1-1").GetComponent<GripTarget>();
            body.position = new Vector3(20.3f, 1.05f, 0);
            hand.position = grip.transform.position + Vector3.back * 0.3f;
            Assert.That(game.TryGrip(Hand.Left, grip), Is.True);
            game.Manual = false;
            game.OnApplicationFocus(true);

            yield return WaitFor(() => body.position.y >= 2.4f || !game.HasJoint(Hand.Left));
            Assert.That(game.HasJoint(Hand.Left), Is.True,
                $"画面 {game.Flow.Screen}、胴体 {body.position}、手 {hand.position}");
            Assert.That(body.position.y, Is.GreaterThanOrEqualTo(2.4f),
                $"画面 {game.Flow.Screen}、手 {hand.position}");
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
        public IEnumerator PausePreservesBodyPositionDuringClimb()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = BeginLiveRun();
            var body = Body("Body");
            body.position = new Vector3(20.4f, 3.5f, 0f);
            Attach(game, Hand.Left, "Grip 2-1");
            yield return null;
            yield return null;
            yield return keyboard.Tap(Key.Escape);
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
            var position = body.position;
            var velocity = body.linearVelocity;
            var elapsed = game.Flow.Session.ElapsedTicks;

            yield return new WaitForSecondsRealtime(0.2f);

            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Vector3.Distance(body.position, position), Is.LessThan(0.001f));
            Assert.That(body.linearVelocity, Is.EqualTo(velocity));
            Assert.That(game.Flow.Session.ElapsedTicks, Is.EqualTo(elapsed));
            Assert.That(game.HasJoint(Hand.Left), Is.True);
            yield return SceneManager.LoadSceneAsync("GripClimber");
            Assert.That(Time.timeScale, Is.EqualTo(1f));
        }

        [UnityTest]
        public IEnumerator PausePreservesCarriedBoxAndReconcilesReleasedButton()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = BeginLiveRun();
                var box = Body("Box");
                Body("Body").position = new Vector3(-4f, 1f, 0);
                box.position = new Vector3(-3f, 1.6f, 0);
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left)
                    .WithButton(MouseButton.Right));
                yield return null;
                Attach(game, Hand.Left, "Box");
                Attach(game, Hand.Right, "Box");
                yield return keyboard.Tap(Key.Escape);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Paused);
                var position = box.position;
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));

                yield return new WaitForSecondsRealtime(0.2f);

                Assert.That(Vector3.Distance(box.position, position), Is.LessThan(0.001f));
                Assert.That(game.HasJoint(Hand.Left), Is.True);
                Assert.That(game.HasJoint(Hand.Right), Is.True);
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));
                Assert.That(game.HasJoint(Hand.Left), Is.False);
                Assert.That(game.HasJoint(Hand.Right), Is.True);
                Assert.That(Time.timeScale, Is.EqualTo(1f));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest]
        public IEnumerator FocusLossDoesNotDropClimber()
        {
            yield return Load();
            var game = BeginLiveRun();
            var body = Body("Body");
            body.position = new Vector3(20.4f, 3.5f, 0f);
            Attach(game, Hand.Left, "Grip 2-1");
            var position = body.position;
            game.OnApplicationFocus(false);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(Vector3.Distance(body.position, position), Is.LessThan(0.001f));
            Assert.That(game.HasJoint(Hand.Left), Is.True);
            game.OnApplicationFocus(true);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [UnityTest]
        public IEnumerator JumpCannotRepeatUntilLanding()
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            BeginLiveRun();
            var body = Body("Body");
            yield return null;
            yield return null;
            yield return WaitFor(() => body.position.y < 1.01f && Mathf.Abs(body.linearVelocity.y) < 0.1f);
            yield return keyboard.Tap(Key.Space);
            yield return WaitFor(() => body.linearVelocity.y > 1f);
            Assert.That(body.linearVelocity.y, Is.GreaterThan(1f));
            for (var i = 0; i < 4; i++)
            {
                yield return keyboard.Tap(Key.Space);
                yield return new WaitForFixedUpdate();
                Assert.That(body.position.y, Is.LessThan(1.24f));
                Assert.That(body.linearVelocity.y, Is.LessThan(2.1f));
            }

            yield return WaitFor(() => body.position.y < 1.01f && Mathf.Abs(body.linearVelocity.y) < 0.1f);
            yield return keyboard.Tap(Key.Space);
            yield return WaitFor(() => body.linearVelocity.y > 1f);
            Assert.That(body.linearVelocity.y, Is.GreaterThan(1f));
        }

        [UnityTest]
        public IEnumerator GoalRequiresLandingOnTopAndRecordsOnce()
        {
            yield return Load();
            var game = BeginLiveRun();
            game.Flow.ObserveSwitch(true);
            game.Flow.ObserveSection(0);
            game.Flow.ObserveSection(1);
            var body = Body("Body");
            body.position = new Vector3(26f, 9.3f, 4.25f);
            yield return new WaitForFixedUpdate();
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "側面では達成しない");

            body.position = new Vector3(26f, 10.05f, 0f);
            body.linearVelocity = Vector3.zero;
            yield return new WaitForFixedUpdate();
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play), "5 cm の空中では達成しない");
            yield return WaitFor(() => game.Flow.Screen == FlowScreen.Result);
            Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result));
            yield return new WaitForFixedUpdate();
            Assert.That(game.Flow.Clears, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator FallingBoxReleasesOnlyItsOwnGripAndDoesNotLaunchTheHand()
        {
            yield return Load();
            var game = BeginLiveRun();
            var body = Body("Body");
            var box = Body("Box");
            var spawn = box.position;
            var wallTarget = GameObject.Find("Grip 0-1").GetComponent<GripTarget>();
            // 箱の落下時にも別の固定取っ手を掴める境界状態を作る。
            wallTarget.transform.position = new Vector3(18f, -9.1f, 0f);
            body.position = new Vector3(18f, -9.1f, 0f);
            box.position = new Vector3(18f, -10.2f, 0f);
            Attach(game, Hand.Left, "Box");
            Attach(game, Hand.Right, "Grip 0-1");

            yield return WaitFor(() => Vector3.Distance(box.position, spawn) < 0.1f);

            Assert.That(game.HasJoint(Hand.Left), Is.False);
            Assert.That(game.HasJoint(Hand.Right), Is.True);
            Assert.That(Vector3.Distance(box.position, spawn), Is.LessThan(0.1f));
            Assert.That(Body("LeftHand").linearVelocity.magnitude, Is.LessThan(10f));
        }

        [UnityTest]
        public IEnumerator CheckpointRequiresHeldMovementKeysToBeReleased(
            [Values(false, true)] bool automatic)
        {
            using var keyboard = new TestKeyboard();
            yield return Load();
            var game = BeginLiveRun();
            var body = Body("Body");
            yield return null;
            yield return null;
            keyboard.Hold(Key.W, Key.D);
            yield return WaitFor(() => body.position.x > -5.8f);
            Assert.That(body.position.x, Is.GreaterThan(-5.8f));
            if (automatic)
            {
                body.position = Vector3.down * 100f;
            }
            else
            {
                keyboard.Hold(Key.W, Key.D, Key.R);
            }

            yield return WaitFor(() => body.position.x <= -5.99f);
            Assert.That(automatic ? game.Flow.Session.Resets : 0, Is.EqualTo(automatic ? 1 : 0));
            keyboard.Hold(Key.W, Key.D);
            yield return new WaitForSecondsRealtime(0.35f);
            Assert.That(body.position.x, Is.EqualTo(-6f).Within(0.05f));
            Assert.That(body.position.z, Is.EqualTo(0f).Within(0.05f));

            keyboard.Hold(Key.D);
            yield return null;
            yield return null;
            keyboard.Hold(Key.W, Key.D);
            yield return WaitFor(() => body.position.x > -5.8f);
            Assert.That(body.position.x, Is.GreaterThan(-5.8f));
            Assert.That(body.position.z, Is.EqualTo(0f).Within(0.05f), "D は離すまで無効");
        }

        [UnityTest]
        public IEnumerator KeyboardAndMouseCompleteThePhysicalCourse()
        {
            using var keyboard = new TestKeyboard();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return Load();
                var game = Find();
                var store = new MemorySaveStore();
                game.ReinitializeForCaptureOrTests(store);
                game.Flow.Start(InputState.currentTime);
                game.Manual = false;
                game.OnApplicationFocus(true);
                yield return null;
                yield return null;
                yield return keyboard.Tap(Key.Enter);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Play);
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Play));

                SendMouse(mouse, left: true, right: true);
                keyboard.Hold(Key.W);
                yield return WaitFor(() => game.Flow.Session.DoorOpen);
                Assert.That(game.Flow.Session.DoorOpen, Is.True,
                    $"箱 {Body("Box").position}、胴体 {Body("Body").position}、" +
                    $"左 {game.Flow.Session.TargetOf(Hand.Left)}、右 {game.Flow.Session.TargetOf(Hand.Right)}、" +
                    $"W {Keyboard.current.wKey.isPressed}、画面 {game.Flow.Screen}");
                SendMouse(mouse);
                var body = Body("Body");
                keyboard.Hold(Key.D);
                yield return WaitFor(() => body.position.z <= -1.9f);
                Assert.That(body.position.z, Is.LessThanOrEqualTo(-1.9f));
                keyboard.Hold(Key.W);
                yield return WaitFor(() => body.position.x >= 17.8f);
                keyboard.Hold(Key.A);
                yield return WaitFor(() => body.position.z >= -0.9f);
                keyboard.Hold(Key.W);
                yield return WaitFor(() => body.position.x >= 19.8f);
                Assert.That(game.Flow.Session.Section, Is.EqualTo(1));

                SendMouse(mouse, left: true);
                yield return WaitFor(() => body.position.x >= 20.5f || game.HasJoint(Hand.Left));
                keyboard.Hold();
                yield return WaitFor(() => game.Flow.Session.TargetOf(Hand.Left) >= 10);
                Assert.That(game.Flow.Session.TargetOf(Hand.Left), Is.GreaterThanOrEqualTo(10),
                    $"胴体 {Body("Body").position}、手 {Body("LeftHand").position}");
                SendMouse(mouse, left: true, pitchDelta: 500f);
                var holding = Hand.Left;
                for (var row = 1; row < 8; row++)
                {
                    var hand = holding == Hand.Left ? Hand.Right : Hand.Left;
                    SendMouse(mouse, left: true, right: true);
                    var minimumTarget = 10 + (row * 3);
                    yield return WaitFor(() => game.Flow.Session.TargetOf(hand) >= minimumTarget);
                    Assert.That(game.Flow.Session.TargetOf(hand), Is.GreaterThanOrEqualTo(minimumTarget),
                        $"段 {row}、胴体 {body.position}、手 {Body(hand == Hand.Left ? "LeftHand" : "RightHand").position}");
                    holding = hand;
                    SendMouse(mouse, left: holding == Hand.Left, right: holding == Hand.Right);
                    var height = 1.35f + (row * 1.3f);
                    yield return WaitFor(() => body.position.y >= height);
                    Assert.That(body.position.y, Is.GreaterThanOrEqualTo(height), $"段 {row}");
                    // 次の押下を別の Input System 更新に送る。
                    yield return null;
                }

                keyboard.Hold(Key.W);
                yield return WaitFor(() => game.Flow.Session.Section >= 2);
                Assert.That(game.Flow.Session.Section, Is.EqualTo(2), $"乗り移り {body.position}");
                SendMouse(mouse);
                yield return WaitFor(() => game.Flow.Screen == FlowScreen.Result);
                keyboard.Hold();
                Assert.That(game.Flow.Screen, Is.EqualTo(FlowScreen.Result), $"ゴール {body.position}");
                var record = new GripFlow(game.Settings.Rules, game.Settings.Flow, store);
                Assert.That(record.Clears, Is.EqualTo(1));
                Assert.That(record.BestTicks, Is.GreaterThan(0));
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        private static void SendMouse(Mouse mouse, bool left = false, bool right = false, float pitchDelta = 0f)
        {
            var state = new MouseState { delta = new Vector2(0f, pitchDelta) };
            if (left)
            {
                state = state.WithButton(MouseButton.Left);
            }

            if (right)
            {
                state = state.WithButton(MouseButton.Right);
            }

            InputSystem.QueueStateEvent(mouse, state);
        }

        private static GripGame BeginLiveRun()
        {
            var game = Find();
            game.ReinitializeForCaptureOrTests(new MemorySaveStore());
            game.Flow.Start(InputState.currentTime);
            Tap(game, FlowKey.Confirm);
            game.Manual = false;
            game.OnApplicationFocus(true);
            return game;
        }

        private static Rigidbody Body(string name) => GameObject.Find(name).GetComponent<Rigidbody>();

        private static void Attach(GripGame game, Hand hand, string objectName)
        {
            var target = GameObject.Find(objectName).GetComponent<GripTarget>();
            var position = target.TryGetComponent<Rigidbody>(out var rigidbody)
                ? rigidbody.position
                : target.transform.position;
            var handBody = Body(hand == Hand.Left ? "LeftHand" : "RightHand");
            handBody.position = position + Vector3.forward * (hand == Hand.Left ? 0.65f : -0.65f);
            Physics.SyncTransforms();
            Assert.That(game.TryGrip(hand, target), Is.True);
        }

        private static void Tap(GripGame game, FlowKey key)
        {
            var flow = game.Flow;
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        private static IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("GripClimber");
            var game = Object.FindAnyObjectByType<GripGame>();
            Assert.That(game, Is.Not.Null, "GripClimber シーン（GripSceneBuilder で生成）");
            yield return WaitFor(() => game.Hud != null);
            Assert.That(game.Hud, Is.Not.Null, "HUD がつながる");
        }

        private static GripGame Find(bool manual = true)
        {
            var game = Object.FindAnyObjectByType<GripGame>();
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
