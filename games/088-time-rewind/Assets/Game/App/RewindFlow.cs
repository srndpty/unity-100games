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

    /// <summary>
    /// 操作。入力層は物理キーごとに番号（<c>source</c>）を付けて送る。
    /// 遊ぶ画面では Up・Jump がジャンプ、Rewind が巻き戻し（押している間）。メニューでは Jump も決定になる。
    /// </summary>
    public enum FlowKey
    {
        Left,
        Right,
        Up,
        Down,
        Jump,
        Rewind,
        Restart,
        Confirm,
        Back,
    }

    /// <summary>効果音と演出のための出来事。描画側が <see cref="RewindFlow.TakeEvents"/> で取り出す。</summary>
    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Jumped,
        Fell,
        GreenPressed,
        DoorOpened,
        CrumbleGone,
        RewindStart,
        RewindStop,
        HistoryEnd,
        Restarted,
        Cleared,
    }

    /// <summary>Flow が問題に当てた 1 Tick の記録（操縦役が送った操作の照合に使う）。</summary>
    public readonly struct TickRecord
    {
        public TickRecord(long tick, int round, TickKind kind, PlayerInput input)
        {
            Tick = tick;
            Round = round;
            Kind = kind;
            Input = input;
        }

        /// <summary>Flow の時計の Tick。</summary>
        public long Tick { get; }

        /// <summary>問題を始めるたびに増える番号。</summary>
        public int Round { get; }

        public TickKind Kind { get; }

        public PlayerInput Input { get; }
    }

    /// <summary>
    /// 画面遷移とユースケース。キーの押下・解放に発生時刻を付けて受け取り、60 Hz の Tick に割り当てて当てる。
    /// Flow の時計（メニュー・演出）と、問題の 2 つの時計（世界・免疫）を分ける。問題の時計は遊ぶ画面でだけ進み、
    /// 一時停止・結果への待ち・フォーカス喪失の間は止まる。
    /// </summary>
    public sealed class RewindFlow
    {
        public const int FrameTickLimit = 8;
        public const int PendingLimit = 64;
        public const int MaxKeySources = 32;
        public const int TitleItems = 2;
        public const int PauseItems = 3;
        public const int ResultItems = 3;
        public const int RecordLimit = TimeLog.DefaultLimit;

        private const int KeyCount = 9;
        private const int NoClick = -1;

        private readonly List<Input> _queue = new();
        private readonly uint[] _held = new uint[KeyCount];
        /// <summary>押しているが、前の画面から押したままなので効かせない物理キー（操作ごとのビット集合）。</summary>
        private readonly uint[] _stale = new uint[KeyCount];
        private readonly bool[] _tapped = new bool[KeyCount];
        private readonly List<FlowKey> _repeatOrder = new();
        private readonly List<FlowEvent> _events = new();
        private readonly List<TickRecord> _records = new();
        private readonly bool[] _cleared;
        private readonly long[] _best;
        private readonly RewindConfig _config;
        private double _origin;
        private int _repeatCountdown;
        private bool _repeatFresh;
        private int _winTimer = -1;
        private int _tickVersion;
        private bool _rewinding;
        private TimeLog? _log;

        public RewindFlow(LevelBook levels, RewindConfig config, FlowSettings settings)
        {
            Levels = levels ?? throw new ArgumentNullException(nameof(levels));
            _config = (config ?? throw new ArgumentNullException(nameof(config))).Copy();
            _config.Validate();
            Settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Copy().Validated();
            _cleared = new bool[levels.Levels.Count];
            _best = new long[levels.Levels.Count];
            Records = _records.AsReadOnly();
        }

        public LevelBook Levels { get; }

        public FlowSettings Settings { get; }

        public RewindConfig Config => _config.Copy();

        public int LevelCount => _cleared.Length;

        public FlowScreen Screen { get; private set; }

        /// <summary>画面が変わるたびに増える。</summary>
        public int ScreenVersion { get; private set; }

        /// <summary>タイトル・一覧・一時停止・結果の画面のカーソル。</summary>
        public int Cursor { get; private set; }

        public RewindRun? Run { get; private set; }

        public int LevelIndex { get; private set; }

        /// <summary>問題を始めるたびに増える番号。</summary>
        public int Round { get; private set; }

        /// <summary>Flow の時計（メニューの繰り返し・結果への待ち）。</summary>
        public long Tick { get; private set; }

        /// <summary>今、巻き戻している（巻き戻しの Tick を当てた直後か）。</summary>
        public bool Rewinding => _rewinding;

        /// <summary>この問題の Tick の記録（問題を始めるたびに空にする。上限を超えたら記録しない）。</summary>
        public ReadOnlyCollection<TickRecord> Records { get; }

        /// <summary>この問題の時間のログ（検算用）。</summary>
        public TimeLog? TimeLog => _log;

        public bool IsCleared(int level) => _cleared[level];

        /// <summary>この起動の中での最短のクリア（世界の時刻。解いていなければ 0）。</summary>
        public long BestTicks(int level) => _best[level];

        public int ClearedCount
        {
            get
            {
                var n = 0;
                foreach (var c in _cleared) { if (c) { n++; } }
                return n;
            }
        }

        public bool HasNextLevel => LevelIndex + 1 < LevelCount;

        /// <summary>時計を <paramref name="now"/> から始める。溜まった入力と押している状態は捨てる。</summary>
        public void Start(double now)
        {
            _origin = now;
            Tick = 0;
            _queue.Clear();
            ClearHeld();
        }

        /// <summary>
        /// 物理キー <paramref name="source"/> の押下・解放。時刻の順でなくてもよい（当てるときに並べる）。溜まりすぎた押下は捨てる。
        /// 同じ操作の物理キーは別々に押している状態を持ち、全て離れたときに操作を離したとみなす。
        /// 押下は受け取った時点の画面の版を持ち、当てる時に画面が変わっていたら効かせない（押し直すまで押したことにしない）。
        /// 解放は画面に依らず必ず当てる。
        /// </summary>
        public void Key(double time, FlowKey key, bool down, int source = 0)
        {
            if (!double.IsFinite(time) || source < 0 || source >= MaxKeySources) { return; }
            if (down && _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, key, down, NoClick, ScreenVersion, source));
        }

        /// <summary>画面の項目のクリック。押した時に描かれていた画面の版を渡す。当てる時に画面が変わっていたら捨てる。</summary>
        public void Click(double time, int screenVersion, int item)
        {
            if (!double.IsFinite(time) || item < 0 || _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, FlowKey.Confirm, false, item, screenVersion, 0));
        }

        /// <summary>まだ当てていないクリックを捨てる（フォーカスを取り戻すためのクリック）。</summary>
        public void DropPendingClicks() => _queue.RemoveAll(input => input.IsClick);

        /// <summary>フォーカスを失った：まだ当てていない入力と押している状態を捨て、遊んでいたら一時停止にする。</summary>
        public void FocusLost()
        {
            _queue.Clear();
            ClearHeld();
            if (Screen == FlowScreen.Play && Run != null && Run.Status != RunStatus.Cleared)
            {
                Enter(FlowScreen.Paused, 0);
            }
        }

        /// <summary><paramref name="now"/> までの Tick を進める。1 フレームの Tick は上限まで、超えた区間の押下は捨てて押している状態だけを追う。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            var due = Math.Floor(((now - _origin) * FlowSettings.TickRate) - Tick);
            if (due > FrameTickLimit)
            {
                _origin += (due - FrameTickLimit) / FlowSettings.TickRate;
                Consume(_origin + (Tick / (double)FlowSettings.TickRate), skipping: true);
            }

            for (var i = 0; i < FrameTickLimit; i++)
            {
                var deadline = _origin + ((Tick + 1) / (double)FlowSettings.TickRate);
                if (deadline > now) { break; }
                Consume(deadline, skipping: false);
                StepTick();
            }
        }

        /// <summary>撮影・テスト用：入力を当てて 1 Tick だけ進める（実時間を使わない）。</summary>
        public void StepOneTick()
        {
            Consume(_origin + ((Tick + 1) / (double)FlowSettings.TickRate), skipping: false);
            StepTick();
        }

        /// <summary>Tick の時刻（入力を Tick に合わせて送るテスト・撮影用）。</summary>
        public double TimeOf(long tick) => _origin + (tick / (double)FlowSettings.TickRate);

        public IReadOnlyList<FlowEvent> TakeEvents()
        {
            var copy = _events.ToArray();
            _events.Clear();
            return copy;
        }

        /// <summary>今の問題のログを検算する（問題を始めていなければ null）。</summary>
        public AuditReport? Audit() => Run == null || _log == null ? null : LogAudit.Check(Run.Level, _config, _log);

        private void Insert(Input input)
        {
            var index = _queue.Count;
            while (index > 0 && input.Time < _queue[index - 1].Time) { index--; }
            _queue.Insert(index, input);
        }

        private void Consume(double until, bool skipping)
        {
            _tickVersion = ScreenVersion;
            var n = 0;
            while (n < _queue.Count && _queue[n].Time <= until)
            {
                var input = _queue[n++];
                if (input.IsClick)
                {
                    if (!skipping && input.ScreenVersion == ScreenVersion) { Clicked(input.ClickItem); }
                    continue;
                }

                var k = (int)input.Key;
                var bit = 1u << input.Source;
                // 押している・効かせないは物理キーごとに持ち、操作の押下・解放は「効くキーの集合」が空かどうかの変化で決める。
                var wasActive = ActiveMask(k) != 0;
                if (!input.Down)
                {
                    if ((_held[k] & bit) == 0) { continue; }
                    _held[k] &= ~bit;
                    _stale[k] &= ~bit;
                    if (wasActive && ActiveMask(k) == 0) { Released(input.Key); }
                    continue;
                }

                if ((_held[k] & bit) != 0) { continue; }
                _held[k] |= bit;
                if (skipping || input.ScreenVersion != ScreenVersion)
                {
                    // 前の画面の押下：このキーは押し直すまで効かせない（同じ操作の他のキーには影響しない）。
                    _stale[k] |= bit;
                    continue;
                }

                _stale[k] &= ~bit;
                if (!wasActive) { Pressed(input.Key); }
            }

            _queue.RemoveRange(0, n);
        }

        /// <summary>押していて、今の画面で効く（前の画面から押したままではない）か。</summary>
        private bool Active(FlowKey key) => ActiveMask((int)key) != 0;

        /// <summary>その操作で、今の画面で効いている物理キーの集合。</summary>
        private uint ActiveMask(int key) => _held[key] & ~_stale[key];

        private static bool Repeats(FlowKey key) => key == FlowKey.Left || key == FlowKey.Right || key == FlowKey.Up || key == FlowKey.Down;

        private void Clicked(int item)
        {
            var items = Screen switch
            {
                FlowScreen.Title => TitleItems,
                FlowScreen.HowTo => 1,
                FlowScreen.Select => LevelCount,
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
            if (Screen == FlowScreen.Play)
            {
                // 遊ぶ画面の押下は、その Tick の入力に必ず効かせる（同じ Tick の中で離しても消えない）。
                _tapped[(int)key] = true;
                if (key == FlowKey.Restart) { RestartRun(); }
                else if (key == FlowKey.Back) { PauseRun(); }
                return;
            }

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
            var i = _repeatOrder.IndexOf(key);
            if (i < 0) { return; }
            var wasActive = i == _repeatOrder.Count - 1;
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
            Array.Clear(_tapped, 0, _tapped.Length);
            _repeatOrder.Clear();
        }

        private void StepTick()
        {
            // 遊ぶ画面に入った Tick（問題を始めた・一時停止から戻った）は、問題を進めない。
            if (Screen == FlowScreen.Play && ScreenVersion == _tickVersion) { StepRun(); }

            if (_winTimer > 0 && --_winTimer == 0)
            {
                _winTimer = -1;
                Enter(FlowScreen.Result, HasNextLevel ? 0 : 1);
            }

            Array.Clear(_tapped, 0, _tapped.Length);
            StepRepeat();
            Tick++;
        }

        private void StepRepeat()
        {
            if (_repeatOrder.Count == 0 || Screen == FlowScreen.Play) { return; }
            if (_repeatFresh)
            {
                _repeatFresh = false;
                return;
            }

            if (--_repeatCountdown > 0) { return; }
            _repeatCountdown = Settings.RepeatIntervalTicks;
            var key = _repeatOrder[_repeatOrder.Count - 1];
            if (Active(key)) { Act(key); }
        }

        /// <summary>遊ぶ画面の 1 Tick：押している状態から入力を作り、巻き戻すか進める。</summary>
        private void StepRun()
        {
            var run = Run!;
            if (run.Status == RunStatus.Cleared) { return; }
            var rewind = Held(FlowKey.Rewind);
            var horizontal = (Held(FlowKey.Right) ? 1 : 0) - (Held(FlowKey.Left) ? 1 : 0);
            // 押している状態とは別に、この Tick の間に起きた押下を渡す（押したまま着地して離し、同じ Tick に押し直したジャンプも効く）。
            var jumpPressed = _tapped[(int)FlowKey.Up] || _tapped[(int)FlowKey.Jump];
            var input = new PlayerInput(horizontal, Held(FlowKey.Up) || Held(FlowKey.Jump), jumpPressed);
            var kind = run.Tick(rewind ? PlayerInput.None : input, rewind);
            Record(kind, rewind ? PlayerInput.None : input);

            var wasRewinding = _rewinding;
            _rewinding = kind == TickKind.Rewind;
            if (_rewinding && !wasRewinding) { _events.Add(FlowEvent.RewindStart); }
            if (!_rewinding && wasRewinding) { _events.Add(FlowEvent.RewindStop); }
            Collect(run.TakeEvents());

            if (run.Status == RunStatus.Cleared)
            {
                _cleared[LevelIndex] = true;
                if (_best[LevelIndex] == 0 || run.WorldTick < _best[LevelIndex]) { _best[LevelIndex] = run.WorldTick; }
                if (Settings.WinDelayTicks == 0) { Enter(FlowScreen.Result, HasNextLevel ? 0 : 1); }
                else { _winTimer = Settings.WinDelayTicks; }
            }
        }

        /// <summary>この Tick に押している、またはこの Tick の間に押した（今の画面で効く）か。</summary>
        private bool Held(FlowKey key) => Active(key) || _tapped[(int)key];

        private void Collect(RunEvents events)
        {
            if ((events & RunEvents.Jumped) != 0) { _events.Add(FlowEvent.Jumped); }
            if ((events & RunEvents.Fell) != 0) { _events.Add(FlowEvent.Fell); }
            if ((events & RunEvents.GreenPressed) != 0) { _events.Add(FlowEvent.GreenPressed); }
            if ((events & RunEvents.DoorOpened) != 0) { _events.Add(FlowEvent.DoorOpened); }
            if ((events & RunEvents.CrumbleGone) != 0) { _events.Add(FlowEvent.CrumbleGone); }
            if ((events & RunEvents.HistoryEnd) != 0) { _events.Add(FlowEvent.HistoryEnd); }
            if ((events & RunEvents.Restarted) != 0) { _events.Add(FlowEvent.Restarted); }
            if ((events & RunEvents.Cleared) != 0) { _events.Add(FlowEvent.Cleared); }
        }

        private void RestartRun()
        {
            var run = Run!;
            if (!run.Restart()) { return; }
            Record(TickKind.Restart, PlayerInput.None);
            if (_rewinding)
            {
                _rewinding = false;
                _events.Add(FlowEvent.RewindStop);
            }

            Collect(run.TakeEvents());
        }

        private void PauseRun()
        {
            if (Run!.Status == RunStatus.Cleared) { return; }
            _events.Add(FlowEvent.MenuBack);
            Enter(FlowScreen.Paused, 0);
        }

        private void Record(TickKind kind, PlayerInput input)
        {
            if (_records.Count < RecordLimit) { _records.Add(new TickRecord(Tick, Round, kind, input)); }
        }

        private void Act(FlowKey key)
        {
            switch (Screen)
            {
                case FlowScreen.Title: Menu(key, TitleItems, Title, null); break;
                case FlowScreen.HowTo:
                    if (IsConfirm(key) || key == FlowKey.Back)
                    {
                        _events.Add(FlowEvent.MenuBack);
                        Enter(FlowScreen.Title, 1);
                    }

                    break;
                case FlowScreen.Select: SelectKey(key); break;
                case FlowScreen.Paused: Menu(key, PauseItems, PauseChoice, () => Enter(FlowScreen.Play, 0)); break;
                case FlowScreen.Result: Menu(key, ResultItems, ResultChoice, () => Enter(FlowScreen.Select, LevelIndex)); break;
            }
        }

        private static bool IsConfirm(FlowKey key) => key == FlowKey.Confirm || key == FlowKey.Jump;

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
            else if (IsConfirm(key))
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
            var next = Math.Max(0, Math.Min(items - 1, Cursor + delta));
            if (Screen == FlowScreen.Result && next == 0 && !HasNextLevel) { next = Cursor; }
            if (next == Cursor) { return; }
            Cursor = next;
            _events.Add(FlowEvent.MenuMove);
        }

        private void Title(int choice) => Enter(choice == 0 ? FlowScreen.Select : FlowScreen.HowTo, choice == 0 ? FirstUncleared() : 0);

        private int FirstUncleared()
        {
            for (var i = 0; i < _cleared.Length; i++)
            {
                if (!_cleared[i]) { return i; }
            }

            return 0;
        }

        private void SelectKey(FlowKey key)
        {
            var delta = key switch
            {
                FlowKey.Left or FlowKey.Up => -1,
                FlowKey.Right or FlowKey.Down => 1,
                _ => 0,
            };
            if (delta != 0)
            {
                var next = Cursor + delta;
                if (next >= 0 && next < LevelCount)
                {
                    Cursor = next;
                    _events.Add(FlowEvent.MenuMove);
                }

                return;
            }

            if (IsConfirm(key))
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

        /// <summary>問題を始める（同じ問題でも新しい進行で）。</summary>
        private void Begin(int level)
        {
            LevelIndex = level;
            _log = new TimeLog();
            Run = new RewindRun(Levels.Levels[level], _config, _log);
            Run.TakeEvents();
            Round++;
            _records.Clear();
            _winTimer = -1;
            _rewinding = false;
            Enter(FlowScreen.Play, 0);
        }

        private void Enter(FlowScreen screen, int cursor)
        {
            if (Screen == FlowScreen.Play && screen != FlowScreen.Play && _rewinding)
            {
                _rewinding = false;
                _events.Add(FlowEvent.RewindStop);
            }

            Screen = screen;
            Cursor = cursor;
            ScreenVersion++;

            // 画面が変わったら、押しているキーは押し直すまで効かせない（次の画面で勝手に動かない・巻き戻らない）。
            Array.Copy(_held, _stale, KeyCount);

            Array.Clear(_tapped, 0, _tapped.Length);
            _repeatOrder.Clear();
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

            public double Time { get; }
            public FlowKey Key { get; }
            public bool Down { get; }
            public int ClickItem { get; }
            public int ScreenVersion { get; }
            public int Source { get; }
            public bool IsClick => ClickItem != NoClick;
        }
    }
}
