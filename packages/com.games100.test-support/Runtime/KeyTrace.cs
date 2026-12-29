using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Game.Unity.Tests
{
    /// <summary>指定端末の1キーについて、更新前の状態と違うかも含めて生の通知を残す。</summary>
    public sealed class KeyTrace : IDisposable
    {
        private readonly Key _key;
        private readonly HashSet<Keyboard> _devices;
        private readonly List<(Keyboard Device, double Time, bool Down, bool Changed)> _events = new();

        public KeyTrace(Key key, params Keyboard[] devices)
        {
            _devices = new HashSet<Keyboard>(devices);
            if (_devices.Count == 0 || _devices.Contains(null)) { throw new ArgumentException(nameof(devices)); }
            _key = key;
            InputSystem.onEvent += Record;
        }

        public IReadOnlyList<(Keyboard Device, double Time, bool Down, bool Changed)> Events => _events;
        /// <summary>押下状態の生通知件数。同じ状態の再通知を含む。状態変化だけを調べるには <see cref="Events"/> の Changed を使う。</summary>
        public int Presses => _events.Count(item => item.Down);

        /// <summary>解放状態の生通知件数。同じ状態の再通知を含む。状態変化だけを調べるには <see cref="Events"/> の Changed を使う。</summary>
        public int Releases => _events.Count - Presses;

        public void Dispose() => InputSystem.onEvent -= Record;

        private void Record(InputEventPtr e, InputDevice device)
        {
            if (device is not Keyboard keyboard || !_devices.Contains(keyboard)) { return; }
            var key = keyboard[_key];
            if (!key.ReadValueFromEvent(e, out var value)) { return; }
            var down = value >= .5f;
            _events.Add((keyboard, e.time, down, down != key.isPressed));
        }
    }
}
