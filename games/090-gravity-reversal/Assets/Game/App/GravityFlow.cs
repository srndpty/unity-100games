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
    /// 遊ぶ画面では Left・Right が移動、Jump がジャンプ、Up・TurnLeft・TurnRight が重力を画面の上・左・右へ。
    /// メニューでは Up・Down・Left・Right が選択、Confirm・Jump が決定、Back が戻る。
    /// </summary>
    public enum FlowKey
    {
        Left,
        Right,
        Up,
        Down,
        Jump,
        TurnLeft,
        TurnRight,
        Restart,
        Confirm,
        Back,
    }

    /// <summary>効果音と演出のための出来事。描画側が <see cref="GravityFlow.TakeEvents"/> で取り出す。</summary>
    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Jumped,
        Landed,
        Turned,
        TurnRefused,
        Fell,
        Respawned,
        Restarted,
        Cleared,
    }

    public enum RecordKind
    {
        /// <summary>入力を当てて 1 Tick 進めた。</summary>
        Step,

        /// <summary>倒れて戻るのを待つ Tick（入力は使われない）。</summary>
        Waiting,

        /// <summary>部屋をやり直した（同じ Tick の Step が続く）。</summary>
        Restart,
    }

    /// <summary>Flow が部屋に当てた 1 Tick の記録（操縦役が送った操作の照合に使う）。</summary>
    public readonly struct TickRecord
    {
        public TickRecord(long tick, int round, RecordKind kind, PlayerInput input)
        {
            Tick = tick;
            Round = round;
            Kind = kind;
            Input = input;
        }

        /// <summary>Flow の時計の Tick。</summary>
        public long Tick { get; }

        /// <summary>部屋を始めるたびに増える番号。</summary>
        public int Round { get; }

        public RecordKind Kind { get; }

        public PlayerInput Input { get; }
    }

    /// <summary>
    /// 画面遷移とユースケース。キーの押下・解放に発生時刻を付けて受け取り、60 Hz の Tick に割り当てて当てる。
    /// 部屋の進行は遊ぶ画面でだけ進み、一時停止・結果への待ち・フォーカス喪失の間は止まる。
    /// 重力の切り替えのキーは押した Tick に 1 回だけ効く（同じ Tick に 2 つ押したら先の押下だけ）。
    /// </summary>
    public sealed class GravityFlow
    {
        public const int FrameTickLimit = 8;
        public const int PendingLimit = 64;
        public const int MaxKeySources = 32;
        public const int TitleItems = 2;
        public const int PauseItems = 3;
        public const int ResultItems = 3;
        public const int RecordLimit = 60 * 60 * 30;
        public const int RefusalNoticeTicks = 90;

        private const int KeyCount = 10;
        private const double BoundarySlack = 1e-6;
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
        private readonly GravityConfig _config;
        private double _origin;
        private int _repeatCountdown;
        private bool _repeatFresh;
        private int _winTimer = -1;
        private int _tickVersion;
        private Turn _turnTap;

        /// <summary>
        /// この Tick に押された制御の操作（やり直し・一時停止）。押した時に実行せず、Tick を進める直前に 1 回だけ解決する：
        /// やり直しが成り立てば一時停止はしない（やり直しが先）。同じ Tick に何度押してもやり直しは 1 回。
        /// </summary>
        private bool _restartRequested;
        private bool _pauseRequested;

        /// <summary>やり直しを押した時点で押していた物理キー（やり直した後は押し直すまで効かせない）。</summary>
        private readonly uint[] _restartHeld = new uint[KeyCount];

        public GravityFlow(RoomBook rooms, GravityConfig config, FlowSettings settings)
        {
            Rooms = rooms ?? throw new ArgumentNullException(nameof(rooms));
            _config = (config ?? throw new ArgumentNullException(nameof(config))).Copy();
            _config.Validate();
            Settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Copy().Validated();
            _cleared = new bool[rooms.Count];
            _best = new long[rooms.Count];
            Records = _records.AsReadOnly();
        }

        public RoomBook Rooms { get; }

        public FlowSettings Settings { get; }

        public GravityConfig Config => _config.Copy();

        public int RoomCount => _cleared.Length;

        public FlowScreen Screen { get; private set; }

        /// <summary>画面が変わるたびに増える。</summary>
        public int ScreenVersion { get; private set; }

        /// <summary>タイトル・一覧・一時停止・結果の画面のカーソル。</summary>
        public int Cursor { get; private set; }

        public GravityRun? Run { get; private set; }

        public int RoomIndex { get; private set; }

        /// <summary>部屋を始めるたびに増える番号。</summary>
        public int Round { get; private set; }

        /// <summary>Flow の時計（メニューの繰り返し・結果への待ち）。</summary>
        public long Tick { get; private set; }

        /// <summary>この部屋の Tick の記録（部屋を始めるたびに空にする。上限を超えたら記録しない）。</summary>
        public ReadOnlyCollection<TickRecord> Records { get; }

        public bool IsCleared(int room) => _cleared[room];

        /// <summary>この起動の中での最短のクリア（Tick。解いていなければ 0）。</summary>
        public long BestTicks(int room) => _best[room];

        public int ClearedCount
        {
            get
            {
                var n = 0;
                foreach (var c in _cleared) { if (c) { n++; } }
                return n;
            }
        }

        public bool HasNextRoom => RoomIndex + 1 < RoomCount;

        /// <summary>最後に断られた切り替えの理由（切り替え・倒れる・やり直し・部屋を始めると消える）。</summary>
        public TurnOutcome Refusal { get; private set; }

        /// <summary><see cref="Refusal"/> が起きた部屋の Tick（<see cref="GravityRun.Ticks"/>）。一時停止の間は進まないので、戻っても残りの間だけ出す。</summary>
        public long RefusedAt { get; private set; }

        /// <summary>断った理由を画面に出している間か（起きてから <see cref="RefusalNoticeTicks"/> の間）。</summary>
        public bool RefusalShown => Refusal != TurnOutcome.None && Run != null && Run.Ticks - RefusedAt < RefusalNoticeTicks;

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
        /// </summary>
        public void Key(double time, FlowKey key, bool down, int source = 0)
        {
            if (!double.IsFinite(time) || source < 0 || source >= MaxKeySources) { return; }
            if (key < FlowKey.Left || key > FlowKey.Back) { return; }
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
            // 進める Tick の数は 1 回の計算で決める（飛ばした後の時刻を比べ直すと、丸めで 1 Tick 足りなくなる）。
            // TimeOf で求めた Tick の境目ちょうどの時刻は、その Tick まで進める（差の丸めで 1 Tick 手前に落ちないよう、わずかに足す）。
            var due = Math.Floor(((now - _origin) * FlowSettings.TickRate) - Tick + BoundarySlack);
            if (due > FrameTickLimit)
            {
                _origin += (due - FrameTickLimit) / FlowSettings.TickRate;
                Consume(_origin + (Tick / (double)FlowSettings.TickRate), skipping: true);
                due = FrameTickLimit;
            }

            for (var i = 0; i < due; i++)
            {
                Consume(_origin + ((Tick + 1) / (double)FlowSettings.TickRate), skipping: false);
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

        /// <summary>
        /// 時刻 <paramref name="time"/> の入力が当たる Tick（その Tick の記録の番号）。Tick n は (n, n + 1] の時刻の入力を当てる。
        /// もう過ぎた時刻の入力は、次に進める Tick に当たる。処理落ちで飛ばした区間の押下は当たらない（照合では失敗になる）。
        /// </summary>
        public long TickAt(double time)
        {
            var tick = (long)Math.Ceiling(((time - _origin) * FlowSettings.TickRate) - BoundarySlack) - 1;
            return Math.Max(tick, Tick);
        }

        public IReadOnlyList<FlowEvent> TakeEvents()
        {
            var copy = _events.ToArray();
            _events.Clear();
            return copy;
        }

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
                    _restartHeld[k] &= ~bit;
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

        /// <summary>押していて、今の画面・今の進行で効く（前の画面・やり直す前から押したままではない）か。</summary>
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
                FlowScreen.Select => RoomCount,
                FlowScreen.Paused => PauseItems,
                FlowScreen.Result => ResultItems,
                _ => 0,
            };
            if (item >= items) { return; }
            if (Screen == FlowScreen.Result && item == 0 && !HasNextRoom) { return; }
            if (Screen != FlowScreen.HowTo) { Cursor = item; }
            Act(FlowKey.Confirm);
        }

        private void Pressed(FlowKey key)
        {
            if (Screen == FlowScreen.Play)
            {
                // 遊ぶ画面の押下は、その Tick の入力に必ず効かせる（同じ Tick の中で離しても消えない）。
                _tapped[(int)key] = true;
                var turn = key switch
                {
                    FlowKey.Up => Turn.Up,
                    FlowKey.TurnLeft => Turn.Left,
                    FlowKey.TurnRight => Turn.Right,
                    _ => Turn.None,
                };
                if (turn != Turn.None && _turnTap == Turn.None) { _turnTap = turn; }
                if (key == FlowKey.Restart && !_restartRequested)
                {
                    _restartRequested = true;
                    Array.Copy(_held, _restartHeld, KeyCount);
                }
                else if (key == FlowKey.Back) { _pauseRequested = true; }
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
            ClearTaps();
            _repeatOrder.Clear();
        }

        private void ClearTaps()
        {
            Array.Clear(_tapped, 0, _tapped.Length);
            _turnTap = Turn.None;
            _restartRequested = false;
            _pauseRequested = false;
        }

        private void StepTick()
        {
            // 遊ぶ画面に入った Tick（部屋を始めた・一時停止から戻った）は、部屋を進めない。
            if (Screen == FlowScreen.Play && ScreenVersion == _tickVersion)
            {
                // 制御の操作を先に解決する。やり直したらこの Tick は何も押さない入力で 1 回だけ進める（記録は「やり直し」と「進む」の 1 対）。
                var restarted = _restartRequested && RestartRun();
                if (!restarted && _pauseRequested) { PauseRun(); }
                if (Screen == FlowScreen.Play) { StepRun(restarted); }
            }

            if (_winTimer > 0 && --_winTimer == 0)
            {
                _winTimer = -1;
                Enter(FlowScreen.Result, HasNextRoom ? 0 : 1);
            }

            ClearTaps();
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

        /// <summary>遊ぶ画面の 1 Tick：押している状態とこの Tick の押下から入力を作って進める。</summary>
        private void StepRun(bool restarted)
        {
            var run = Run!;
            if (run.Status == RunStatus.Cleared) { return; }
            var horizontal = (Held(FlowKey.Right) ? 1 : 0) - (Held(FlowKey.Left) ? 1 : 0);

            // 押している状態とは別に、この Tick の間に起きた押下を渡す（同じ Tick の中で離して押し直したジャンプも効く）。
            var input = restarted ? PlayerInput.None : new PlayerInput(horizontal, Held(FlowKey.Jump), _tapped[(int)FlowKey.Jump], _turnTap);
            var waiting = run.Status == RunStatus.Fallen;
            var at = run.Ticks;
            run.Tick(input);
            Record(waiting ? RecordKind.Waiting : RecordKind.Step, waiting ? PlayerInput.None : input);
            var events = run.TakeEvents();
            if ((events & RunEvents.TurnRefused) != 0)
            {
                Refusal = run.LastRefusal;
                RefusedAt = at;
            }
            else if ((events & (RunEvents.Turned | RunEvents.Fell)) != 0)
            {
                Refusal = TurnOutcome.None;
            }

            Collect(events);

            if (run.Status == RunStatus.Cleared)
            {
                _cleared[RoomIndex] = true;
                if (_best[RoomIndex] == 0 || run.Ticks < _best[RoomIndex]) { _best[RoomIndex] = run.Ticks; }
                if (Settings.WinDelayTicks == 0) { Enter(FlowScreen.Result, HasNextRoom ? 0 : 1); }
                else { _winTimer = Settings.WinDelayTicks; }
            }
        }

        /// <summary>この Tick に押している、またはこの Tick の間に押した（今の画面で効く）か。</summary>
        private bool Held(FlowKey key) => Active(key) || _tapped[(int)key];

        private void Collect(RunEvents events)
        {
            if ((events & RunEvents.Jumped) != 0) { _events.Add(FlowEvent.Jumped); }
            if ((events & RunEvents.Landed) != 0) { _events.Add(FlowEvent.Landed); }
            if ((events & RunEvents.Turned) != 0) { _events.Add(FlowEvent.Turned); }
            if ((events & RunEvents.TurnRefused) != 0) { _events.Add(FlowEvent.TurnRefused); }
            if ((events & RunEvents.Fell) != 0) { _events.Add(FlowEvent.Fell); }
            if ((events & RunEvents.Respawned) != 0) { _events.Add(FlowEvent.Respawned); }
            if ((events & RunEvents.Restarted) != 0) { _events.Add(FlowEvent.Restarted); }
            if ((events & RunEvents.Cleared) != 0) { _events.Add(FlowEvent.Cleared); }
        }

        /// <summary>部屋を始めからやり直す。クリアの後は成り立たない。</summary>
        private bool RestartRun()
        {
            var run = Run!;
            if (!run.Restart()) { return false; }
            Record(RecordKind.Restart, PlayerInput.None);
            Collect(run.TakeEvents());

            // やり直した進行には、前の進行の操作を持ち込まない：やり直しを押した時点で押していたキーは押し直すまで効かせず、
            // 断った理由も消す。この Tick の部屋には何も押さない入力を当てる（StepRun）。R の後に押し始めたキーは次の Tick から効く。
            for (var k = 0; k < KeyCount; k++) { _stale[k] |= _restartHeld[k] & _held[k]; }
            Refusal = TurnOutcome.None;
            return true;
        }

        private void PauseRun()
        {
            if (Run!.Status == RunStatus.Cleared) { return; }
            _events.Add(FlowEvent.MenuBack);
            Enter(FlowScreen.Paused, 0);
        }

        private void Record(RecordKind kind, PlayerInput input)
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
                case FlowScreen.Result: Menu(key, ResultItems, ResultChoice, () => Enter(FlowScreen.Select, RoomIndex)); break;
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
            if (Screen == FlowScreen.Result && next == 0 && !HasNextRoom) { next = Cursor; }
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
                if (next >= 0 && next < RoomCount)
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
            else if (choice == 1) { Begin(RoomIndex); }
            else { Enter(FlowScreen.Select, RoomIndex); }
        }

        private void ResultChoice(int choice)
        {
            if (choice == 0 && HasNextRoom) { Begin(RoomIndex + 1); }
            else if (choice == 1) { Begin(RoomIndex); }
            else if (choice == 2) { Enter(FlowScreen.Select, RoomIndex); }
        }

        /// <summary>部屋を始める（同じ部屋でも新しい進行で）。</summary>
        private void Begin(int room)
        {
            RoomIndex = room;
            Run = new GravityRun(Rooms.Rooms[room], _config);
            Round++;
            _records.Clear();
            _winTimer = -1;
            Refusal = TurnOutcome.None;
            Enter(FlowScreen.Play, 0);
        }

        private void Enter(FlowScreen screen, int cursor)
        {
            Screen = screen;
            Cursor = cursor;
            ScreenVersion++;

            // 画面が変わったら、押しているキーは押し直すまで効かせない（次の画面で勝手に動かない・切り替わらない）。
            Array.Copy(_held, _stale, KeyCount);

            ClearTaps();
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
