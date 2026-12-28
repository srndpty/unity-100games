using System;
using System.Collections.Generic;
using Game.Unity.Tests;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Games100.TestSupport.Tests
{
    public sealed class EventDevicesTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void ExplicitTimesAndOrder(bool staggered)
        {
            using var settings = new TestKeyboard();
            using var inputs = new EventDevices();
            var a = inputs.AddKeyboard();
            var b = inputs.AddKeyboard();
            var left = inputs.AddMouse();
            var right = inputs.AddMouse();
            Assert.That(b, Is.Not.SameAs(a));
            Assert.That(right, Is.Not.SameAs(left));
            var at = InputState.currentTime - 0.01;
            var old = staggered ? at - 0.02 : at;
            var events = new List<(InputDevice, bool, Vector2)>();
            var times = new List<double>();
            void Record(InputEventPtr e, InputDevice device)
            {
                if (!e.IsA<StateEvent>()) { return; }
                if (device == a || device == b)
                {
                    events.Add((device, ((Keyboard)device).aKey.ReadValueFromEvent(e) > 0, default));
                }
                else if (device == left || device == right)
                {
                    var mouse = (Mouse)device;
                    events.Add((device, mouse.leftButton.ReadValueFromEvent(e) > 0, mouse.position.ReadValueFromEvent(e)));
                }
                else { return; }

                times.Add(e.time);
            }

            InputSystem.onEvent += Record;
            try
            {
                inputs.Stroke(a, at, Key.A);
                inputs.Keys(b, old, Key.A);
                inputs.Click(left, Vector2.up, old);
                inputs.Left(right, Vector2.right, true, at);
                Assert.That(events, Is.Empty);
                InputSystem.Update();
                Assert.That(events, Is.EqualTo(new (InputDevice, bool, Vector2)[]
                {
                    (a, true, default), (a, false, default), (b, true, default),
                    (left, true, Vector2.up), (left, false, Vector2.up), (right, true, Vector2.right),
                }));
                Assert.That(times, Is.EqualTo(new[] { at, at, old, old, old, at }).Within(0.000001));
                events.Clear();
                times.Clear();
                Assert.That(b.aKey.isPressed, Is.True);
                inputs.Keys(b, at);
                var release = at + 0.005;
                inputs.Left(right, Vector2.one, false, release);
                InputSystem.Update();
                Assert.That(events, Is.EqualTo(new (InputDevice, bool, Vector2)[]
                {
                    (b, false, default), (right, false, Vector2.one),
                }));
                Assert.That(times, Is.EqualTo(new[] { at, release }).Within(0.000001));
                Assert.That(b.aKey.isPressed, Is.False);
                Assert.That(right.position.ReadValue(), Is.EqualTo(Vector2.one));
            }
            finally { InputSystem.onEvent -= Record; }
        }

        [Test]
        public void IsolatedLifetime()
        {
            using var settings = new TestKeyboard();
            using var existing = new EventDevices();
            var keyboard = existing.AddKeyboard();
            var mouse = existing.AddMouse();
            var count = InputSystem.devices.Count;
            for (var i = 0; i < 3; i++)
            {
                var inputs = new EventDevices();
                using (inputs)
                {
                    var other = inputs.AddKeyboard();
                    var extra = inputs.AddMouse();
                    Assert.That(other, Is.Not.SameAs(keyboard));
                    Assert.That(extra, Is.Not.SameAs(mouse));
                    keyboard.MakeCurrent();
                    mouse.MakeCurrent();
                    Assert.Throws<ArgumentException>(() => inputs.Keys(keyboard, 0));
                    InputSystem.RemoveDevice(other);
                    Assert.Throws<InvalidOperationException>(() => inputs.Keys(other, 0));
                }

                inputs.Dispose();
                Assert.Throws<ObjectDisposedException>(() => inputs.AddMouse());
                Assert.That(InputSystem.devices.Count, Is.EqualTo(count));
                Assert.That(keyboard.added && keyboard.enabled && mouse.added && mouse.enabled, Is.True);
            }

            Assert.Throws<InvalidOperationException>(() =>
            {
                using var scope = new EventDevices();
                scope.AddMouse();
                scope.AddKeyboard();
                throw new InvalidOperationException();
            });
            Assert.That(InputSystem.devices.Count, Is.EqualTo(count));
        }
    }
}
