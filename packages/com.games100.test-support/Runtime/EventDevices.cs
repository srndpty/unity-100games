using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Game.Unity.Tests
{
    /// <summary>追加端末だけを所有する。設定と入力更新は呼び出し側に任せる。</summary>
    public sealed class EventDevices : IDisposable
    {
        private readonly List<InputDevice> _owned = new();
        private bool _disposed;

        public Keyboard AddKeyboard() => Add<Keyboard>();
        public Mouse AddMouse() => Add<Mouse>();

        public void Keys(Keyboard device, double time, params Key[] keys)
        {
            Check(device);
            InputSystem.QueueStateEvent(device, new KeyboardState(keys), time);
        }

        public void Stroke(Keyboard device, double time, Key key)
        {
            Keys(device, time, key);
            Keys(device, time);
        }

        public void Left(Mouse device, Vector2 position, bool down, double time = -1)
        {
            Check(device);
            var state = new MouseState { position = position };
            if (down) { state = state.WithButton(MouseButton.Left); }
            InputSystem.QueueStateEvent(device, state, time);
        }

        public void Click(Mouse device, Vector2 position, double time = -1)
        {
            Left(device, position, true, time);
            Left(device, position, false, time);
        }

        private T Add<T>() where T : InputDevice
        {
            if (_disposed) { throw new ObjectDisposedException(nameof(EventDevices)); }
            var device = InputSystem.AddDevice<T>();
            _owned.Add(device);
            return device;
        }

        private void Check(InputDevice device)
        {
            if (_disposed) { throw new ObjectDisposedException(nameof(EventDevices)); }
            if (!_owned.Contains(device)) { throw new ArgumentException("所有していない端末です。", nameof(device)); }
            if (!device.added) { throw new InvalidOperationException("端末は既に削除されています。"); }
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            for (var i = _owned.Count - 1; i >= 0; i--)
            {
                if (_owned[i].added) { InputSystem.RemoveDevice(_owned[i]); }
            }

            _owned.Clear();
        }
    }
}
