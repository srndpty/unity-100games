using System;
using System.Collections.Generic;
using Games100.Input;

namespace Game.App
{
    /// <summary>
    /// 押している移動キー。左右（上下）を両方押しているときは後から押したほうを使う（離すと、まだ押しているほうに戻る。026 と同じ）。
    /// </summary>
    public sealed class HeldControls
    {
        private readonly ActionBindings[] _keys = new ActionBindings[(int)Control.Down + 1];
        private readonly List<int> _horizontal = new();
        private readonly List<int> _vertical = new();

        /// <summary>左 -1・なし 0・右 1。</summary>
        public int Horizontal => _horizontal.Count == 0 ? 0 : _horizontal[_horizontal.Count - 1];

        /// <summary>下 -1・なし 0・上 1。</summary>
        public int Vertical => _vertical.Count == 0 ? 0 : _vertical[_vertical.Count - 1];

        public bool Press(Control control, int key = 0, bool enabled = true)
        {
            if ((uint)control >= _keys.Length) { throw new ArgumentOutOfRangeException(nameof(control)); }
            if (!_keys[(int)control].Press(key, enabled)) { return false; }
            var (list, value) = Axis(control);
            list.Remove(value);
            list.Add(value);
            return true;
        }

        public void Release(Control control, int key = 0)
        {
            if ((uint)control >= _keys.Length) { throw new ArgumentOutOfRangeException(nameof(control)); }
            if (!_keys[(int)control].Release(key)) { return; }
            var (list, value) = Axis(control);
            list.Remove(value);
        }

        /// <summary>画面切替では物理押下を残し、フォーカス喪失時だけ忘れる。</summary>
        public void Clear(bool lostFocus = false)
        {
            for (var i = 0; i < _keys.Length; i++)
            {
                if (lostFocus) { _keys[i].Reset(); }
                else { _keys[i].Invalidate(); }
            }

            _horizontal.Clear();
            _vertical.Clear();
        }

        private (List<int> List, int Value) Axis(Control control) => control switch
        {
            Control.Left => (_horizontal, -1),
            Control.Right => (_horizontal, 1),
            Control.Down => (_vertical, -1),
            Control.Up => (_vertical, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(control), control, "未定義の操作キーです。"),
        };
    }
}
