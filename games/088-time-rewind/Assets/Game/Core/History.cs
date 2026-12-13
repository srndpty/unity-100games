using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 時限の状態の写しを 1 Tick ごとに持つ、容量固定のリングバッファ。最も新しい写しが今の時点。
    /// あふれたら最も古い写しを捨て（例外にしない）、戻れるのは残っている最古の写しまで。
    /// 積む写しは呼び出し側が手放したもの（以後書き換えない）とし、取り出すときは複製を返す。
    /// </summary>
    public sealed class History
    {
        private readonly TimedState[] _states;
        private readonly uint[] _hashes;
        private int _head;

        public History(int capacity, TimedState initial)
        {
            if (capacity < 1 || capacity > RewindConfig.MaxHistoryCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), capacity, $"1〜{RewindConfig.MaxHistoryCapacity} にしてください。");
            }

            if (initial == null) { throw new ArgumentNullException(nameof(initial)); }
            _states = new TimedState[capacity];
            _hashes = new uint[capacity];
            Push(initial);
        }

        private History(History source)
        {
            _states = (TimedState[])source._states.Clone();
            _hashes = (uint[])source._hashes.Clone();
            _head = source._head;
            Count = source.Count;
            Dropped = source.Dropped;
        }

        public int Capacity => _states.Length;

        /// <summary>持っている写しの数（1 以上）。</summary>
        public int Count { get; private set; }

        /// <summary>あふれて捨てた写しの数（累計）。</summary>
        public long Dropped { get; private set; }

        /// <summary>これ以上戻れないか。</summary>
        public bool AtOldest => Count == 1;

        public long NewestTick => Newest.WorldTick;

        public long OldestTick => _states[Index(Count - 1)].WorldTick;

        public uint NewestHash => _hashes[_head];

        private TimedState Newest => _states[_head];

        /// <summary>写しを積む。満杯なら最も古いものを捨てる。</summary>
        public void Push(TimedState state)
        {
            if (state == null) { throw new ArgumentNullException(nameof(state)); }
            if (Count > 0)
            {
                _head = (_head + 1) % _states.Length;
            }

            if (Count == _states.Length)
            {
                Dropped++;
            }
            else
            {
                Count++;
            }

            _states[_head] = state;
            _hashes[_head] = state.Hash();
        }

        /// <summary>最も新しい写しを捨てて 1 つ戻る。戻れなければ（最古なら）false で何も変えない。</summary>
        public bool StepBack()
        {
            if (AtOldest) { return false; }
            _states[_head] = null!;
            _head = (_head - 1 + _states.Length) % _states.Length;
            Count--;
            return true;
        }

        /// <summary>今の時点の写しの複製。</summary>
        public TimedState CopyNewest() => Newest.Clone();

        /// <summary>新しい方から <paramref name="age"/> 番目（0 が今）の写しのハッシュ。</summary>
        public uint HashAt(int age)
        {
            if (age < 0 || age >= Count) { throw new ArgumentOutOfRangeException(nameof(age)); }
            return _hashes[Index(age)];
        }

        /// <summary>新しい方から <paramref name="age"/> 番目の写しの複製。</summary>
        public TimedState CopyAt(int age)
        {
            if (age < 0 || age >= Count) { throw new ArgumentOutOfRangeException(nameof(age)); }
            return _states[Index(age)].Clone();
        }

        /// <summary>持っている写しを全て混ぜる（以後の巻き戻しの結果が履歴で決まるため）。</summary>
        public void MixInto(ref StateHash hash)
        {
            hash.Mix(Count);
            for (var age = 0; age < Count; age++)
            {
                hash.Mix(_hashes[Index(age)]);
            }
        }

        /// <summary>複製。写しは書き換えないので共有する。</summary>
        public History Clone() => new(this);

        private int Index(int age) => (_head - age + _states.Length) % _states.Length;
    }
}
