using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,
        Select,
        Play,
        Paused,
        Result,
    }

    public enum FlowKey
    {
        Up,
        Down,
        Left,
        Right,
        Undo,
        Restart,
        Confirm,
        Back,
    }

    /// <summary>効果音と演出のための出来事。描画側が <see cref="RuleFlow.TakeEvents"/> で取り出す。</summary>
    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Moved,
        Blocked,
        Undo,
        Restart,
        RulesChanged,
        Destroyed,
        Transformed,
        Won,
        Stuck,
    }

    public enum PuzzleOp
    {
        Move,
        Undo,
        Restart,
    }

    /// <summary>Flow が問題に当てた操作の記録（操縦役が送った操作の照合に使う）。</summary>
    public readonly struct OpRecord
    {
        public OpRecord(long tick, int round, PuzzleOp op, Direction direction, bool accepted, MoveResult result)
        {
            Tick = tick;
            Round = round;
            Op = op;
            Direction = direction;
            Accepted = accepted;
            Result = result;
        }

        public long Tick { get; }

        /// <summary>問題を始めるたびに増える番号。</summary>
        public int Round { get; }

        public PuzzleOp Op { get; }
        public Direction Direction { get; }
        public bool Accepted { get; }
        public MoveResult Result { get; }
    }

    /// <summary>
    /// 画面遷移とユースケース。キーの押下・解放に発生時刻を付けて受け取り、60 Hz の Tick に割り当てて当てる。
    /// 規則は押した Tick に解き、描画は滑る演出だけを後から見せる。
    /// </summary>
    public sealed class RuleFlow
    {
        public const int FrameTickLimit = 8;
        public const int PendingLimit = 64;
        public const int TitleItems = 2;
        public const int PauseItems = 3;
        public const int ResultItems = 3;
        public const int SelectColumns = 5;

        private const int KeyCount = 8;
        private const int NoClick = -1;

        private readonly List<Input> _queue = new();
        // 操作ごとに、押している物理キー（入力層が付けた番号）のビット。全て離れたら操作の解放。
        private readonly uint[] _held = new uint[KeyCount];
        private readonly bool[] _stale = new bool[KeyCount];
        private readonly List<FlowKey> _repeatOrder = new();
        private readonly List<FlowEvent> _events = new();
        private readonly List<OpRecord> _log = new();
        private readonly bool[] _cleared;
        private readonly int[] _best;
        private double _origin;
        private int _repeatCountdown;
        private bool _repeatFresh;
        private int _winTimer = -1;

        public RuleFlow(LevelBook levels, WordBook words, FlowSettings settings)
        {
            Levels = levels ?? throw new ArgumentNullException(nameof(levels));
            Words = words ?? throw new ArgumentNullException(nameof(words));
            Settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Validated();
            _cleared = new bool[levels.Count];
            _best = new int[levels.Count];
            Log = _log.AsReadOnly();
        }

        public LevelBook Levels { get; }
        public WordBook Words { get; }
        public FlowSettings Settings { get; }

        public FlowScreen Screen { get; private set; }

        /// <summary>画面が変わるたびに増える。</summary>
        public int ScreenVersion { get; private set; }

        /// <summary>タイトル・一覧・一時停止・結果の画面のカーソル。</summary>
        public int Cursor { get; private set; }

        public Puzzle? Puzzle { get; private set; }
        public int LevelIndex { get; private set; }

        /// <summary>問題を始めるたびに増える番号（同じ問題のやり直しでも増える）。</summary>
        public int Round { get; private set; }

        public long Tick { get; private set; }

        /// <summary>盤の演出の時計。一時停止の間は進まない（停止画面の後ろで滑る・消える演出が進まず、再開すると残りから進む）。</summary>
        public long BoardTick { get; private set; }

        /// <summary>盤が最後に変わった盤の時計（<see cref="BoardTick"/>）と、その直前の盤（滑る演出用）。</summary>
        public long ChangeTick { get; private set; } = long.MinValue / 2;

        public Board? PreviousBoard { get; private set; }

        public ReadOnlyCollection<OpRecord> Log { get; }

        public bool IsCleared(int level) => _cleared[level];

        /// <summary>この起動の中での最少手数（解いていなければ 0）。</summary>
        public int BestMoves(int level) => _best[level];

        public int ClearedCount
        {
            get
            {
                int n = 0;
                foreach (bool c in _cleared) { if (c) { n++; } }
                return n;
            }
        }

        /// <summary>結果の画面で「次の問題」を選べるか。</summary>
        public bool HasNextLevel => LevelIndex + 1 < Levels.Count;

        /// <summary>時計を <paramref name="now"/> から始める。溜まった入力と押している状態は捨てる。</summary>
        public void Start(double now)
        {
            _origin = now;
            Tick = 0;
            _queue.Clear();
            ClearHeld();
        }

        /// <summary>1 つの操作に割り当てられる物理キーの数の上限（<see cref="Key"/> の <c>source</c> は 0 以上これ未満）。</summary>
        public const int MaxKeySources = 32;

        /// <summary>
        /// 物理キー <paramref name="source"/>（入力層が付けた番号）の押下・解放。時刻の順でなくてもよい（当てるときに並べる）。溜まりすぎた押下は捨てる。
        /// 同じ操作の物理キーは別々に押している状態を持ち、全て離れたときに操作を離したとみなす。画面が変わって押したままのキーが
        /// 効かなくなっても、別の物理キーの新しい押下は効く。
        /// 押下は受け取った時点の画面の版を持ち、当てる時に画面が変わっていたら効かせない（押し直すまで繰り返さない）。
        /// どのフレームで当てても同じ結果になる。解放は画面に依らず必ず当てる。
        /// </summary>
        public void Key(double time, FlowKey key, bool down, int source = 0)
        {
            if (!double.IsFinite(time) || source < 0 || source >= MaxKeySources) { return; }
            if (down && _queue.Count >= PendingLimit) { return; }

            int index = _queue.Count;
            while (index > 0 && time < _queue[index - 1].Time) { index--; }
            _queue.Insert(index, new Input(time, key, down, NoClick, ScreenVersion, source));
        }

        /// <summary>
        /// 画面の項目（タイトル・遊び方・一時停止・結果のボタン、一覧の札）のクリック。押した時刻と、押した時に描かれていた
        /// 画面の版（<see cref="ScreenVersion"/>）を渡す。当てる時に画面が変わっていたら捨てる（前の画面で押したクリックを次の画面に当てない）。
        /// </summary>
        public void Click(double time, int screenVersion, int item)
        {
            if (!double.IsFinite(time) || item < 0 || _queue.Count >= PendingLimit) { return; }
            int index = _queue.Count;
            while (index > 0 && time < _queue[index - 1].Time) { index--; }
            _queue.Insert(index, new Input(time, FlowKey.Confirm, false, item, screenVersion, 0));
        }

        /// <summary>まだ当てていないクリックを捨てる（フォーカスを取り戻すためのクリック）。キーの入力は残す。</summary>
        public void DropPendingClicks() => _queue.RemoveAll(input => input.IsClick);

        /// <summary>フォーカスを失った：まだ当てていない入力と、押している状態を全て捨てる。</summary>
        public void FocusLost()
        {
            _queue.Clear();
            ClearHeld();
        }

        /// <summary><paramref name="now"/> までの Tick を進める。1 フレームの Tick は上限まで、超えた区間の押下は捨てて押している状態だけを追う。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            double due = Math.Floor(((now - _origin) * FlowSettings.TickRate) - Tick);
            if (due > FrameTickLimit)
            {
                _origin += (due - FrameTickLimit) / FlowSettings.TickRate;
                Consume(_origin + (Tick / (double)FlowSettings.TickRate), skipping: true);
            }

            for (int i = 0; i < FrameTickLimit; i++)
            {
                double deadline = _origin + ((Tick + 1) / (double)FlowSettings.TickRate);
                if (deadline > now) { break; }
                Consume(deadline, skipping: false);
                StepTick();
                EndTick();
            }
        }

        /// <summary>撮影・テスト用：入力を当てて 1 Tick だけ進める（実時間を使わない）。</summary>
        public void StepOneTick()
        {
            Consume(_origin + ((Tick + 1) / (double)FlowSettings.TickRate), skipping: false);
            StepTick();
            EndTick();
        }

        /// <summary>今の Tick の時刻（入力を Tick に合わせて送るテスト・撮影用）。</summary>
        public double TimeOf(long tick) => _origin + (tick / (double)FlowSettings.TickRate);

        /// <summary>滑る演出の進み具合（0〜1）。<paramref name="now"/> が null なら Tick の境目の値（撮影用）。</summary>
        public float SlideProgress(double? now)
        {
            if (Settings.SlideTicks == 0) { return 1f; }
            // Tick の間の端数は、盤の時計が進んでいる間だけ足す。
            double fraction = now.HasValue && Screen != FlowScreen.Paused
                ? Math.Min(1.0, Math.Max(0.0, ((now.Value - _origin) * FlowSettings.TickRate) - Tick))
                : 0.0;
            double p = (BoardTick + fraction - ChangeTick) / Settings.SlideTicks;
            return p <= 0 ? 0f : p >= 1 ? 1f : (float)p;
        }

        public IReadOnlyList<FlowEvent> TakeEvents()
        {
            var copy = _events.ToArray();
            _events.Clear();
            return copy;
        }

        private void Consume(double until, bool skipping)
        {
            int n = 0;
            while (n < _queue.Count && _queue[n].Time <= until)
            {
                var input = _queue[n++];
                if (input.IsClick)
                {
                    if (!skipping && input.ScreenVersion == ScreenVersion) { Clicked(input.ClickItem); }
                    continue;
                }

                int k = (int)input.Key;
                uint bit = 1u << input.Source;
                if (!input.Down)
                {
                    if ((_held[k] & bit) == 0) { continue; }
                    _held[k] &= ~bit;
                    if (_held[k] != 0) { continue; }
                    _stale[k] = false;
                    Released(input.Key);
                    continue;
                }

                if ((_held[k] & bit) != 0) { continue; }
                bool wasHeld = _held[k] != 0;
                _held[k] |= bit;
                if (skipping || input.ScreenVersion != ScreenVersion)
                {
                    // 前の画面の押下：効かせない。この操作を他のキーで押していなければ、押し直すまで繰り返さない。
                    if (!wasHeld) { _stale[k] = true; }
                    continue;
                }

                _stale[k] = false;
                Pressed(input.Key);
            }

            _queue.RemoveRange(0, n);
        }

        private static bool Repeats(FlowKey key) => key != FlowKey.Confirm && key != FlowKey.Back && key != FlowKey.Restart;

        /// <summary>項目のクリック：その項目にカーソルを合わせて決定する。範囲外・選べない項目は何もしない。</summary>
        private void Clicked(int item)
        {
            int items = Screen switch
            {
                FlowScreen.Title => TitleItems,
                FlowScreen.HowTo => 1,
                FlowScreen.Select => Levels.Count,
                FlowScreen.Paused => PauseItems,
                FlowScreen.Result => ResultItems,
                _ => 0,
            };
            if (item >= items) { return; }
            if (Screen == FlowScreen.Result && item == 0 && !HasNextLevel) { return; }
            if (Screen != FlowScreen.HowTo) { Cursor = item; }
            Act(FlowKey.Confirm);
        }

        private void Pressed(FlowKey key)
        {
            if (Repeats(key))
            {
                _repeatOrder.Remove(key);
                _repeatOrder.Add(key);
                _repeatCountdown = Settings.RepeatDelayTicks;
                _repeatFresh = true;
            }

            Act(key);
        }

        private void Released(FlowKey key)
        {
            int i = _repeatOrder.IndexOf(key);
            if (i < 0) { return; }
            bool wasActive = i == _repeatOrder.Count - 1;
            _repeatOrder.RemoveAt(i);
            if (wasActive)
            {
                _repeatCountdown = Settings.RepeatDelayTicks;
                _repeatFresh = true;
            }
        }

        private void ClearHeld()
        {
            Array.Clear(_held, 0, _held.Length);
            Array.Clear(_stale, 0, _stale.Length);
            _repeatOrder.Clear();
        }

        private void EndTick()
        {
            Tick++;
            if (Screen != FlowScreen.Paused) { BoardTick++; }
        }

        private void StepTick()
        {
            if (_winTimer > 0)
            {
                _winTimer--;
                if (_winTimer == 0)
                {
                    _winTimer = -1;
                    Enter(FlowScreen.Result, HasNextLevel ? 0 : 1);
                }
            }

            if (_repeatOrder.Count == 0) { return; }
            if (_repeatFresh)
            {
                _repeatFresh = false;
                return;
            }

            if (--_repeatCountdown > 0) { return; }
            _repeatCountdown = Settings.RepeatIntervalTicks;
            var key = _repeatOrder[_repeatOrder.Count - 1];
            if (!_stale[(int)key]) { Act(key); }
        }

        private void Act(FlowKey key)
        {
            switch (Screen)
            {
                case FlowScreen.Title: Menu(key, TitleItems, Title, null); break;
                case FlowScreen.HowTo:
                    if (key == FlowKey.Confirm || key == FlowKey.Back)
                    {
                        _events.Add(FlowEvent.MenuBack);
                        Enter(FlowScreen.Title, 1);
                    }

                    break;
                case FlowScreen.Select: SelectKey(key); break;
                case FlowScreen.Play: PlayKey(key); break;
                case FlowScreen.Paused: Menu(key, PauseItems, PauseChoice, () => Enter(FlowScreen.Play, 0)); break;
                case FlowScreen.Result: Menu(key, ResultItems, ResultChoice, () => Enter(FlowScreen.Select, LevelIndex)); break;
            }
        }

        private void Menu(FlowKey key, int items, Action<int> choose, Action? back)
        {
            if (key == FlowKey.Up || key == FlowKey.Left)
            {
                MoveCursor(-1, items);
            }
            else if (key == FlowKey.Down || key == FlowKey.Right)
            {
                MoveCursor(1, items);
            }
            else if (key == FlowKey.Confirm)
            {
                _events.Add(FlowEvent.MenuConfirm);
                choose(Cursor);
            }
            else if (key == FlowKey.Back && back != null)
            {
                _events.Add(FlowEvent.MenuBack);
                back();
            }
        }

        private void MoveCursor(int delta, int items)
        {
            int next = Math.Max(0, Math.Min(items - 1, Cursor + delta));
            if (Screen == FlowScreen.Result && next == 0 && !HasNextLevel) { next = Cursor; }
            if (next == Cursor) { return; }
            Cursor = next;
            _events.Add(FlowEvent.MenuMove);
        }

        private void Title(int choice) => Enter(choice == 0 ? FlowScreen.Select : FlowScreen.HowTo, choice == 0 ? FirstUncleared() : 0);

        private int FirstUncleared()
        {
            for (int i = 0; i < _cleared.Length; i++)
            {
                if (!_cleared[i]) { return i; }
            }

            return 0;
        }

        private void SelectKey(FlowKey key)
        {
            int delta = key switch
            {
                FlowKey.Left => -1,
                FlowKey.Right => 1,
                FlowKey.Up => -SelectColumns,
                FlowKey.Down => SelectColumns,
                _ => 0,
            };
            if (delta != 0)
            {
                int next = Cursor + delta;
                if (next >= 0 && next < Levels.Count && next != Cursor)
                {
                    Cursor = next;
                    _events.Add(FlowEvent.MenuMove);
                }

                return;
            }

            if (key == FlowKey.Confirm)
            {
                _events.Add(FlowEvent.MenuConfirm);
                Begin(Cursor);
            }
            else if (key == FlowKey.Back)
            {
                _events.Add(FlowEvent.MenuBack);
                Enter(FlowScreen.Title, 0);
            }
        }

        private void PauseChoice(int choice)
        {
            if (choice == 0) { Enter(FlowScreen.Play, 0); }
            else if (choice == 1) { Begin(LevelIndex); }
            else { Enter(FlowScreen.Select, LevelIndex); }
        }

        private void ResultChoice(int choice)
        {
            if (choice == 0 && HasNextLevel) { Begin(LevelIndex + 1); }
            else if (choice == 1) { Begin(LevelIndex); }
            else if (choice == 2) { Enter(FlowScreen.Select, LevelIndex); }
        }

        /// <summary>問題を始める（同じ問題でも新しい盤で）。</summary>
        private void Begin(int level)
        {
            LevelIndex = level;
            Puzzle = new Puzzle(Levels.Levels[level], Words);
            Round++;
            PreviousBoard = null;
            ChangeTick = long.MinValue / 2;
            _winTimer = -1;
            Enter(FlowScreen.Play, 0);
        }

        private void PlayKey(FlowKey key)
        {
            var puzzle = Puzzle!;
            if (key == FlowKey.Back)
            {
                if (puzzle.Status == PuzzleStatus.Won) { return; }
                _events.Add(FlowEvent.MenuBack);
                Enter(FlowScreen.Paused, 0);
                return;
            }

            if (key == FlowKey.Confirm) { return; }

            var before = puzzle.Board;
            var status = puzzle.Status;
            if (key == FlowKey.Undo)
            {
                bool ok = puzzle.Undo();
                Record(PuzzleOp.Undo, default, ok, ok ? MoveResult.Moved : MoveResult.Refused);
                if (ok) { Changed(before, FlowEvent.Undo); }
                return;
            }

            if (key == FlowKey.Restart)
            {
                bool ok = puzzle.Restart();
                Record(PuzzleOp.Restart, default, ok, ok ? MoveResult.Moved : MoveResult.Refused);
                if (ok) { Changed(before, FlowEvent.Restart); }
                return;
            }

            var dir = key switch
            {
                FlowKey.Up => Direction.Up,
                FlowKey.Down => Direction.Down,
                FlowKey.Left => Direction.Left,
                _ => Direction.Right,
            };
            var result = puzzle.Move(dir);
            Record(PuzzleOp.Move, dir, result == MoveResult.Moved, result);
            if (result == MoveResult.Blocked) { _events.Add(FlowEvent.Blocked); }
            if (result != MoveResult.Moved) { return; }

            Changed(before, FlowEvent.Moved);
            var report = puzzle.LastReport;
            if (report.RulesChanged) { _events.Add(FlowEvent.RulesChanged); }
            if (report.Transformed.Count > 0) { _events.Add(FlowEvent.Transformed); }
            if (report.Destroyed.Count > 0) { _events.Add(FlowEvent.Destroyed); }
            if (puzzle.Status == PuzzleStatus.Won)
            {
                _events.Add(FlowEvent.Won);
                _cleared[LevelIndex] = true;
                if (_best[LevelIndex] == 0 || puzzle.Moves < _best[LevelIndex]) { _best[LevelIndex] = puzzle.Moves; }
                _winTimer = Math.Max(1, Settings.WinDelayTicks);
                if (Settings.WinDelayTicks == 0)
                {
                    _winTimer = -1;
                    Enter(FlowScreen.Result, HasNextLevel ? 0 : 1);
                }
            }
            else if (puzzle.Status == PuzzleStatus.Stuck && status != PuzzleStatus.Stuck)
            {
                _events.Add(FlowEvent.Stuck);
            }
        }

        private void Changed(Board before, FlowEvent e)
        {
            PreviousBoard = before;
            ChangeTick = BoardTick;
            _events.Add(e);
        }

        private void Record(PuzzleOp op, Direction dir, bool accepted, MoveResult result) =>
            _log.Add(new OpRecord(Tick, Round, op, dir, accepted, result));

        private void Enter(FlowScreen screen, int cursor)
        {
            Screen = screen;
            Cursor = cursor;
            ScreenVersion++;

            // 画面が変わったら、押しているキーは押し直すまで繰り返さない（次の画面で勝手に動かない）。
            for (int i = 0; i < KeyCount; i++)
            {
                if (_held[i] != 0) { _stale[i] = true; }
            }
        }

        private readonly struct Input
        {
            public Input(double time, FlowKey key, bool down, int clickItem, int screenVersion, int source)
            {
                Time = time;
                Key = key;
                Down = down;
                ClickItem = clickItem;
                ScreenVersion = screenVersion;
                Source = source;
            }

            /// <summary>物理キーの番号（クリックは 0）。</summary>
            public int Source { get; }

            public double Time { get; }
            public FlowKey Key { get; }
            public bool Down { get; }

            /// <summary>クリックした項目の番号（キーの入力なら <see cref="NoClick"/>）。</summary>
            public int ClickItem { get; }

            /// <summary>押した時の画面の版（キーは受け取った時点、クリックは押した時に描かれていた画面）。</summary>
            public int ScreenVersion { get; }

            public bool IsClick => ClickItem != NoClick;
        }
    }
}
