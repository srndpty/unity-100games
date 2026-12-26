using System;
using System.Collections.Generic;
using Game.Core;
using Games100.Input;

namespace Game.App
{
    /// <summary>
    /// 押している操作キー。向きのキーを複数押しているときは、後から押したほうを使う
    /// （離すと、まだ押しているうちで最後に押した向きに戻る）。
    /// </summary>
    public sealed class HeldControls
    {
        private readonly ActionBindings[] _keys = new ActionBindings[(int)Control.Draw + 1];
        private readonly List<Direction> _directions = new();

        public bool Draw { get; private set; }

        public Direction Direction => _directions.Count == 0 ? Direction.None : _directions[_directions.Count - 1];

        public void Press(Control control, int key = 0, bool enabled = true)
        {
            if ((uint)control >= _keys.Length) { throw new ArgumentOutOfRangeException(nameof(control)); }
            if (!_keys[(int)control].Press(key, enabled)) { return; }
            if (control == Control.Draw)
            {
                Draw = true;
                return;
            }

            var direction = ToDirection(control);
            _directions.Remove(direction);
            _directions.Add(direction);
        }

        public void Release(Control control, int key = 0)
        {
            if ((uint)control >= _keys.Length) { throw new ArgumentOutOfRangeException(nameof(control)); }
            if (!_keys[(int)control].Release(key)) { return; }
            if (control == Control.Draw)
            {
                Draw = false;
                return;
            }

            _directions.Remove(ToDirection(control));
        }

        /// <summary>画面切替では物理押下を残し、フォーカス喪失時だけ忘れる。</summary>
        public void Clear(bool lostFocus = false)
        {
            for (var i = 0; i < _keys.Length; i++)
            {
                if (lostFocus) { _keys[i].Reset(); }
                else { _keys[i].Invalidate(); }
            }

            _directions.Clear();
            Draw = false;
        }

        private static Direction ToDirection(Control control) => control switch
        {
            Control.Up => Direction.Up,
            Control.Down => Direction.Down,
            Control.Left => Direction.Left,
            _ => Direction.Right,
        };
    }
}
