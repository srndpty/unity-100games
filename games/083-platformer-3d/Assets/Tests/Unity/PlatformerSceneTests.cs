using System.Collections;
using Game.App;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Unity.Tests
{
    public sealed class PlatformerSceneTests
    {
        [UnityTest]
        public IEnumerator PickUpGrazingCollectibleBetweenTickEndpoints()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            var item = GameObject.Find("Beacon 01");
            game.Toggle(0);
            game.Advance(1.0 / 60, 1f / 60f);
            var before = game.Motor.transform.position + Vector3.up * 0.7f;
            item.transform.position = before + new Vector3(0.7995f, 0, 5f / 120f);

            game.Flow.Enqueue(0.02, PlatformerKey.Forward, true);
            game.Advance(2.0 / 60, 1f / 60f);

            var after = game.Motor.transform.position + Vector3.up * 0.7f;
            Assert.That(Vector3.Distance(before, item.transform.position), Is.GreaterThan(0.8f));
            Assert.That(Vector3.Distance(after, item.transform.position), Is.GreaterThan(0.8f));
            Assert.That(game.Flow.Round.Collected, Is.EqualTo(1));
            Assert.That(item.activeSelf, Is.False);
        }

        [UnityTest]
        public IEnumerator LeavingTheLedgeRejectsJumpAndLowCeilingBlocksStep()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var motor = Object.FindAnyObjectByType<PlatformerGame>().Motor;
            var settings = ScriptableObject.CreateInstance<PlatformerSettings>();
            var ceiling = new GameObject("Low ceiling").AddComponent<BoxCollider>();
            ceiling.transform.position = new Vector3(-3f, 1.69f, -2.1f);
            ceiling.size = new Vector3(1.7f, 0.1f, 1.4f);
            Physics.SyncTransforms();
            try
            {
                motor.ResetAt(new Vector3(-3f, 0.03f, -2.7f));
                for (var tick = 0; tick < 20; tick++)
                {
                    motor.Move(Vector3.forward, false, settings, 1f / 60f);
                }

                Assert.That(motor.transform.position.z, Is.LessThan(-2.1f));
                Assert.That(motor.transform.position.y, Is.InRange(-0.05f, 0.09f));

                motor.ResetAt(new Vector3(0f, 0.03f, -4.8f));
                for (var tick = 0; tick < 8; tick++)
                {
                    motor.Move(Vector3.back, false, settings, 1f / 60f);
                }

                Assert.That(motor.transform.position.z, Is.LessThan(-5.1f));
                Assert.That(motor.Grounded, Is.False);
                var beforeJump = motor.transform.position.y;
                motor.Move(Vector3.back, true, settings, 1f / 60f);
                Assert.That(motor.transform.position.y, Is.LessThanOrEqualTo(beforeJump));
            }
            finally
            {
                Object.Destroy(settings);
                Object.Destroy(ceiling.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator HeldKeyboardMovesThroughRespawnAndResume()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            using var keyboard = new TestKeyboard();
            yield return keyboard.Tap(Key.Enter);
            keyboard.Hold(Key.W, Key.Space);
            yield return null;
            game.Motor.ResetAt(new Vector3(0f, -7f, 0f));
            var deadline = Time.realtimeSinceStartup + 2f;
            while ((game.Flow.Round.Falls == 0 || game.Motor.transform.position.z <= game.Spawn.z + 0.2f)
                && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(game.Flow.Round.Falls, Is.EqualTo(1));
            Assert.That(game.Motor.transform.position.z, Is.GreaterThan(game.Spawn.z + 0.2f));
            keyboard.Hold(Key.W, Key.Space, Key.Escape);
            yield return null;
            Assert.That(game.Flow.Screen, Is.EqualTo(PlatformerScreen.Paused));
            keyboard.Hold(Key.W, Key.Space, Key.Enter);
            yield return null;
            Assert.That(game.Flow.Screen, Is.EqualTo(PlatformerScreen.Playing));
            var start = game.Motor.transform.position;
            deadline = Time.realtimeSinceStartup + 2f;
            while (game.Motor.transform.position.z <= start.z + 0.2f && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(game.Motor.transform.position.z, Is.GreaterThan(start.z + 0.2f));
            Assert.That(game.Motor.transform.position.y, Is.LessThan(0.15f));
        }

        [UnityTest]
        public IEnumerator TurningWhileMovingIsIndependentOfFrameRate()
        {
            Vector3? reference = null;
            foreach (var fps in new[] { 20, 60, 120 })
            {
                yield return SceneManager.LoadSceneAsync("WindTerrace");
                var game = Object.FindAnyObjectByType<PlatformerGame>();
                game.Toggle(0);
                game.Flow.Enqueue(0, PlatformerKey.Forward, true);
                game.Flow.EnqueueLook(0.077, 180f, 0f);
                game.Flow.EnqueueLook(0.179, 170f, 0f);
                game.Flow.EnqueueLook(0.267, 90f / 0.17f - 350f, 0f);
                for (var frame = 1; frame <= fps / 2; frame++)
                {
                    game.Advance(frame / (double)fps, 1f / fps);
                }

                var position = game.Motor.transform.position;
                Assert.That(position.x, Is.GreaterThan(0.5f));
                Assert.That(Vector3.Dot(game.OrbitCamera.transform.right, Vector3.back), Is.GreaterThan(0.99f));
                if (reference.HasValue)
                {
                    Assert.That(Vector3.Distance(position, reference.Value), Is.LessThan(0.01f), $"FPS {fps}");
                }

                reference = position;
            }
        }

        [UnityTest]
        public IEnumerator CameraAvoidsInitialOverlapAndBrokenSceneIsRejected()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            Assert.DoesNotThrow(game.ValidateScene);
            var overhang = new GameObject("Camera overhang") { layer = 8 };
            overhang.transform.position = game.Spawn + Vector3.up * 1.35f;
            overhang.AddComponent<BoxCollider>().size = new Vector3(1f, 0.1f, 1f);
            Physics.SyncTransforms();
            game.Advance(0, 0.1f);
            Assert.That(game.CameraIsClear, Is.True);
            Object.Destroy(overhang);

            var beacon = GameObject.Find("Beacon 01");
            Assert.That(beacon, Is.Not.Null);
            Object.Destroy(beacon);
            yield return null;
            Assert.Throws<System.InvalidOperationException>(game.ValidateScene);
        }

        [UnityTest]
        public IEnumerator ReleasingRunBrakesAndBlendsIntoIdle()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            var animator = game.Motor.GetComponentInChildren<Animator>();
            var idle = Animator.StringToHash("Base Layer.Idle");
            var run = Animator.StringToHash("Base Layer.Run");
            game.Toggle(0);
            game.Flow.Enqueue(0, PlatformerKey.Forward, true);
            game.Advance(0.1, 0.1f);
            game.Advance(0.2, 0.1f);
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).fullPathHash, Is.EqualTo(run));
            var before = game.Motor.transform.position;
            game.Flow.Enqueue(0.201, PlatformerKey.Forward, false);
            game.Advance(0.22, 0.02f);
            Assert.That(game.Motor.transform.position.z - before.z, Is.InRange(0.01f, 0.08f));
            game.Advance(0.34, 0.12f);
            Assert.That(animator.IsInTransition(0), Is.True);
            Assert.That(animator.GetNextAnimatorStateInfo(0).fullPathHash, Is.EqualTo(idle));
            var stopped = game.Motor.transform.position;
            game.Advance(0.45, 0.11f);
            game.Advance(0.5, 0.05f);
            Assert.That(game.Motor.transform.position.z, Is.EqualTo(stopped.z).Within(0.005f));
            Assert.That(animator.GetCurrentAnimatorStateInfo(0).fullPathHash, Is.EqualTo(idle));
        }

        [UnityTest]
        public IEnumerator LowStepAllowsJumpFromContactAndObliqueApproach()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var motor = Object.FindAnyObjectByType<PlatformerGame>().Motor;
            var settings = ScriptableObject.CreateInstance<PlatformerSettings>();
            try
            {
                var start = new Vector3(-3.4f, 0.04f, -2.29f);
                var forward = new Vector3(0.25f, 0f, 1f).normalized;
                motor.ResetAt(start);
                for (var step = 0; step < 6; step++)
                {
                    motor.Move(Vector3.zero, false, settings, 1f / 60f);
                }

                Assert.That(motor.Grounded, Is.True);
                var y = motor.transform.position.y;
                motor.Move(forward, true, settings, 1f / 60f);
                Assert.That(motor.transform.position.y, Is.GreaterThan(y + 0.06f));
                for (var step = 0; step < 12; step++)
                {
                    motor.Move(forward, false, settings, 1f / 60f);
                }

                Assert.That(motor.transform.position.z, Is.GreaterThan(-1.8f));

                motor.ResetAt(new Vector3(0f, 0.04f, -2.08f));
                for (var step = 0; step < 100; step++)
                {
                    var delta = new Vector3(-3f, 0f, -1f) - motor.transform.position;
                    delta.y = 0f;
                    if (delta.sqrMagnitude < 0.01f)
                    {
                        break;
                    }

                    motor.Move(delta.normalized, false, settings, 1f / 60f);
                }

                Assert.That(motor.transform.position.x, Is.EqualTo(-3f).Within(0.12f));
                Assert.That(motor.transform.position.y, Is.GreaterThan(0.15f));
            }
            finally
            {
                Object.Destroy(settings);
            }
        }

        [UnityTest]
        public IEnumerator EvidenceRouteCollectsTenAfterFallAndCanRestart()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            var scenarios = game.GetComponent<PlatformerCapture>();
            var shots = new System.Collections.Generic.List<string>();
            foreach (var (file, _) in scenarios.Replay())
            {
                shots.Add(file);
            }

            Assert.That(shots.Count, Is.EqualTo(6));
            Assert.That(game.Flow.Screen, Is.EqualTo(PlatformerScreen.Cleared));
            Assert.That(game.Flow.Round.Collected, Is.EqualTo(10));
            Assert.That(game.Flow.Round.Falls, Is.EqualTo(1));
            game.Toggle(60);
            Assert.That(game.Flow.Screen, Is.EqualTo(PlatformerScreen.Playing));
            Assert.That(game.Flow.Round.Collected, Is.Zero);
            Assert.That(game.Flow.Round.Falls, Is.Zero);
        }

        [UnityTest]
        public IEnumerator OnlyWalkableSlopeCountsAsGround()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            var settings = ScriptableObject.CreateInstance<PlatformerSettings>();
            try
            {
                var origins = new[] { new Vector3(-2.3f, 4, 5.3f), new Vector3(2.5f, 4, 5.5f) };
                for (var i = 0; i < origins.Length; i++)
                {
                    Assert.That(Physics.Raycast(origins[i], Vector3.down, out var surface, 5, 1 << 8), Is.True);
                    game.Motor.ResetAt(surface.point + Vector3.up * 0.45f);
                    for (var tick = 0; tick < 24; tick++)
                    {
                        game.Motor.Move(Vector3.zero, false, settings, 1f / 60f);
                    }

                    Assert.That(game.Motor.Grounded, Is.EqualTo(i == 0), surface.collider.name);
                }
            }
            finally
            {
                Object.Destroy(settings);
            }
        }
        [UnityTest]
        public IEnumerator KeyboardRunsInCameraDirectionAndCanPause()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            Assert.That(game, Is.Not.Null);
            using var keyboard = new TestKeyboard();
            yield return keyboard.Tap(Key.Enter);
            Assert.That(game.Flow.Screen, Is.EqualTo(PlatformerScreen.Playing));

            foreach (var yaw in new[] { 0f, 90f })
            {
                game.Aim(yaw, 15f);
                yield return null;
                var view = game.OrbitCamera.transform;
                var forward = Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
                var right = view.right;
                foreach (var (key, expected) in new[]
                {
                    (Key.W, forward), (Key.S, -forward), (Key.A, -right), (Key.D, right),
                })
                {
                    game.Motor.ResetAt(new Vector3(0f, 0.04f, -3f));
                    var start = game.Motor.transform.position;
                    keyboard.Hold(key);
                    var deadline = Time.realtimeSinceStartup + 2f;
                    while (Vector3.Dot(game.Motor.transform.position - start, expected) < 0.25f
                        && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }

                    var delta = game.Motor.transform.position - start;
                    delta.y = 0f;
                    Assert.That(Vector3.Dot(delta, expected), Is.GreaterThan(0.2f), $"{key}, yaw {yaw}");
                    Assert.That(Vector3.Cross(delta, expected).magnitude, Is.LessThan(0.01f), $"{key}, yaw {yaw}");
                    keyboard.Hold();
                    var stopTick = game.Flow.Round.Ticks + 9;
                    while (game.Flow.Round.Ticks < stopTick)
                    {
                        yield return null;
                    }
                }
            }

            yield return keyboard.Tap(Key.Escape);
            Assert.That(game.Flow.Screen, Is.EqualTo(PlatformerScreen.Paused));
        }

        [UnityTest]
        public IEnumerator StepOffsetSeparatesLowAndHighLedges()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            var settings = ScriptableObject.CreateInstance<PlatformerSettings>();
            var floor = new GameObject("Test floor").AddComponent<BoxCollider>();
            floor.transform.position = new Vector3(30, -0.5f, 0);
            floor.size = new Vector3(8, 1, 8);
            var ledge = new GameObject("Test ledge").AddComponent<BoxCollider>();
            try
            {
                foreach (var height in new[] { 0.24f, 0.38f })
                {
                    ledge.size = new Vector3(2, height, 2);
                    ledge.transform.position = new Vector3(30, height * 0.5f, 1.5f);
                    Physics.SyncTransforms();
                    game.Motor.ResetAt(new Vector3(30, 0.04f, -1f));
                    for (var tick = 0; tick < 35; tick++)
                    {
                        game.Motor.Move(Vector3.forward, false, settings, 1f / 60f);
                    }

                    if (height < settings.Step)
                    {
                        Assert.That(game.Motor.transform.position.z, Is.GreaterThan(1f));
                        Assert.That(game.Motor.transform.position.y, Is.GreaterThan(0.20f));
                    }
                    else
                    {
                        Assert.That(game.Motor.transform.position.z, Is.LessThan(0.4f));
                    }
                }
            }
            finally
            {
                Object.Destroy(settings);
                Object.Destroy(floor.gameObject);
                Object.Destroy(ledge.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator WallBlocksPlayerAndCamera()
        {
            yield return SceneManager.LoadSceneAsync("WindTerrace");
            var game = Object.FindAnyObjectByType<PlatformerGame>();
            var settings = ScriptableObject.CreateInstance<PlatformerSettings>();
            try
            {
                game.Motor.ResetAt(new Vector3(0f, 0.05f, 0f));
                for (var tick = 0; tick < 60; tick++)
                {
                    game.Motor.Move(Vector3.right, false, settings, 1f / 60f);
                }

                Assert.That(game.Motor.transform.position.x, Is.InRange(0.57f, 0.8f));
                Assert.That(game.Motor.Grounded, Is.True);

                game.Motor.ResetAt(new Vector3(2.3f, 0.05f, 0f));
                game.Aim(90f, 0f);
                game.Advance(0, 1f);
                Assert.That(game.OrbitCamera.transform.position.x, Is.GreaterThan(1.22f));
                game.Motor.ResetAt(new Vector3(2.3f, 0.05f, 3f));
                game.Advance(0, 1f);
                Assert.That(game.OrbitCamera.transform.position.x, Is.EqualTo(-2.7f).Within(0.01f));
            }
            finally
            {
                Object.Destroy(settings);
            }
        }
    }
}
