using System;
using System.Collections.Generic;
using Game.Core;
using Games100.Input;

namespace Game.App
{
    /// <summary>
    /// 押している操作キーを、Tick ごとの <see cref="AthleteCommand"/> に変える。
    /// 左右（上下）を両方押しているときは後から押したほうを使う（離すと、まだ押しているほうに戻る）。
    /// ストロークとロブは、次の Tick までに押して離しても 1 Tick は押したことにする（短い押下を取りこぼさない）。
    /// 狙いの左右は、その Tick で最初にストロークかロブを押した時点の左右を使う（同じ Tick の中で後から方向を変えても狙いは変わらない）。
    /// </summary>
    public sealed class HeldControls
    {
        private readonly ActionBindings[] _keys = new ActionBindings[(int)Control.Lob + 1];
        private readonly List<int> _horizontal = new();
        private readonly List<int> _vertical = new();
        private bool _strokeHeld;
        private bool _strokeLatched;
        private bool _lobHeld;
        private bool _lobLatched;
        private int? _aim;

        /// <summary>左 -1・なし 0・右 1。</summary>
        public int Horizontal => _horizontal.Count == 0 ? 0 : _horizontal[_horizontal.Count - 1];

        /// <summary>手前 -1・なし 0・奥 1。</summary>
        public int Vertical => _vertical.Count == 0 ? 0 : _vertical[_vertical.Count - 1];

        public void Press(Control control, int key = 0, bool enabled = true)
        {
            if ((uint)control >= _keys.Length) { throw new ArgumentOutOfRangeException(nameof(control)); }
            if (!_keys[(int)control].Press(key, enabled)) { return; }
            switch (control)
            {
                case Control.Stroke:
                    _aim ??= Horizontal;
                    _strokeHeld = true;
                    _strokeLatched = true;
                    break;
                case Control.Lob:
                    _aim ??= Horizontal;
                    _lobHeld = true;
                    _lobLatched = true;
                    break;
                case Control.Left:
                case Control.Right:
                    Push(_horizontal, control == Control.Left ? -1 : 1);
                    break;
                case Control.Up:
                case Control.Down:
                    Push(_vertical, control == Control.Down ? -1 : 1);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(control), control, "未定義の操作キーです。");
            }
        }

        public void Release(Control control, int key = 0)
        {
            if ((uint)control >= _keys.Length) { throw new ArgumentOutOfRangeException(nameof(control)); }
            if (!_keys[(int)control].Release(key)) { return; }
            switch (control)
            {
                case Control.Stroke:
                    _strokeHeld = false;
                    break;
                case Control.Lob:
                    _lobHeld = false;
                    break;
                case Control.Left:
                case Control.Right:
                    _horizontal.Remove(control == Control.Left ? -1 : 1);
                    break;
                case Control.Up:
                case Control.Down:
                    _vertical.Remove(control == Control.Down ? -1 : 1);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(control), control, "未定義の操作キーです。");
            }
        }

        /// <summary>この Tick の操作を取り出す。短い押下の記録はここで消える。</summary>
        public AthleteCommand TakeTickCommand()
        {
            var command = new AthleteCommand(Horizontal, Vertical, _strokeHeld || _strokeLatched, _lobHeld || _lobLatched, _aim);
            _strokeLatched = false;
            _lobLatched = false;
            _aim = null;
            return command;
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
            _strokeHeld = false;
            _strokeLatched = false;
            _lobHeld = false;
            _lobLatched = false;
            _aim = null;
        }

        private static void Push(List<int> list, int value)
        {
            list.Remove(value);
            list.Add(value);
        }
    }
}
