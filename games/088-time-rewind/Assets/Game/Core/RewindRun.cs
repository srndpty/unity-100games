using System;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    public enum RunStatus
    {
        Playing,

        /// <summary>倒れて、巻き戻しかやり直しを待っている。</summary>
        Fallen,

        /// <summary>ゴールした。以後の Tick は受け付けない。</summary>
        Cleared,
    }

    [Flags]
    public enum RunEvents
    {
        None = 0,
        Jumped = 1 << 0,
        Fell = 1 << 1,
        GreenPressed = 1 << 2,
        DoorOpened = 1 << 3,
        CrumbleArmed = 1 << 4,
        CrumbleGone = 1 << 5,
        Cleared = 1 << 6,
        Rewound = 1 << 7,

        /// <summary>巻き戻そうとしたが、最古の時点で止まった。</summary>
        HistoryEnd = 1 << 8,
        Restarted = 1 << 9,
    }

    /// <summary>進む Tick の段（この順に処理する）。</summary>
    public enum TickStage
    {
        /// <summary>免疫の時刻を進め、緑の足場を動かし、乗っている自機を運ぶ。</summary>
        Immune,

        /// <summary>世界の時刻を進める（敵が動く）。崩れる床と時限扉の残り Tick を減らす。</summary>
        Timed,

        /// <summary>自機を動かす。</summary>
        Move,

        /// <summary>経路で接触を調べる：トゲ・敵・落下（倒れたら以下を飛ばす）→ 時限スイッチ・緑のスイッチ → 崩れる床に乗った。</summary>
        Contact,

        /// <summary>ゴールの扉が開いていて重なればクリア。</summary>
        Judge,
    }

    /// <summary>
    /// 1 問の進行。時限の状態は進む Tick ごとに履歴へ写し、巻き戻すと写しへ戻る。免疫の状態は写さず、
    /// 進む Tick にも巻き戻す Tick にも免疫の時刻を進める。巻き戻した後に進むと、その先の写しは捨てて上書きする（分岐はない）。
    /// 乱数は使わないので、問題・設定と操作の列だけで結果が決まる。
    /// </summary>
    public sealed class RewindRun
    {
        /// <summary>進む Tick の段の順。</summary>
        public static readonly ReadOnlyCollection<TickStage> Stages = Array.AsReadOnly(new[]
        {
            TickStage.Immune, TickStage.Timed, TickStage.Move, TickStage.Contact, TickStage.Judge,
        });

        private readonly RewindConfig _config;
        private readonly TimeLog? _log;
        private readonly Ledge[] _ledges;
        private readonly Terrain _terrain;
        private History _history;
        private TimedState _state;
        private ImmuneState _immune;
        private RunEvents _events;

        /// <summary>この進む Tick に足場で運ばれた経路（運ばれなければ動かない経路）。Tick の中だけで使い、状態には含めない。</summary>
        private Motion _carry;

        public RewindRun(Level level, RewindConfig config, TimeLog? log = null)
        {
            Level = level ?? throw new ArgumentNullException(nameof(level));
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            config.Validate();
            _config = config.Copy();
            _log = log;
            _ledges = new Ledge[level.Platforms.Count];
            _state = new TimedState(level);
            _immune = new ImmuneState(level);
            _history = new History(_config.HistoryCapacity, _state.Clone());
            _terrain = new Terrain(level, _state);
            _log?.Begin(level.Fingerprint, _config.Fingerprint());
            Record(TickKind.Restart, PlayerInput.None, 0);
        }

        private RewindRun(RewindRun source)
        {
            Level = source.Level;
            _config = source._config;
            _log = null;
            _ledges = new Ledge[source._ledges.Length];
            _state = source._state.Clone();
            _immune = source._immune.Clone();
            _history = source._history.Clone();
            _terrain = new Terrain(Level, _state);
            Status = source.Status;
            RewindTicks = source.RewindTicks;
            RewoundTicks = source.RewoundTicks;
            Restarts = source.Restarts;
        }

        public Level Level { get; }

        /// <summary>規則の設定の複製。</summary>
        public RewindConfig Config => _config.Copy();

        public RunStatus Status { get; private set; }

        /// <summary>今の時限の状態。描画はこれをそのまま読む（書き換える口は公開しない）。</summary>
        public TimedState State => _state;

        public ImmuneState Immune => _immune;

        public Player Player => _state.Player;

        public long WorldTick => _state.WorldTick;

        public long ImmuneTick => _immune.ImmuneTick;

        /// <summary>巻き戻しに使った Tick の数。</summary>
        public long RewindTicks { get; private set; }

        /// <summary>巻き戻した世界の Tick の数。</summary>
        public long RewoundTicks { get; private set; }

        public int Restarts { get; private set; }

        public bool GoalOpen => _immune.AllPressed;

        public int HistoryCount => _history.Count;

        public int HistoryCapacity => _history.Capacity;

        public bool AtOldest => _history.AtOldest;

        public long OldestTick => _history.OldestTick;

        /// <summary>あふれて捨てた写しの数。</summary>
        public long HistoryDropped => _history.Dropped;

        public Box PlatformBox(int index) => Level.Platforms[index].At(_immune.ImmuneTick);

        public Box WalkerBox(int index) => Level.Walkers[index].At(_state.WorldTick);

        /// <summary>同じ状態の複製（ログはつながず、取り出していない出来事も写さない）。</summary>
        public RewindRun Clone() => new(this);

        /// <summary>1 Tick 進める。<paramref name="rewind"/> なら巻き戻す（入力は使わない）。</summary>
        public TickKind Tick(PlayerInput input, bool rewind)
        {
            if (Status == RunStatus.Cleared)
            {
                Record(TickKind.Ignored, PlayerInput.None, 0);
                return TickKind.Ignored;
            }

            if (rewind)
            {
                Rewind();
                Record(TickKind.Rewind, PlayerInput.None, 0);
                return TickKind.Rewind;
            }

            if (Status == RunStatus.Fallen)
            {
                Record(TickKind.Wait, PlayerInput.None, 0);
                return TickKind.Wait;
            }

            var pressed = Forward(input);
            _history.Push(_state.Clone());
            Record(TickKind.Forward, input, pressed);
            return TickKind.Forward;
        }

        /// <summary>問題を始めからやり直す。緑のスイッチも戻り、履歴も捨てる。クリアの後は受け付けない。</summary>
        public bool Restart()
        {
            if (Status == RunStatus.Cleared) { return false; }
            _state = new TimedState(Level);
            _immune = new ImmuneState(Level);
            _history = new History(_config.HistoryCapacity, _state.Clone());
            _terrain.Use(_state);
            Status = RunStatus.Playing;
            Restarts++;
            _events |= RunEvents.Restarted;
            Record(TickKind.Restart, PlayerInput.None, 0);
            return true;
        }

        public RunEvents TakeEvents()
        {
            var events = _events;
            _events = RunEvents.None;
            return events;
        }

        /// <summary>
        /// 状態のハッシュ。以後を決めるもの（問題・設定・時限・免疫・履歴の写し・状態・数）を全て含む。
        /// </summary>
        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(Level.Index);
            hash.Mix(Level.Fingerprint);
            _config.MixInto(ref hash);
            hash.Mix((int)Status);
            hash.Mix(RewindTicks);
            hash.Mix(RewoundTicks);
            hash.Mix(Restarts);
            _state.MixInto(ref hash);
            _immune.MixInto(ref hash);
            _history.MixInto(ref hash);
            return hash.Value;
        }

        private void Rewind()
        {
            RewindTicks++;
            _immune.ImmuneTick++;
            var steps = 0;
            while (steps < _config.RewindSpeed && _history.StepBack())
            {
                steps++;
            }

            if (steps > 0)
            {
                _state = _history.CopyNewest();
                _terrain.Use(_state);
                RewoundTicks += steps;
                _events |= RunEvents.Rewound;
            }

            if (steps < _config.RewindSpeed)
            {
                _events |= RunEvents.HistoryEnd;
            }

            Status = _state.Fallen ? RunStatus.Fallen : RunStatus.Playing;
        }

        /// <summary>進む Tick。押された緑のスイッチをビットで返す。</summary>
        private int Forward(PlayerInput input)
        {
            var pressed = 0;
            foreach (var stage in Stages)
            {
                switch (stage)
                {
                    case TickStage.Immune:
                        StepImmune();
                        break;
                    case TickStage.Timed:
                        StepTimed();
                        break;
                    case TickStage.Move:
                        if (_state.Player.Step(_terrain, _config, input, _ledges)) { _events |= RunEvents.Jumped; }
                        break;
                    case TickStage.Contact:
                        pressed = Contact();
                        break;
                    case TickStage.Judge:
                        Judge();
                        break;
                }
            }

            return pressed;
        }

        private void StepImmune()
        {
            var player = _state.Player;
            var before = _immune.ImmuneTick;
            _immune.ImmuneTick++;
            var carried = false;
            _carry = new Motion(player.Body, player.Body, player.Body);
            for (var i = 0; i < _ledges.Length; i++)
            {
                var mover = Level.Platforms[i];
                var ledge = new Ledge(mover.At(before), mover.At(_immune.ImmuneTick));
                _ledges[i] = ledge;

                // 乗っている足場に運ばれる（重なった足場が 2 つあっても運ぶのは番号の小さい方だけ）。
                if (!carried && player.VelocityY <= 0 && Ledge.Supports(ledge.Before, player.Body))
                {
                    _carry = player.Carry(_terrain, ledge.After.X - ledge.Before.X, ledge.After.Y - ledge.Before.Y);
                    carried = true;
                }
            }
        }

        private void StepTimed()
        {
            _state.WorldTick++;
            for (var i = 0; i < _state.CrumbleCount; i++)
            {
                var value = _state.CrumbleAt(i);
                if (value > 0)
                {
                    value--;
                    _state.SetCrumble(i, value == 0 ? TimedState.Gone : value);
                    if (value == 0) { _events |= RunEvents.CrumbleGone; }
                }
            }

            if (_state.DoorTimer > 0)
            {
                // 自機が扉のマスに重なっている間は閉じない（閉じて自機を挟まない）。
                var timer = _state.DoorTimer - 1;
                if (timer == 0 && Touches(_state.Player.Body, TileKind.Door, TileBoxKind.Full))
                {
                    timer = 1;
                }

                _state.DoorTimer = timer;
            }
        }

        private int Contact()
        {
            var player = _state.Player;
            var motion = player.LastMotion;
            var carry = _carry;
            if (TouchesPath(carry, TileKind.Spike, TileBoxKind.Spike) || TouchesPath(motion, TileKind.Spike, TileBoxKind.Spike))
            {
                Fall(DeathCause.Spike);
                return 0;
            }

            for (var i = 0; i < Level.Walkers.Count; i++)
            {
                // 段の順：足場に運ばれる（Immune）→ 敵が動く（Timed）→ 自機が動く（Move）。
                // 運ばれた経路が動く前の敵に重なる、敵が通った範囲が運ばれた後（動く前）の自機に重なる、
                // 自機の経路が動いた後の敵に重なる、のどれかなら当たり。
                var mover = Level.Walkers[i];
                var before = mover.At(_state.WorldTick - 1);
                var after = mover.At(_state.WorldTick);
                var swept = Box.Span(before, after);
                if (before.Overlaps(carry.HorizontalSweep) || before.Overlaps(carry.VerticalSweep) ||
                    swept.Overlaps(motion.Start) || after.Overlaps(motion.HorizontalSweep) || after.Overlaps(motion.VerticalSweep))
                {
                    Fall(DeathCause.Walker);
                    return 0;
                }
            }

            if (player.Body.Top <= 0)
            {
                Fall(DeathCause.Fall);
                return 0;
            }

            if (TouchesPath(carry, TileKind.TimedSwitch, TileBoxKind.Plate) || TouchesPath(motion, TileKind.TimedSwitch, TileBoxKind.Plate))
            {
                if (!_state.DoorOpen) { _events |= RunEvents.DoorOpened; }
                _state.DoorTimer = _config.DoorOpenTicks;
            }

            var pressed = 0;
            void Press(int col, int row)
            {
                var index = Level.IndexAt(col, row);
                if (_immune.Press(index))
                {
                    pressed |= 1 << index;
                }
            }

            // 運ばれた経路と自分で動いた経路の両方で触れたスイッチも、押されるのは 1 回だけ（2 回目の Press は false）。
            ForEachTile(carry, TileKind.GreenSwitch, TileBoxKind.Plate, Press);
            ForEachTile(motion, TileKind.GreenSwitch, TileBoxKind.Plate, Press);
            if (pressed != 0) { _events |= RunEvents.GreenPressed; }

            if (player.Grounded)
            {
                var body = player.Body;
                var row = Units.FloorDiv(body.Bottom - 1, Units.Tile);
                var from = Units.FloorDiv(body.Left, Units.Tile);
                var to = Units.FloorDiv(body.Right - 1, Units.Tile);
                for (var col = from; col <= to; col++)
                {
                    if (Level.TileAt(col, row) != TileKind.Crumble) { continue; }
                    var index = Level.IndexAt(col, row);
                    if (_state.CrumbleAt(index) == TimedState.Intact && body.Bottom == (row + 1) * Units.Tile)
                    {
                        _state.SetCrumble(index, _config.CrumbleTicks);
                        _events |= RunEvents.CrumbleArmed;
                    }
                }
            }

            return pressed;
        }

        private void Judge()
        {
            if (_state.Fallen || !GoalOpen) { return; }
            if (Touches(_state.Player.Body, TileKind.Goal, TileBoxKind.Full))
            {
                Status = RunStatus.Cleared;
                _events |= RunEvents.Cleared;
            }
        }

        private void Fall(DeathCause cause)
        {
            _state.Fallen = true;
            _state.Cause = cause;
            Status = RunStatus.Fallen;
            _events |= RunEvents.Fell;
        }

        private enum TileBoxKind
        {
            Full,
            Spike,
            Plate,
        }

        private static Box TileBox(TileBoxKind kind, int col, int row) => kind switch
        {
            TileBoxKind.Spike => Level.SpikeBox(col, row),
            TileBoxKind.Plate => Level.PlateBox(col, row),
            _ => Level.TileBox(col, row),
        };

        private bool TouchesPath(Motion motion, TileKind kind, TileBoxKind boxKind)
        {
            return Touches(motion.HorizontalSweep, kind, boxKind) || Touches(motion.VerticalSweep, kind, boxKind);
        }

        private bool Touches(Box area, TileKind kind, TileBoxKind boxKind)
        {
            var found = false;
            ForEachTile(area, kind, boxKind, (_, _) => found = true);
            return found;
        }

        private void ForEachTile(Motion motion, TileKind kind, TileBoxKind boxKind, Action<int, int> action)
        {
            // 横の区間と縦の区間の両方で触れたマスも 1 回だけ数える。
            var area = Box.Span(motion.HorizontalSweep, motion.VerticalSweep);
            var from = Units.FloorDiv(area.Left, Units.Tile);
            var to = Units.FloorDiv(area.Right - 1, Units.Tile);
            var bottom = Units.FloorDiv(area.Bottom, Units.Tile);
            var top = Units.FloorDiv(area.Top - 1, Units.Tile);
            for (var row = bottom; row <= top; row++)
            {
                for (var col = from; col <= to; col++)
                {
                    if (Level.TileAt(col, row) != kind) { continue; }
                    var box = TileBox(boxKind, col, row);
                    if (box.Overlaps(motion.HorizontalSweep) || box.Overlaps(motion.VerticalSweep))
                    {
                        action(col, row);
                    }
                }
            }
        }

        private void ForEachTile(Box area, TileKind kind, TileBoxKind boxKind, Action<int, int> action)
        {
            var from = Units.FloorDiv(area.Left, Units.Tile);
            var to = Units.FloorDiv(area.Right - 1, Units.Tile);
            var bottom = Units.FloorDiv(area.Bottom, Units.Tile);
            var top = Units.FloorDiv(area.Top - 1, Units.Tile);
            for (var row = bottom; row <= top; row++)
            {
                for (var col = from; col <= to; col++)
                {
                    if (Level.TileAt(col, row) == kind && TileBox(boxKind, col, row).Overlaps(area))
                    {
                        action(col, row);
                    }
                }
            }
        }

        private void Record(TickKind kind, PlayerInput input, int pressed)
        {
            _log?.Add(new LogEntry(kind, input, _state.WorldTick, _immune.ImmuneTick, _state.Hash(), _immune.Hash(), pressed));
        }
    }
}
