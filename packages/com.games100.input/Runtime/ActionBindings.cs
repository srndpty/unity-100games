using System;

namespace Games100.Input
{
    /// <summary>1 つの操作の押下を割り当て番号（0〜31）ごとに記録する。配列要素を直接更新する。</summary>
    public struct ActionBindings
    {
        private uint _down;
        private uint _active;

        /// <summary>無効な間も押下を記録し、最初の有効キーを押したときだけ true を返す。</summary>
        public bool Press(int key, bool enabled)
        {
            var bit = Bit(key);
            if ((_down & bit) != 0) { return false; }
            _down |= bit;
            if (!enabled) { return false; }

            var first = _active == 0;
            _active |= bit;
            return first;
        }

        /// <summary>指定キーだけを離し、最後の有効キーが離れたときだけ true を返す。</summary>
        public bool Release(int key)
        {
            var bit = Bit(key);
            _down &= ~bit;
            var wasActive = _active != 0;
            _active &= ~bit;
            return wasActive && _active == 0;
        }

        /// <summary>保持を無効にする。押下済みのキーは離すまで無効のまま。</summary>
        public void Invalidate() => _active = 0;

        /// <summary>フォーカス喪失などで物理押下も忘れる。</summary>
        public void Reset() => this = default;

        private static uint Bit(int key)
        {
            if (key < 0 || key >= 32) { throw new ArgumentOutOfRangeException(nameof(key)); }
            return 1u << key;
        }
    }
}
