using System;
using System.Collections;
using System.Collections.Generic;
using Game.Unity.Tests;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Games100.TestSupport.Tests
{
    /// <summary>
    /// 共通 TestKeyboard の入力とグローバル状態。作品テストと同じく仮想デバイスを足し、終了時に元へ戻す。
    /// </summary>
    public sealed class TestKeyboardTests
    {
        private InputSettings.BackgroundBehavior _backgroundBehavior;
        private InputSettings.EditorInputBehaviorInPlayMode _editorInputBehavior;
        private InputActionAsset _actions;
        private InputDevice[] _devices;

        [SetUp]
        public void SaveGlobals()
        {
            _backgroundBehavior = InputSystem.settings.backgroundBehavior;
            _editorInputBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            _actions = InputSystem.actions;
            _devices = CopyDevices();
            TestKeyboard.AddDeviceForTests = null;
            TestKeyboard.RestoreSettingsForTests = null;
        }

        [TearDown]
        public void RestoreGlobals()
        {
            TestKeyboard.AddDeviceForTests = null;
            TestKeyboard.RestoreSettingsForTests = null;
            try
            {
                TestKeyboard.DisposeActiveForTests();
            }
            finally
            {
                InputSystem.settings.backgroundBehavior = _backgroundBehavior;
                InputSystem.settings.editorInputBehaviorInPlayMode = _editorInputBehavior;
            }
        }

        [UnityTest]
        public IEnumerator VirtualKeyboard_IsAddedAndRemovedOnDispose()
        {
            var before = CountKeyboards();
            var keyboard = new TestKeyboard();
            try
            {
                Assert.That(CountKeyboards(), Is.EqualTo(before + 1));
                Assert.That(FindAddedKeyboard(), Is.Not.Null);
            }
            finally
            {
                keyboard.Dispose();
            }

            Assert.That(CountKeyboards(), Is.EqualTo(before));
            yield break;
        }

        [UnityTest]
        public IEnumerator Hold_PressesSpecifiedKeys()
        {
            using (var keyboard = new TestKeyboard())
            {
                var device = FindAddedKeyboard();
                keyboard.Hold(Key.A);
                yield return null;
                Assert.That(device.aKey.isPressed, Is.True);
                Assert.That(device.bKey.isPressed, Is.False);
            }
        }

        [UnityTest]
        public IEnumerator Hold_PressesMultipleKeys()
        {
            using (var keyboard = new TestKeyboard())
            {
                var device = FindAddedKeyboard();
                keyboard.Hold(Key.A, Key.B);
                yield return null;
                Assert.That(device.aKey.isPressed, Is.True);
                Assert.That(device.bKey.isPressed, Is.True);
                Assert.That(device.cKey.isPressed, Is.False);
            }
        }

        [UnityTest]
        public IEnumerator Hold_ReleasesKeysNotSpecified()
        {
            using (var keyboard = new TestKeyboard())
            {
                var device = FindAddedKeyboard();
                keyboard.Hold(Key.A, Key.B);
                yield return null;
                keyboard.Hold(Key.B);
                yield return null;
                Assert.That(device.aKey.isPressed, Is.False);
                Assert.That(device.bKey.isPressed, Is.True);
            }
        }

        [UnityTest]
        public IEnumerator Hold_WithoutArguments_ReleasesAll()
        {
            using (var keyboard = new TestKeyboard())
            {
                var device = FindAddedKeyboard();
                keyboard.Hold(Key.A, Key.B);
                yield return null;
                keyboard.Hold();
                yield return null;
                Assert.That(device.aKey.isPressed, Is.False);
                Assert.That(device.bKey.isPressed, Is.False);
            }
        }

        [UnityTest]
        public IEnumerator Tap_PressesThenReleasesAcrossFrames()
        {
            using (var keyboard = new TestKeyboard())
            {
                var device = FindAddedKeyboard();
                var tap = keyboard.Tap(Key.A);
                Assert.That(tap.MoveNext(), Is.True);
                yield return null;
                Assert.That(device.aKey.isPressed, Is.True);
                Assert.That(tap.MoveNext(), Is.True);
                yield return null;
                Assert.That(device.aKey.isPressed, Is.False);
                Assert.That(tap.MoveNext(), Is.False);
            }
        }

        [UnityTest]
        public IEnumerator HoldAt_UsesSpecifiedEventTime()
        {
            using (var keyboard = new TestKeyboard())
            {
                var device = FindAddedKeyboard();
                double? seen = null;
                void OnEvent(InputEventPtr eventPtr, InputDevice eventDevice)
                {
                    if (eventDevice == device)
                    {
                        seen = eventPtr.time;
                    }
                }

                InputSystem.onEvent += OnEvent;
                try
                {
                    const double time = 12.5;
                    keyboard.HoldAt(time, Key.A);
                    InputSystem.Update();
                    Assert.That(seen, Is.EqualTo(time).Within(1e-9));
                    Assert.That(device.aKey.isPressed, Is.True);
                }
                finally
                {
                    InputSystem.onEvent -= OnEvent;
                }
            }

            yield break;
        }

        [Test]
        public void Dispose_RestoresBackgroundBehavior()
        {
            var original = InputSystem.settings.backgroundBehavior;
            using var keyboard = new TestKeyboard();
            Assert.That(InputSystem.settings.backgroundBehavior, Is.EqualTo(InputSettings.BackgroundBehavior.IgnoreFocus));
            keyboard.Dispose();
            Assert.That(InputSystem.settings.backgroundBehavior, Is.EqualTo(original));
        }

        [Test]
        public void Dispose_RestoresEditorInputBehavior()
        {
            var original = InputSystem.settings.editorInputBehaviorInPlayMode;
            using var keyboard = new TestKeyboard();
            Assert.That(
                InputSystem.settings.editorInputBehaviorInPlayMode,
                Is.EqualTo(InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView));
            keyboard.Dispose();
            Assert.That(InputSystem.settings.editorInputBehaviorInPlayMode, Is.EqualTo(original));
        }

        [Test]
        public void InputSystemActions_ArePreserved()
        {
            using (new TestKeyboard())
            {
                Assert.That(InputSystem.actions, Is.SameAs(_actions));
            }

            Assert.That(InputSystem.actions, Is.SameAs(_actions));
        }

        [Test]
        public void ExistingDevices_ArePreserved()
        {
            using (new TestKeyboard())
            {
                foreach (var device in _devices)
                {
                    Assert.That(device.added, Is.True, device.name);
                }
            }

            foreach (var device in _devices)
            {
                Assert.That(device.added, Is.True, device.name);
            }
        }

        [Test]
        public void Dispose_IsIdempotent()
        {
            using var keyboard = new TestKeyboard();
            keyboard.Dispose();
            Assert.DoesNotThrow(keyboard.Dispose);
            Assert.That(InputSystem.settings.backgroundBehavior, Is.EqualTo(_backgroundBehavior));
            Assert.That(InputSystem.settings.editorInputBehaviorInPlayMode, Is.EqualTo(_editorInputBehavior));
        }

        [Test]
        public void SequentialUse_DoesNotLeakVirtualDevices()
        {
            var before = CountKeyboards();
            for (var i = 0; i < 3; i++)
            {
                using (new TestKeyboard())
                {
                    Assert.That(CountKeyboards(), Is.EqualTo(before + 1));
                }
            }

            Assert.That(CountKeyboards(), Is.EqualTo(before));
        }

        [Test]
        public void SecondInstance_IsRejectedBeforeChangingSettings()
        {
            using (new TestKeyboard())
            {
                var background = InputSystem.settings.backgroundBehavior;
                var editor = InputSystem.settings.editorInputBehaviorInPlayMode;
                var keyboards = CountKeyboards();
                var error = Assert.Throws<InvalidOperationException>(() => new TestKeyboard());
                Assert.That(error.Message.Contains("同時に 1 つ", StringComparison.Ordinal), Is.True);
                Assert.That(InputSystem.settings.backgroundBehavior, Is.EqualTo(background));
                Assert.That(InputSystem.settings.editorInputBehaviorInPlayMode, Is.EqualTo(editor));
                Assert.That(CountKeyboards(), Is.EqualTo(keyboards));
            }
        }

        [Test]
        public void ConstructorFailure_RestoresSettings()
        {
            var before = CountKeyboards();
            TestKeyboard.AddDeviceForTests = () => throw new InvalidOperationException("AddDevice failed");
            try
            {
                var error = Assert.Throws<InvalidOperationException>(() => new TestKeyboard());
                Assert.That(error.Message, Is.EqualTo("AddDevice failed"));
                Assert.That(InputSystem.settings.backgroundBehavior, Is.EqualTo(_backgroundBehavior));
                Assert.That(InputSystem.settings.editorInputBehaviorInPlayMode, Is.EqualTo(_editorInputBehavior));
                Assert.That(CountKeyboards(), Is.EqualTo(before));
            }
            finally
            {
                TestKeyboard.AddDeviceForTests = null;
            }
        }

        [Test]
        public void ConstructorFailureAllowsNextInstance()
        {
            TestKeyboard.AddDeviceForTests = () => throw new InvalidOperationException("AddDevice failed");
            try
            {
                Assert.Throws<InvalidOperationException>(() => new TestKeyboard());
            }
            finally
            {
                TestKeyboard.AddDeviceForTests = null;
            }

            using var next = new TestKeyboard();
            Assert.That(FindAddedKeyboard(), Is.Not.Null);
        }

        [Test]
        public void ConstructorFailure_RemovesDeviceAddedBeforeThrow()
        {
            var before = CountKeyboards();
            TestKeyboard.AddDeviceForTests = () =>
            {
                InputSystem.AddDevice<Keyboard>();
                throw new InvalidOperationException("AddDevice failed after register");
            };
            try
            {
                var error = Assert.Throws<InvalidOperationException>(() => new TestKeyboard());
                Assert.That(error.Message, Is.EqualTo("AddDevice failed after register"));
                Assert.That(CountKeyboards(), Is.EqualTo(before));
                Assert.That(InputSystem.settings.backgroundBehavior, Is.EqualTo(_backgroundBehavior));
            }
            finally
            {
                TestKeyboard.AddDeviceForTests = null;
            }

            using var next = new TestKeyboard();
        }

        [Test]
        public void ReentrantConstructionIsRejected()
        {
            TestKeyboard.AddDeviceForTests = () =>
            {
                var error = Assert.Throws<InvalidOperationException>(() => new TestKeyboard());
                Assert.That(error.Message.Contains("同時に 1 つ", StringComparison.Ordinal), Is.True);
                return InputSystem.AddDevice<Keyboard>();
            };
            try
            {
                using var keyboard = new TestKeyboard();
                Assert.That(FindAddedKeyboard(), Is.Not.Null);
            }
            finally
            {
                TestKeyboard.AddDeviceForTests = null;
            }
        }

        [Test]
        public void CleanupFailureDoesNotKeepActiveInstance()
        {
            using var keyboard = new TestKeyboard();
            TestKeyboard.RestoreSettingsForTests = () => throw new InvalidOperationException("restore failed");
            try
            {
                var error = Assert.Throws<InvalidOperationException>(keyboard.Dispose);
                Assert.That(error.Message, Is.EqualTo("restore failed"));
            }
            finally
            {
                TestKeyboard.RestoreSettingsForTests = null;
            }

            using var next = new TestKeyboard();
            Assert.That(FindAddedKeyboard(), Is.Not.Null);
        }

        [Test]
        public void ExceptionInsideUsingDoesNotLeakKeyboard()
        {
            var before = CountKeyboards();
            Assert.Throws<InvalidOperationException>(() =>
            {
                using var keyboard = new TestKeyboard();
                throw new InvalidOperationException("test failure");
            });

            Assert.That(CountKeyboards(), Is.EqualTo(before));
            using var next = new TestKeyboard();
        }

        [Test]
        public void Dispose_AfterDeviceRemoved_RestoresSettings()
        {
            using var keyboard = new TestKeyboard();
            var device = FindAddedKeyboard();
            InputSystem.RemoveDevice(device);
            Assert.DoesNotThrow(keyboard.Dispose);
            Assert.That(InputSystem.settings.backgroundBehavior, Is.EqualTo(_backgroundBehavior));
            Assert.That(InputSystem.settings.editorInputBehaviorInPlayMode, Is.EqualTo(_editorInputBehavior));
        }

        private Keyboard FindAddedKeyboard()
        {
            foreach (var device in InputSystem.devices)
            {
                if (device is Keyboard keyboard && !ContainsDevice(_devices, keyboard))
                {
                    return keyboard;
                }
            }

            Assert.Fail("追加した仮想キーボードが見つかりません。");
            return null;
        }

        private static int CountKeyboards()
        {
            var count = 0;
            foreach (var device in InputSystem.devices)
            {
                if (device is Keyboard)
                {
                    count++;
                }
            }

            return count;
        }

        private static InputDevice[] CopyDevices()
        {
            var devices = new List<InputDevice>();
            foreach (var device in InputSystem.devices)
            {
                devices.Add(device);
            }

            return devices.ToArray();
        }

        private static bool ContainsDevice(InputDevice[] devices, InputDevice target)
        {
            foreach (var device in devices)
            {
                if (device == target)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
