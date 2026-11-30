using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役の入力（<see cref="ChefInput"/>）を、人と同じキーの押下・解放の意図に変える。
    /// 撮影の台本と PlayMode のテストが、実際のプレイと同じ入力の経路（Flow の押しているキー・押下の持ち越し）を通すために使う。
    /// 「持つ・置く」は押した次の呼び出しで離す（押しっぱなしにすると 2 回目の押下にならない）。
    /// </summary>
    public sealed class KeyPilot
    {
        private readonly int _player;
        private readonly HashSet<InputButton> _down = new();

        public KeyPilot(int player)
        {
            _player = player;
        }

        /// <summary>前回との差を意図にして返す。</summary>
        public IReadOnlyList<Intent> Diff(ChefInput input)
        {
            var want = new HashSet<InputButton>();
            if (input.Dx > 0) { want.Add(InputButton.Right); }
            if (input.Dx < 0) { want.Add(InputButton.Left); }
            if (input.Dy > 0) { want.Add(InputButton.Up); }
            if (input.Dy < 0) { want.Add(InputButton.Down); }
            if (input.Work) { want.Add(InputButton.Work); }
            var list = new List<Intent>();
            foreach (var b in new[] { InputButton.Up, InputButton.Right, InputButton.Down, InputButton.Left, InputButton.Work, InputButton.Grab })
            {
                var isDown = _down.Contains(b);
                var shouldBeDown = want.Contains(b);
                if (isDown && !shouldBeDown)
                {
                    list.Add(Intent.Release(_player, b));
                    _down.Remove(b);
                }
            }

            foreach (var b in new[] { InputButton.Up, InputButton.Right, InputButton.Down, InputButton.Left, InputButton.Work })
            {
                if (want.Contains(b) && _down.Add(b)) { list.Add(Intent.Press(_player, b)); }
            }

            if (input.Grab)
            {
                list.Add(Intent.Press(_player, InputButton.Grab));
                _down.Add(InputButton.Grab);
            }

            return list;
        }

        /// <summary>押しているキーを全て離す意図。</summary>
        public IReadOnlyList<Intent> ReleaseAll()
        {
            var list = new List<Intent>();
            foreach (var b in _down) { list.Add(Intent.Release(_player, b)); }
            _down.Clear();
            return list;
        }

        public void Forget() => _down.Clear();
    }
}
