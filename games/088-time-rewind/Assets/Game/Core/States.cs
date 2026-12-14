using System;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    public enum DeathCause
    {
        None,
        Spike,
        Walker,
        Fall,
    }

    /// <summary>
    /// 自機と時限物の状態。巻き戻しの写し（スナップショット）の単位で、履歴は 1 Tick ごとにこれを 1 つ持つ。
    /// 巡回する敵の位置は世界の時刻だけで決まるので、時刻を持てば敵も戻る。
    /// </summary>
    public sealed class TimedState
    {
        /// <summary>崩れる床の値：まだ乗っていない。</summary>
        public const int Intact = 0;

        /// <summary>崩れる床の値：消えた。正の値は消えるまでの残り Tick。</summary>
        public const int Gone = -1;

        private readonly int[] _crumbles;

        public TimedState(Level level)
        {
            if (level == null) { throw new ArgumentNullException(nameof(level)); }
            Player = new Player(level.StartBox);
            _crumbles = new int[level.CrumbleCount];
        }

        private TimedState(TimedState source)
        {
            WorldTick = source.WorldTick;
            Player = source.Player.Clone();
            _crumbles = (int[])source._crumbles.Clone();
            DoorTimer = source.DoorTimer;
            Fallen = source.Fallen;
            Cause = source.Cause;
        }

        /// <summary>世界の時刻。進むと +1、巻き戻すと写しの値に戻る。</summary>
        public long WorldTick { get; internal set; }

        public Player Player { get; private set; }

        /// <summary>時限扉が開いている残り Tick（0 なら閉じている）。</summary>
        public int DoorTimer { get; internal set; }

        /// <summary>倒れているか。倒れたら時間が止まり、巻き戻しかやり直しを待つ。</summary>
        public bool Fallen { get; internal set; }

        public DeathCause Cause { get; internal set; }

        public bool DoorOpen => DoorTimer > 0;

        /// <summary>崩れる床の状態（<see cref="Intact"/>・残り Tick・<see cref="Gone"/>）。</summary>
        public ReadOnlyCollection<int> Crumbles => Array.AsReadOnly(_crumbles);

        public int CrumbleAt(int index) => _crumbles[index];

        internal void SetCrumble(int index, int value) => _crumbles[index] = value;

        internal int CrumbleCount => _crumbles.Length;

        public TimedState Clone() => new(this);

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(WorldTick);
            hash.Mix(DoorTimer);
            hash.Mix(Fallen);
            hash.Mix((int)Cause);
            Player.MixInto(ref hash);
            hash.Mix(_crumbles.Length);
            foreach (var c in _crumbles) { hash.Mix(c); }
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            MixInto(ref hash);
            return hash.Value;
        }
    }

    /// <summary>
    /// 時間免疫物の状態。巻き戻しの写しに含めない。免疫の時刻は進む Tick にも巻き戻す Tick にも +1 する。
    /// 緑の足場の位置は免疫の時刻だけで決まり、緑のスイッチは一度押されたら（やり直すまで）押されたまま。
    /// </summary>
    public sealed class ImmuneState
    {
        private readonly bool[] _pressed;

        public ImmuneState(Level level)
        {
            if (level == null) { throw new ArgumentNullException(nameof(level)); }
            _pressed = new bool[level.GreenCount];
        }

        private ImmuneState(ImmuneState source)
        {
            ImmuneTick = source.ImmuneTick;
            _pressed = (bool[])source._pressed.Clone();
        }

        public long ImmuneTick { get; internal set; }

        public ReadOnlyCollection<bool> Pressed => Array.AsReadOnly(_pressed);

        public int GreenCount => _pressed.Length;

        public bool IsPressed(int index) => _pressed[index];

        /// <summary>全ての緑のスイッチが押されているか（緑のスイッチがない問では常に true）。</summary>
        public bool AllPressed => Array.TrueForAll(_pressed, p => p);

        /// <summary>押す。既に押されていれば false。</summary>
        internal bool Press(int index)
        {
            if (_pressed[index]) { return false; }
            _pressed[index] = true;
            return true;
        }

        public ImmuneState Clone() => new(this);

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(ImmuneTick);
            hash.Mix(_pressed.Length);
            foreach (var p in _pressed) { hash.Mix(p); }
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            MixInto(ref hash);
            return hash.Value;
        }
    }

    /// <summary>
    /// ある時限の状態での地形。壁・残っている崩れる床・閉じた時限扉が固体。左右の外は壁、上下の外は空き。
    /// 緑の足場は固体ではない（上からだけ乗れる足場として自機が別に扱う）。
    /// </summary>
    public sealed class Terrain : ISolidGrid
    {
        private readonly Level _level;
        private TimedState _state;

        public Terrain(Level level, TimedState state)
        {
            _level = level ?? throw new ArgumentNullException(nameof(level));
            _state = state ?? throw new ArgumentNullException(nameof(state));
        }

        internal void Use(TimedState state) => _state = state;

        public bool IsSolid(int column, int row)
        {
            if (column < 0 || column >= _level.Width) { return true; }
            switch (_level.TileAt(column, row))
            {
                case TileKind.Solid:
                    return true;
                case TileKind.Crumble:
                    return _state.CrumbleAt(_level.IndexAt(column, row)) != TimedState.Gone;
                case TileKind.Door:
                    return !_state.DoorOpen;
                default:
                    return false;
            }
        }
    }
}
