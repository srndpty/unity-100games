using System;
using System.Collections.Generic;
using Games100.Input;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Game.Unity.Tests
{
    public sealed class KeyboardHoldsTests
    {
        private TestKeyboard _settings;
        private EventDevices _events;
        private Keyboard _a;
        private Keyboard _b;
        private KeyboardHolds<Key> _holds;
        private readonly List<(double Time, Key Key, bool Down, int Slot, long Id)> _sent = new();
        private readonly List<PressTiming> _seen = new();
        private double _at;
        private bool _accept;
        private bool _readTwice;
        private bool _reverse;
        private KeyboardHolds<Key> _second;

        [SetUp]
        public void SetUp()
        {
            _settings = new TestKeyboard();
            _events = new EventDevices();
            _a = _events.AddKeyboard();
            _b = _events.AddKeyboard();
            _at = InputState.currentTime;
            _accept = true;
            _readTwice = _reverse = false;
            _sent.Clear();
            _seen.Clear();
            _holds = Create();
            InputSystem.onEvent += Observe;
        }

        [TearDown]
        public void TearDown()
        {
            InputSystem.onEvent -= Observe;
            _second = null;
            _events?.Dispose();
            _settings?.Dispose();
        }

        private KeyboardHolds<Key> Create() => new(3,
            (_, _, timing) => { _seen.Add(timing); return _accept; },
            (time, key, down, slot, id) => _sent.Add((time, key, down, slot, id)));

        private void Observe(InputEventPtr e, InputDevice device)
        {
            if (device != _a && device != _b) { return; }
            var keyboard = (Keyboard)device;
            if (_reverse) { _holds.Read(keyboard.cKey, Key.C, 2, e); }
            _holds.Read(keyboard.aKey, Key.A, 0, e);
            if (_readTwice) { _holds.Read(keyboard.aKey, Key.A, 0, e); }
            _holds.Read(keyboard.bKey, Key.A, 1, e);
            if (!_reverse) { _holds.Read(keyboard.cKey, Key.C, 2, e); }
            _second?.Read(keyboard.aKey, Key.A, 0, e);
        }

        private void Send(Keyboard keyboard, params Key[] keys)
        {
            _events.Keys(keyboard, _at, keys);
            InputSystem.Update();
        }

        [Test]
        public void TwoDevicesAndAliases()
        {
            _readTwice = true;
            Send(_a, Key.A, Key.B);
            Send(_a, Key.A, Key.B, Key.Z);
            Send(_b, Key.A);
            Assert.That(_sent.Count, Is.EqualTo(3));
            var first = _sent[0].Id;
            var second = _sent[2].Id;
            Assert.That(second, Is.GreaterThan(first));
            Assert.That(_sent[1], Is.EqualTo((_at, Key.A, true, 1, first)));
            _accept = false;
            Send(_a, Key.B);
            Send(_b);
            Send(_a);
            Assert.That(_sent.Count, Is.EqualTo(6));
            Assert.That(_sent[3], Is.EqualTo((_at, Key.A, false, 0, first)));
            Assert.That(_sent[4], Is.EqualTo((_at, Key.A, false, 0, second)));
            Assert.That(_sent[5], Is.EqualTo((_at, Key.A, false, 1, first)));
        }

        [Test]
        public void Lifetime([Values(InputDeviceChange.Removed, InputDeviceChange.Disconnected,
            InputDeviceChange.Disabled, InputDeviceChange.SoftReset, InputDeviceChange.HardReset)] InputDeviceChange change)
        {
            _reverse = true;
            Send(_a, Key.A, Key.C);
            Send(_b, Key.A);
            _holds.DeviceChanged(_a, InputDeviceChange.ConfigurationChanged, _at);
            _holds.DeviceChanged(_a, change, _at - 1);
            _holds.DeviceChanged(_a, change, _at + 1);
            Assert.That(_sent.Count, Is.EqualTo(5));
            Assert.That(_sent[0].Slot, Is.EqualTo(2));
            Assert.That(_sent[3], Is.EqualTo((_at, Key.A, false, 0, _sent[0].Id)));
            Assert.That(_sent[4], Is.EqualTo((_at, Key.C, false, 2, _sent[0].Id)));
            _holds.DeviceChanged(_b, change, _at + 1);
            Assert.That(_sent.Count, Is.EqualTo(6));
            Assert.That(_sent[5], Is.EqualTo((_at + 1, Key.A, false, 0, _sent[2].Id)));
        }

        [Test]
        public void Reconnect([Values] bool remove)
        {
            // 事前照会したキーでは再追加後に isPressed だけが残ることがある。
            if (remove) { _ = _a.aKey.wasPressedThisFrame; }
            Send(_a, Key.A);
            if (remove)
            {
                InputSystem.RemoveDevice(_a);
                _holds.DeviceChanged(_a, InputDeviceChange.Removed, _at);
                InputSystem.AddDevice(_a);
            }
            else
            {
                InputSystem.ResetDevice(_a);
                _holds.DeviceChanged(_a, InputDeviceChange.SoftReset, _at);
            }

            Assert.That(_a.aKey.ReadValue(), Is.Zero);
            Send(_a, Key.A);
            Send(_a);
            Assert.That(_sent.Count, Is.EqualTo(4));
            Assert.That(_sent[2].Id, Is.GreaterThan(_sent[0].Id));
            Assert.That(_sent[3].Id, Is.EqualTo(_sent[2].Id));
        }

        [Test]
        public void LateReleaseAndLateSnapshot([Values] bool accept)
        {
            Send(_a, Key.A);
            _events.Keys(_a, _at + 0.03, Key.A, Key.Z);
            _events.Keys(_a, _at + 0.02);
            InputSystem.Update();
            Assert.That(_a.aKey.ReadValue(), Is.EqualTo(1f));
            Assert.That(_sent.Count, Is.EqualTo(1));
            _events.Keys(_a, _at + 0.04);
            InputSystem.Update();
            _accept = accept;
            _events.Keys(_a, _at + 0.03, Key.A, Key.Z);
            InputSystem.Update();
            Assert.That(_seen, Is.EqualTo(new[] { PressTiming.Current, PressTiming.Late }));
            _holds.DeviceChanged(_a, InputDeviceChange.Removed, _at + 1);
            Assert.That(_sent.Count, Is.EqualTo(accept ? 4 : 2));
            if (accept)
            {
                Assert.That(_sent[2].Time, Is.EqualTo(_at + 0.03).Within(0.000001));
                Assert.That(_sent[2].Down, Is.True);
                Assert.That(_sent[3], Is.EqualTo((_sent[2].Time, Key.A, false, 0, _sent[2].Id)));
            }
        }

        [Test]
        public void ClearIsLocalAndDoesNotRelease()
        {
            _second = Create();
            Send(_a, Key.A);
            Assert.That(_sent.Count, Is.EqualTo(2));
            _holds.Clear();
            _holds.Clear();
            Send(_a);
            Assert.That(_sent.Count, Is.EqualTo(3));
            Assert.That(_sent[2].Down, Is.False);
            Send(_a, Key.A);
            Assert.That(_sent[3].Id, Is.GreaterThan(_sent[0].Id));
            Assert.That(_sent[4].Id, Is.EqualTo(_sent[1].Id));
        }

        [Test]
        public void SlotBounds()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new KeyboardHolds<Key>(0, null, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => _holds.Read(_a.aKey, Key.A, -1, default));
            Assert.Throws<ArgumentOutOfRangeException>(() => _holds.Read(_a.aKey, Key.A, 3, default));
        }
    }
}
