using System;
using System.Collections;
using Game.Unity.Tests;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Games100.TestSupport.Tests
{
    public sealed class InputObservationTests
    {
        private GameObject _owner;
        private TestKeyboard _settings;
        private EventDevices _events;
        private KeyTrace _trace;
        private AfterInputUpdate _pending;

        [TearDown]
        public void Close()
        {
            _pending?.Dispose();
            _trace?.Dispose();
            _events?.Dispose();
            _settings?.Dispose();
            if (_owner != null) { Object.Destroy(_owner); }
        }

        [Test]
        public void RawStatesKeepDeviceTimeAndOrder()
        {
            using var settings = new TestKeyboard();
            using var events = new EventDevices();
            var a = events.AddKeyboard();
            var b = events.AddKeyboard();
            var key = Key.Escape;
            var t = InputState.currentTime;
            events.Stroke(b, t - .2, key);
            InputSystem.Update();
            using var both = new KeyTrace(key, a, b);
            using var first = new KeyTrace(key, a);
            Assert.That(both.Events, Is.Empty);
            events.Keys(a, t, key);
            events.Keys(a, t, key);
            events.Stroke(b, t - .1, key);
            events.Keys(a, t);
            events.Stroke(a, t, key);
            Assert.That(both.Events, Is.Empty);
            InputSystem.Update();
            Assert.That(Keyboard.current, Is.SameAs(a));
            Assert.That(both.Presses, Is.EqualTo(4));
            Assert.That(both.Releases, Is.EqualTo(3));
            Assert.That(first.Events.Count, Is.EqualTo(5));
            for (var i = 0; i < 7; i++)
            {
                var e = both.Events[i];
                var other = i == 2 || i == 3;
                Assert.That(e.Device, Is.SameAs(other ? b : a));
                Assert.That(e.Time, Is.EqualTo(other ? t - .1 : t).Within(.00001));
                Assert.That(e.Down, Is.EqualTo(i <= 2 || i == 5));
                Assert.That(e.Changed, Is.EqualTo(i != 1));
            }

            first.Dispose();
            first.Dispose();
            events.Stroke(a, t, key);
            InputSystem.Update();
            Assert.That(first.Events.Count, Is.EqualTo(5));
            Assert.That(both.Events.Count, Is.EqualTo(9));
            InputSystem.RemoveDevice(b);
            both.Dispose();
            events.Stroke(a, t, key);
            InputSystem.Update();
            Assert.That(both.Events.Count, Is.EqualTo(9));
        }

        [Test]
        public void OnceAfterConditionAndCancellation()
        {
            var ready = false;
            using var settings = new TestKeyboard();
            var calls = 0;
            using var once = new AfterInputUpdate(() => ready, () => calls++);
            using var canceled = new AfterInputUpdate(() => true, () => calls += 100);
            canceled.Dispose();
            canceled.Dispose();
            InputSystem.Update();
            Assert.That(calls, Is.Zero);
            ready = true;
            InputSystem.Update();
            Assert.That(calls, Is.EqualTo(1));
            InputSystem.Update();
            Assert.That(calls, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ThrowingCallbackUnsubscribes(bool condition)
        {
            using var settings = new TestKeyboard();
            var calls = 0;
            bool Fail()
            {
                calls++;
                throw new InvalidOperationException("入力予約の失敗");
            }

            using var once = new AfterInputUpdate(() => !condition || Fail(), () => Fail());
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("入力予約の失敗"));
            LogAssert.Expect(LogType.Error, "InvalidOperationException while executing 'InputSystem.onAfterUpdate' callbacks");
            InputSystem.Update();
            InputSystem.Update();
            Assert.That(calls, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator InterruptedObserver()
        {
            using var settings = _settings = new TestKeyboard();
            using var events = _events = new EventDevices();
            var keyboard = events.AddKeyboard();
            var ready = false;
            var calls = 0;
            IEnumerator Observe()
            {
                using var trace = _trace = new KeyTrace(Key.A, keyboard);
                using var pending = _pending = new AfterInputUpdate(() => ready, () => calls++);
                yield return null;
            }

            _owner = new GameObject("観測");
            var runner = _owner.AddComponent<SequenceRunner>();
            var task = runner.StartCoroutine(Observe());
            runner.StopCoroutine(task);
            _pending.Dispose();
            _trace.Dispose();
            ready = true;
            events.Stroke(keyboard, InputState.currentTime, Key.A);
            InputSystem.Update();
            Assert.That(_trace.Events, Is.Empty);
            Assert.That(calls, Is.Zero);
            yield return null;
        }
    }
}
