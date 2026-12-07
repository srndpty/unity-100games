using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>扉の状態。</summary>
    public enum DoorState
    {
        Closed,
        Open,

        /// <summary>鍵がかかっている（鍵の扉の始めの状態）。</summary>
        Locked,
    }

    /// <summary>視線を遮るマスを答える口。<see cref="LineOfSight"/> が読む。</summary>
    public interface ISightGrid
    {
        bool BlocksSight(int column, int row);
    }

    /// <summary>経路の探索が読む口。歩けるか（その体にとって）と、変わったら増える版。</summary>
    public interface IPassage
    {
        MansionMap Map { get; }

        /// <summary>扉の開閉などで歩ける所が変わるたびに増える。経路の作り直しの目印。</summary>
        int Version { get; }

        bool Passable(Cell cell);
    }

    /// <summary>
    /// 扉の開閉と鍵の状態（試合とともに変わる）。壁と、開いていない扉が移動と視線を遮る。音は壁だけが遮り、閉じた扉は弱める。
    /// 開閉・解錠のたびに <see cref="Version"/> が増える（経路の作り直しと描画のキャッシュの目印）。
    /// </summary>
    internal sealed class DoorSet : ISolidGrid, ISightGrid
    {
        private readonly DoorState[] _states;

        public DoorSet(MansionMap map)
        {
            Map = map ?? throw new ArgumentNullException(nameof(map));
            _states = new DoorState[map.Doors.Count];
            for (var i = 0; i < _states.Length; i++)
            {
                _states[i] = map[map.Doors[i]] == TileKind.LockedDoor ? DoorState.Locked : DoorState.Closed;
            }

            WanderPassage = new Passage(this, false);
            StalkerPassage = new Passage(this, true);
        }

        private DoorSet(DoorSet source)
        {
            Map = source.Map;
            _states = (DoorState[])source._states.Clone();
            Version = source.Version;
            WanderPassage = new Passage(this, false);
            StalkerPassage = new Passage(this, true);
        }

        public MansionMap Map { get; }

        public int Count => _states.Length;

        public int Version { get; private set; }

        /// <summary>開いた扉だけを通る（徘徊者とプレイヤーの経路）。</summary>
        public IPassage WanderPassage { get; }

        /// <summary>閉じた扉も通る（開けて通る追跡者の経路）。鍵の扉は通らない。</summary>
        public IPassage StalkerPassage { get; }

        public DoorState this[int index] => _states[index];

        public DoorSet Clone() => new(this);

        /// <summary>そのマスの扉の状態（扉でなければ null）。</summary>
        public DoorState? StateAt(Cell cell)
        {
            var index = Map.DoorIndexOf(cell);
            return index < 0 ? (DoorState?)null : _states[index];
        }

        /// <summary>壁か、開いていない扉か。</summary>
        public bool IsSolid(int column, int row)
        {
            if (Map.IsWall(column, row)) { return true; }
            var index = Map.DoorIndexOf(new Cell(column, row));
            return index >= 0 && _states[index] != DoorState.Open;
        }

        public bool BlocksSight(int column, int row) => IsSolid(column, row);

        /// <summary>閉じた（鍵のかかった）扉のマスか。音を弱める。</summary>
        public bool Muffles(Cell cell)
        {
            var index = Map.DoorIndexOf(cell);
            return index >= 0 && _states[index] != DoorState.Open;
        }

        public void Open(int index) => Set(index, DoorState.Open);

        public void Close(int index) => Set(index, DoorState.Closed);

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(Version);
            foreach (var state in _states) { hash.Mix((int)state); }
        }

        private void Set(int index, DoorState state)
        {
            if (_states[index] == state) { return; }
            _states[index] = state;
            Version++;
        }

        private sealed class Passage : IPassage
        {
            private readonly DoorSet _doors;
            private readonly bool _throughClosed;

            public Passage(DoorSet doors, bool throughClosed)
            {
                _doors = doors;
                _throughClosed = throughClosed;
            }

            public MansionMap Map => _doors.Map;

            public int Version => _doors.Version;

            public bool Passable(Cell cell)
            {
                if (!_doors.Map.Contains(cell) || _doors.Map[cell] == TileKind.Wall) { return false; }
                var state = _doors.StateAt(cell);
                return state == null || state == DoorState.Open || (_throughClosed && state == DoorState.Closed);
            }
        }
    }
}
