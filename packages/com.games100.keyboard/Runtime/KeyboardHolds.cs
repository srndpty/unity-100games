using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace Games100.Input
{
    /// <summary>端末が採用する状態か、最終更新よりも古い状態か。</summary>
    public enum PressTiming { Current, Late }

    /// <summary>送信単位は発生秒・操作・押下か・割当・接続番号。1入力先につき1個を所有する。</summary>
    public sealed class KeyboardHolds<TKey> where TKey : struct
    {
        private sealed class Connection
        {
            public Connection(long id, int slots)
            {
                Id = id;
                Down = new (TKey, double)?[slots];
            }

            public long Id { get; }
            public readonly (TKey Key, double Time)?[] Down;
        }

        private readonly Dictionary<Keyboard, Connection> _connections = new();
        private readonly int _slots;
        private readonly Func<TKey, double, PressTiming, bool> _accept;
        private readonly Action<double, TKey, bool, int, long> _send;
        private long _next;

        /// <summary>正の割当数、押下の受付判定、入力送信先を指定する。解放には判定を使わない。</summary>
        public KeyboardHolds(int slots, Func<TKey, double, PressTiming, bool> accept,
            Action<double, TKey, bool, int, long> send)
        {
            if (slots <= 0) { throw new ArgumentOutOfRangeException(nameof(slots)); }
            _slots = slots;
            _accept = accept ?? throw new ArgumentNullException(nameof(accept));
            _send = send ?? throw new ArgumentNullException(nameof(send));
        }

        /// <summary>onEvent 内で状態更新前に呼ぶ。slot は端末内で一意の 0 以上 slots 未満。</summary>
        public void Read(KeyControl control, TKey key, int slot, InputEventPtr inputEvent)
        {
            if ((uint)slot >= (uint)_slots) { throw new ArgumentOutOfRangeException(nameof(slot)); }
            var keyboard = (Keyboard)control.device;
            if (!keyboard.added || !keyboard.enabled || inputEvent.deviceId != keyboard.deviceId ||
                !control.ReadValueFromEvent(inputEvent, out var value)) { return; }

            // 再追加した端末では isPressed と物理実値が異なることがある。
            var down = value >= 0.5f;
            if (down == (control.ReadValue() >= 0.5f)) { return; }
            var time = inputEvent.time;
            var late = time < keyboard.lastUpdateTime;
            if (!down)
            {
                if (!late && _connections.TryGetValue(keyboard, out var held) &&
                    held.Down[slot] is { } press && time >= press.Time)
                {
                    held.Down[slot] = null;
                    _send(time, press.Key, false, slot, held.Id);
                }

                return;
            }

            if (!_accept(key, time, late ? PressTiming.Late : PressTiming.Current)) { return; }
            if (!_connections.TryGetValue(keyboard, out var owner))
            {
                owner = new Connection(checked(++_next), _slots);
                _connections.Add(keyboard, owner);
            }

            if (owner.Down[slot] != null) { return; }
            if (!late) { owner.Down[slot] = (key, time); }
            _send(time, key, true, slot, owner.Id);
            // 採用されない状態通知には対応する実際の解放が来ない。許可された操作だけ短押しにする。
            if (late) { _send(time, key, false, slot, owner.Id); }
        }

        /// <summary>onDeviceChange と同じ順に転送する。now は入力と同じ時計の秒。</summary>
        public void DeviceChanged(InputDevice device, InputDeviceChange change, double now)
        {
            if (device is not Keyboard keyboard ||
                change is not (InputDeviceChange.Removed or InputDeviceChange.Disconnected or
                    InputDeviceChange.Disabled or InputDeviceChange.SoftReset or InputDeviceChange.HardReset) ||
                !_connections.Remove(keyboard, out var owner)) { return; }

            for (var slot = 0; slot < owner.Down.Length; slot++)
            {
                if (owner.Down[slot] is { } press)
                {
                    _send(Math.Max(now, press.Time), press.Key, false, slot, owner.Id);
                }
            }
        }

        /// <summary>解放を送らず全て忘れる。接続番号は巻き戻さない。</summary>
        public void Clear() => _connections.Clear();
    }
}
