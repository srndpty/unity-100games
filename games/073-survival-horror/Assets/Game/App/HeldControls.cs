using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 押している物理キーを、Tick ごとの <see cref="PlayerInput"/> に変える。
    /// <list type="bullet">
    /// <item>キーごとに押している状態を持つ（同じ動作の 2 つのキーの片方を離しても、もう片方を押していれば続く）。</item>
    /// <item>左右（上下）を両方押しているときは後から押したキーを使う（離すと、まだ押しているほうに戻る）。</item>
    /// <item>撃つ・扉・装填・回復は押下の印を持ち、次の Tick に 1 回だけ効く（同じ Tick の中で押して離しても消えない）。
    /// 押したままのキーに押下が重ねて届いても 2 回目にしない（027）。</item>
    /// </list>
    /// </summary>
    public sealed class HeldControls
    {
        /// <summary>物理キーの番号の上限。</summary>
        public const int MaxKeys = 32;

        private readonly Control?[] _held = new Control?[MaxKeys];
        private readonly List<int> _axisOrder = new();
        private bool _fire;
        private bool _interact;
        private bool _reload;
        private bool _heal;

        /// <summary>左 -1・なし 0・右 1。</summary>
        public int Horizontal => Latest(Control.Left, Control.Right);

        /// <summary>下 -1・なし 0・上 1。</summary>
        public int Vertical => Latest(Control.Down, Control.Up);

        public bool IsHeld(Control control)
        {
            foreach (var held in _held)
            {
                if (held == control) { return true; }
            }

            return false;
        }

        public void Press(Control control, int key)
        {
            if (_held[key] == control) { return; }
            if (_held[key] != null) { Release(_held[key]!.Value, key); }
            _held[key] = control;
            switch (control)
            {
                case Control.Left:
                case Control.Right:
                case Control.Up:
                case Control.Down:
                    _axisOrder.Add(key);
                    break;
                case Control.Fire:
                    _fire = true;
                    break;
                case Control.Interact:
                    _interact = true;
                    break;
                case Control.Reload:
                    _reload = true;
                    break;
                case Control.Heal:
                    _heal = true;
                    break;
            }
        }

        public void Release(Control control, int key)
        {
            if (_held[key] != control) { return; }
            _held[key] = null;
            _axisOrder.Remove(key);
        }

        /// <summary>この Tick の入力を作り、押下の印を消す。</summary>
        public PlayerInput Take()
        {
            var input = new PlayerInput(Horizontal, Vertical, IsHeld(Control.Run), IsHeld(Control.Aim), _fire, _interact, _reload, _heal);
            _fire = false;
            _interact = false;
            _reload = false;
            _heal = false;
            return input;
        }

        public void Clear()
        {
            Array.Clear(_held, 0, _held.Length);
            _axisOrder.Clear();
            _fire = false;
            _interact = false;
            _reload = false;
            _heal = false;
        }

        private int Latest(Control negative, Control positive)
        {
            for (var i = _axisOrder.Count - 1; i >= 0; i--)
            {
                var held = _held[_axisOrder[i]];
                if (held == negative) { return -1; }
                if (held == positive) { return 1; }
            }

            return 0;
        }
    }
}
