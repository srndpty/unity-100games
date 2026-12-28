using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace Game.Unity.Tests
{
    /// <summary>指定ボタンで観測した UI 通知を順に記録する。ボタンごとに別の観測を使う。</summary>
    public sealed class PointerTrace : IDisposable
    {
        public enum Kind { Down, Up, Click, Cancel, CaptureOut }

        private readonly List<Kind> _events = new();
        private bool _disposed;

        public PointerTrace(Button button)
        {
            Target = button ?? throw new ArgumentNullException(nameof(button));
            Target.RegisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
            Target.RegisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
            Target.RegisterCallback<PointerCancelEvent>(Cancel, TrickleDown.TrickleDown);
            Target.RegisterCallback<PointerCaptureOutEvent>(CaptureOut, TrickleDown.TrickleDown);
            Target.clicked += Click;
        }

        public Button Target { get; }
        public IReadOnlyList<Kind> Events => _events;
        public int Downs => Count(Kind.Down);
        public int Ups => Count(Kind.Up);
        public int Clicks => Count(Kind.Click);

        public int Count(Kind kind) => _events.Count(item => item == kind);

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            Target.UnregisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
            Target.UnregisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
            Target.UnregisterCallback<PointerCancelEvent>(Cancel, TrickleDown.TrickleDown);
            Target.UnregisterCallback<PointerCaptureOutEvent>(CaptureOut, TrickleDown.TrickleDown);
            Target.clicked -= Click;
        }

        private void Down(PointerDownEvent e) => _events.Add(Kind.Down);
        private void Up(PointerUpEvent e) => _events.Add(Kind.Up);
        private void Click() => _events.Add(Kind.Click);
        private void Cancel(PointerCancelEvent e) => _events.Add(Kind.Cancel);
        private void CaptureOut(PointerCaptureOutEvent e) => _events.Add(Kind.CaptureOut);
    }
}
