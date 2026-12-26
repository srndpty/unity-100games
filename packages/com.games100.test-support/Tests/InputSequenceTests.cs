using System;
using System.Collections;
using System.Collections.Generic;
using Game.Unity.Tests;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Games100.TestSupport.Tests
{
    public sealed class InputSequenceTests
    {
        // 単独 Action のまま、所有するデバイスだけにバインドする。
        private const string Usage = "Games100SequenceTest";
        private const string Path = "<Keyboard>{" + Usage + "}/";
        private GameObject _owner;
        private TestKeyboard _keys;
        private Keyboard _device;
        private InputAction _a;
        private InputAction _b;
        private ButtonTrace _trace;
        private int _states;

        private void Count(InputEventPtr evt, InputDevice device)
        {
            if (device == _device && evt.IsA<StateEvent>()) { _states++; }
        }

        [SetUp]
        public void Open()
        {
            _keys = new TestKeyboard();
            _device = _keys.Device;
            InputSystem.AddDeviceUsage(_device, Usage);
            _a = new InputAction("A", InputActionType.Button, Path + "a");
            _b = new InputAction("B", InputActionType.Button, Path + "b");
            _a.Enable();
            _b.Enable();
        }

        [TearDown]
        public void Close()
        {
            DestroyOwner();
            InputSystem.onEvent -= Count;
            try { _trace?.Dispose(); }
            finally
            {
                _trace = null;
                _a?.Dispose();
                _b?.Dispose();
                _keys?.Dispose();
            }
        }

        private void Send(params Key[] keys)
        {
            _keys.Hold(keys);
            InputSystem.Update();
        }

        [Test]
        public void OtherKeyboardCannotDriveOwnedActions()
        {
            using var trace = new ButtonTrace(a => a == _a || a == _b);
            var other = InputSystem.AddDevice<Keyboard>();
            try
            {
                InputSystem.QueueStateEvent(other, new KeyboardState(Key.A, Key.B));
                InputSystem.Update();
                other.MakeCurrent();
                Assert.That(other.aKey.isPressed && other.bKey.isPressed, Is.True);
                Assert.That(_device.anyKey.isPressed, Is.False);
                Assert.That(trace.Events, Is.Empty);
                Send(Key.A);
                other.MakeCurrent();
                Assert.That(_device.aKey.isPressed, Is.True);
                Assert.That(_device.bKey.isPressed, Is.False);
                Send();
                Assert.That(trace.Events, Is.EqualTo(new[] { "A.ActionStarted", "A.ActionPerformed", "A.ActionCanceled" }));
            }
            finally { InputSystem.RemoveDevice(other); }
        }

        [Test]
        public void SameNameAndMapNeedAnExplicitFilter()
        {
            using var same = new InputAction("A", InputActionType.Button, Path + "c");
            using var map = new InputActionMap("Map");
            var mapped = map.AddAction("A", InputActionType.Button, Path + "d");
            same.Enable();
            map.Enable();
            using var all = new ButtonTrace(a => (a == _a || a == same || a == mapped) && a.name == "A");
            using var solo = new ButtonTrace(a => (a == _a || a == same || a == mapped) && a.name == "A" && a.actionMap == null);
            using var selected = new ButtonTrace(a => ReferenceEquals(a, _a));
            Assert.That(mapped.actionMap, Is.SameAs(map));
            Send(Key.C);
            Send();
            Send(Key.D);
            Send();
            Assert.That(selected.Events, Is.Empty);
            Assert.That(solo.Events.Count, Is.EqualTo(3));
            Assert.That(all.Events.Count, Is.EqualTo(6));
            all.Clear();
            Assert.That(all.Events, Is.Empty);
            Assert.That(solo.Events.Count, Is.EqualTo(3));
            Send(Key.A);
            Send();
            Assert.That(selected.Events, Is.EqualTo(new[] { "A.ActionStarted", "A.ActionPerformed", "A.ActionCanceled" }));
        }

        [Test]
        public void PreservesRepeatedNotificationsAndMixedActions()
        {
            using var trace = new ButtonTrace(a => a == _a || a == _b);
            Send(Key.A);
            Send(Key.A, Key.B);
            Send(Key.B);
            Send();
            Send(Key.A);
            Send();
            Assert.That(trace.Events, Is.EqualTo(new[]
            {
                "A.ActionStarted", "A.ActionPerformed", "B.ActionStarted", "B.ActionPerformed",
                "A.ActionCanceled", "B.ActionCanceled", "A.ActionStarted", "A.ActionPerformed", "A.ActionCanceled",
            }));
        }

        [Test]
        public void ThrowAndDoubleDisposeUnsubscribe()
        {
            var calls = 0;
            _trace = new ButtonTrace(a => { if (a != _a) { return false; } calls++; return true; });
            Assert.Throws<InvalidOperationException>(() =>
            {
                using (_trace)
                {
                    Send(Key.A);
                    throw new InvalidOperationException();
                }
            });
            _trace.Dispose();
            var before = calls;
            using var next = new ButtonTrace(a => a == _a);
            Send();
            Assert.That(calls, Is.EqualTo(before));
            Assert.That(_trace.Events.Count, Is.EqualTo(2));
            Assert.That(next.Events, Is.EqualTo(new[] { "A.ActionCanceled" }));
        }

        [Test]
        public void FilterFailureIsVisibleOutsideInputSystem([Values(0, 1, 2)] int operation)
        {
            using var trace = new ButtonTrace(a => a == _a ? throw new FormatException("filter") : false);
            Send(Key.A);
            Assert.Throws<FormatException>(() =>
            {
                if (operation == 0) { _ = trace.Events; }
                else if (operation == 1) { trace.Clear(); }
                else { trace.Dispose(); }
            });
        }

        [UnityTest]
        public IEnumerator OverlapUsesFourUpdates([Values(false, true)] bool releaseFirst)
        {
            var raw = new List<string>();
            void Started(InputAction.CallbackContext c) => raw.Add(c.action.name + "+");
            void Ended(InputAction.CallbackContext c) => raw.Add(c.action.name + "-");
            _a.started += Started;
            _b.started += Started;
            _a.canceled += Ended;
            _b.canceled += Ended;
            _states = 0;
            InputSystem.onEvent += Count;
            var sequence = _keys.Overlap(Key.A, Key.B, releaseFirst);
            try
            {
                foreach (var state in new[] { (true, false), (true, true), (!releaseFirst, releaseFirst), (false, false) })
                {
                    Assert.That(sequence.MoveNext(), Is.True);
                    Assert.That(sequence.Current, Is.Null);
                    yield return null;
                    Assert.That((_device.aKey.isPressed, _device.bKey.isPressed), Is.EqualTo(state));
                }

                Assert.That(sequence.MoveNext(), Is.False);
                InputSystem.Update();
                Assert.That(_states, Is.EqualTo(4));
                Assert.That(raw, Is.EqualTo(new[] { "A+", "B+", releaseFirst ? "A-" : "B-", releaseFirst ? "B-" : "A-" }));
            }
            finally
            {
                InputSystem.onEvent -= Count;
                (sequence as IDisposable)?.Dispose();
            }
        }

        [Test]
        public void AbortReleasesKeysAndAllowsReuse([Values(1, 2, 3)] int steps)
        {
            var sequence = _keys.Overlap(Key.A, Key.B, true);
            for (var i = 0; i < steps; i++) { sequence.MoveNext(); }
            InputSystem.Update();
            Assert.That(_device.anyKey.isPressed, Is.True);
            ((IDisposable)sequence).Dispose();
            InputSystem.Update();
            Assert.That(_device.anyKey.isPressed, Is.False);
            Send(Key.A);
            Assert.That(_device.aKey.isPressed, Is.True);
        }

        [Test]
        public void RejectsDuplicatesAndSkipsRemovedKeyboard()
        {
            Assert.Throws<ArgumentException>(() => _keys.Overlap(Key.A, Key.A, true).MoveNext());
            var sequence = _keys.Overlap(Key.A, Key.B, true);
            sequence.MoveNext();
            _keys.Dispose();
            Assert.That(sequence.MoveNext(), Is.False);
            Assert.Throws<ObjectDisposedException>(() => _keys.Overlap(Key.A, Key.B, true).MoveNext());
        }

        [UnityTest]
        public IEnumerator StoppedCoroutineCanBeCleanedFromOutside()
        {
            _owner = new GameObject("Coroutine owner");
            var runner = _owner.AddComponent<SequenceRunner>();
            var finished = false;
            IEnumerator Run()
            {
                try
                {
                    using var trace = _trace = new ButtonTrace(a => a == _a);
                    _keys.Hold(Key.A);
                    while (true) { yield return null; }
                }
                finally { finished = true; }
            }

            try
            {
                var handle = runner.StartCoroutine(Run());
                yield return null;
                Assert.That(_device.aKey.isPressed, Is.True);
                runner.StopCoroutine(handle);
                yield return null;
                TestContext.WriteLine($"StopCoroutine finally={finished}");
                _trace.Dispose();
                _keys.Dispose();
                Assert.That(_device.added, Is.False);
                var stopped = _trace;
                _keys = new TestKeyboard();
                InputSystem.AddDeviceUsage(_keys.Device, Usage);
                using var second = _trace = new ButtonTrace(a => a == _a);
                yield return _keys.Tap(Key.A);
                Assert.That(second.Events.Count, Is.EqualTo(3));
                Assert.That(stopped.Events.Count, Is.EqualTo(2));
            }
            finally { DestroyOwner(); }
        }

        private void DestroyOwner()
        {
            if (_owner != null) { Object.Destroy(_owner); }
            _owner = null;
        }
    }
}
