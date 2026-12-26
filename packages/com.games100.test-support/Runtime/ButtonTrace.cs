using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using UnityEngine.InputSystem;

namespace Game.Unity.Tests
{
    /// <summary>対象の Action の開始・実行・取消を名前付きで受信順に残す。種類や所属は呼び出し側が選ぶ。</summary>
    public sealed class ButtonTrace : IDisposable
    {
        private readonly Func<InputAction, bool> _include;
        private readonly List<string> _events = new();
        private ExceptionDispatchInfo _failure;
        private bool _disposed;

        public ButtonTrace(Func<InputAction, bool> include)
        {
            _include = include ?? throw new ArgumentNullException(nameof(include));
            InputSystem.onActionChange += Record;
        }

        public IReadOnlyList<string> Events
        {
            get
            {
                CheckFailure();
                return _events;
            }
        }

        public void Clear()
        {
            CheckFailure();
            _events.Clear();
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            InputSystem.onActionChange -= Record;
            CheckFailure();
        }

        private void Record(object source, InputActionChange change)
        {
            if (source is not InputAction action || _failure != null) { return; }
            if (change is not (InputActionChange.ActionStarted or InputActionChange.ActionPerformed or InputActionChange.ActionCanceled)) { return; }

            try
            {
                if (_include(action)) { _events.Add($"{action.name}.{change}"); }
            }
            catch (Exception ex)
            {
                // Input System 内でのログ出力だけで終わらせず、検査側の呼び出しで失敗させる。
                _failure = ExceptionDispatchInfo.Capture(ex);
            }
        }

        private void CheckFailure()
        {
            var error = _failure;
            _failure = null;
            error?.Throw();
        }
    }
}
