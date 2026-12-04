using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 席の予約表。予約の唯一の情報源で、住人は予約を内部に持たず毎回ここから読む（062・068）。
    /// 1 つの席には 1 人だけ。予約は行動を始めるときに <see cref="TryReserve"/> で取り、行動の終わりに <see cref="ReleaseOwner"/> で全て返す。
    /// </summary>
    public sealed class Reservations
    {
        private readonly int[] _owner;

        internal Reservations(int seatCount)
        {
            _owner = new int[seatCount];
            Array.Fill(_owner, -1);
        }

        private Reservations(int[] owner) => _owner = (int[])owner.Clone();

        public int SeatCount => _owner.Length;

        /// <summary>席を予約している住人（なければ −1）。</summary>
        public int OwnerOf(int seat) => _owner[seat];

        public bool IsFree(int seat) => _owner[seat] < 0;

        /// <summary>住人が予約している席（なければ −1。1 人は同時に 1 席まで）。</summary>
        public int SeatOf(int owner)
        {
            for (var s = 0; s < _owner.Length; s++)
            {
                if (_owner[s] == owner) { return s; }
            }

            return -1;
        }

        /// <summary>空いていれば取る。他の人の席・既に何かを予約している住人は false で何も変えない。</summary>
        internal bool TryReserve(int owner, int seat)
        {
            if (_owner[seat] >= 0 || SeatOf(owner) >= 0) { return false; }
            _owner[seat] = owner;
            return true;
        }

        /// <summary>住人の予約を全て返す（なければ何もしない。二度呼んでも同じ）。返した数。</summary>
        internal int ReleaseOwner(int owner)
        {
            var n = 0;
            for (var s = 0; s < _owner.Length; s++)
            {
                if (_owner[s] != owner) { continue; }
                _owner[s] = -1;
                n++;
            }

            return n;
        }

        internal Reservations Clone() => new(_owner);

        internal void Mix(ref StateHash h)
        {
            foreach (var o in _owner) { h.Mix(o); }
        }
    }
}
