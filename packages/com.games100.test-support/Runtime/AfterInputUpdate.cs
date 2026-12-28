using System;
using UnityEngine.InputSystem;

namespace Game.Unity.Tests
{
    /// <summary>条件が成立した入力更新の末尾で、購読を外してから一度だけ実行する。</summary>
    public sealed class AfterInputUpdate : IDisposable
    {
        private readonly Func<bool> _ready;
        private readonly Action _deliver;
        private bool _disposed;

        public AfterInputUpdate(Func<bool> ready, Action deliver)
        {
            _ready = ready ?? throw new ArgumentNullException(nameof(ready));
            _deliver = deliver ?? throw new ArgumentNullException(nameof(deliver));
            InputSystem.onAfterUpdate += Check;
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            InputSystem.onAfterUpdate -= Check;
        }

        private void Check()
        {
            if (_disposed) { return; }
            try
            {
                if (!_ready() || _disposed) { return; }
            }
            catch
            {
                Dispose();
                throw;
            }

            Dispose();
            _deliver();
        }
    }
}
