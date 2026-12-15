using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;
using SaveText;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        HowTo,
        Play,
        Paused,
        Result,
    }

    /// <summary>
    /// 操作。入力層は物理キー・ボタンごとに番号（<c>source</c>）を付けて送る。
    /// 遊ぶ画面では Left・Right・Up・Down が移動（Up は前）、Jump がジャンプ、
    /// Mine・Place が採掘・設置、Digit1〜6 がブロック選択、Respawn がスポーンへ戻る。
    /// メニューでは Up・Down・Left・Right が選択、Confirm・Jump が決定、Back が戻る。
    /// </summary>
    public enum FlowKey
    {
        Left,
        Right,
        Up,
        Down,
        Jump,
        Mine,
        Place,
        Digit1,
        Digit2,
        Digit3,
        Digit4,
        Digit5,
        Digit6,
        Respawn,
        Confirm,
        Back,
    }

    /// <summary>効果音と演出のための出来事。描画側が <see cref="VoxelFlow.TakeEvents"/> で取り出す。</summary>
    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        Mined,
        Placed,
        Refused,
        GoalAchieved,
        Landed,
        Respawned,
        Saved,
        SaveFailed,
        Loaded,
    }

    /// <summary>Flow が進行に当てた 1 Tick の記録（操縦役が送った操作の照合に使う）。</summary>
    public readonly struct TickRecord
    {
        public TickRecord(long tick, int round, VoxelInput input)
        {
            Tick = tick;
            Round = round;
            Input = input;
        }

        /// <summary>Flow の時計の Tick。</summary>
        public long Tick { get; }

        /// <summary>世界を始めるたびに増える番号。</summary>
        public int Round { get; }

        public VoxelInput Input { get; }
    }

    /// <summary>
    /// 画面遷移とユースケース。キー・ボタン・マウスの動きに発生時刻を付けて受け取り、
    /// 60 Hz の Tick に割り当てて当てる。世界の進行は遊ぶ画面でだけ進み、
    /// 一時停止・結果への待ち・フォーカス喪失の間は止まる。
    /// 保存に失敗したら、今の世界を捨てる遷移（タイトルへ・あたらしい世界）はしない。
    /// </summary>
    public sealed class VoxelFlow
    {
        public const int FrameTickLimit = 8;
        public const int PendingLimit = 256;
        public const int MaxKeySources = 32;
        public const int PauseItems = 3;
        public const int ResultItems = 3;
        public const int RecordLimit = 60 * 60 * 30;
        public const int NoticeTicks = 150;

        private const int KeyCount = 16;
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
        private readonly VoxelConfig _config;
        private readonly ISaveStore _saveStore;
        private double _origin;
        private int _repeatCountdown;
        private bool _repeatFresh;
        /// <summary>目標を達成してから結果へ移るまでの残り Tick（待っていなければ -1）。遊ぶ画面の間だけ減る。</summary>
        private int _goalTimer = -1;
        private int _tickVersion;
        private int _pendingYaw;
        private int _pendingPitch;
        private int _pendingSelect;
        private bool _pauseRequested;
        private int _nextSeed;

        public VoxelFlow(VoxelConfig config, FlowSettings settings, ISaveStore saveStore, int firstSeed)
        {
            _config = (config ?? throw new ArgumentNullException(nameof(config))).Copy();
            _config.Validate();
            Settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Copy().Validated();
            _saveStore = saveStore ?? throw new ArgumentNullException(nameof(saveStore));
            _nextSeed = firstSeed;
            Records = _records.AsReadOnly();
            RefreshSaveState();
        }

        public FlowSettings Settings { get; }

        public VoxelConfig Config => _config.Copy();

        public FlowScreen Screen { get; private set; }

        /// <summary>画面が変わるたびに増える。</summary>
        public int ScreenVersion { get; private set; }

        /// <summary>タイトル・一時停止・結果の画面のカーソル。</summary>
        public int Cursor { get; private set; }

        public VoxelRun? Run { get; private set; }

        /// <summary>世界を始めるたびに増える番号。</summary>
        public int Round { get; private set; }

        /// <summary>Flow の時計（メニューの繰り返し・結果への待ち・案内の期限）。</summary>
        public long Tick { get; private set; }

        /// <summary>この世界の Tick の記録（世界を始めるたびに空にする。上限を超えたら記録しない）。</summary>
        public ReadOnlyCollection<TickRecord> Records { get; }

        /// <summary>目標を達成して結果の画面へ移るのを待っているか。</summary>
        public bool ResultPending => _goalTimer > 0;

        /// <summary>読み込める保存データがあるか（中身の正しさは読み込むときに判定する）。</summary>
        public bool HasSave { get; private set; }

        /// <summary>画面に出す案内（保存の結果・断った理由など）。期限を過ぎると消える。</summary>
        public string Notice { get; private set; } = string.Empty;

        private long _noticeUntil;

        public bool NoticeShown => Notice.Length > 0 && Tick < _noticeUntil;

        public int TitleItems => Texts.TitleItems(HasSave).Count;

        /// <summary>時計を <paramref name="now"/> から始める。溜まった入力と押している状態は捨てる。</summary>
        public void Start(double now)
        {
            _origin = now;
            Tick = 0;
            _queue.Clear();
            ClearHeld();
            RefreshSaveState();
        }

        /// <summary>
        /// 物理キー <paramref name="source"/> の押下・解放。時刻の順でなくてもよい（当てるときに並べる）。
        /// 押下は受け取った時点の画面の版を持ち、当てる時に画面が変わっていたら効かせない。
        /// </summary>
        public void Key(double time, FlowKey key, bool down, int source = 0)
        {
            if (!double.IsFinite(time) || source < 0 || source >= MaxKeySources) { return; }
            if (key < FlowKey.Left || key > FlowKey.Back) { return; }
            if (down && _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, key, down, NoClick, 0, 0, ScreenVersion, source));
        }

        /// <summary>マウスの動き（ピクセル）。遊ぶ画面の Tick にまとめて当てる。</summary>
        public void Look(double time, int deltaX, int deltaY)
        {
            if (!double.IsFinite(time) || _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, FlowKey.Confirm, false, NoClick, deltaX, deltaY, ScreenVersion, 0));
        }

        /// <summary>ホイール（正で次のブロック、負で前のブロック）。</summary>
        public void Wheel(double time, int delta)
        {
            if (!double.IsFinite(time) || delta == 0 || _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, FlowKey.Confirm, false, NoClick, 0, delta > 0 ? 1 : -1, ScreenVersion, 1));
        }

        /// <summary>画面の項目のクリック。押した時に描かれていた画面の版を渡す。当てる時に画面が変わっていたら捨てる。</summary>
        public void Click(double time, int screenVersion, int item)
        {
            if (!double.IsFinite(time) || item < 0 || _queue.Count >= PendingLimit) { return; }
            Insert(new Input(time, FlowKey.Confirm, false, item, 0, 0, screenVersion, 0));
        }

        /// <summary>まだ当てていないクリックを捨てる（フォーカスを取り戻すためのクリック）。</summary>
        public void DropPendingClicks() => _queue.RemoveAll(input => input.IsClick);

        /// <summary>フォーカスを失った：まだ当てていない入力と押している状態を捨て、遊んでいたら一時停止にする。</summary>
        public void FocusLost()
        {
            _queue.Clear();
            ClearHeld();
            if (Screen == FlowScreen.Play && Run != null)
            {
                Enter(FlowScreen.Paused, 0);
            }
        }

        /// <summary><paramref name="now"/> までの Tick を進める。1 フレームの Tick は上限まで、超えた区間の押下は捨てて押している状態だけを追う。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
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

        /// <summary>時刻 <paramref name="time"/> の入力が当たる Tick。もう過ぎた時刻の入力は、次に進める Tick に当たる。</summary>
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

        /// <summary>今の世界を保存する。失敗したら案内を出して false。</summary>
        public bool SaveNow()
        {
            if (Run == null) { return false; }
            string text;
            try
            {
                text = SaveCodec.Encode(Run, _config);
            }
            catch (InvalidOperationException error)
            {
                ShowNotice(error.Message);
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            if (!_saveStore.TryWrite(text, out var failure))
            {
                ShowNotice($"保存できませんでした：{failure}");
                _events.Add(FlowEvent.SaveFailed);
                return false;
            }

            HasSave = true;
            ShowNotice(Texts.Saved);
            _events.Add(FlowEvent.Saved);
            return true;
        }

        private void RefreshSaveState()
        {
            HasSave = _saveStore.TryRead(out _, out _) == SaveReadStatus.Loaded;
        }

        private void ShowNotice(string text)
        {
            Notice = text;
            _noticeUntil = Tick + NoticeTicks;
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

                if (input.IsLook)
                {
                    if (!skipping && Screen == FlowScreen.Play && input.ScreenVersion == ScreenVersion)
                    {
                        _pendingYaw += input.DeltaX * Settings.MouseSensitivity;
                        // マウスを上へ動かす（DeltaY が正）と上を向く。InvertY で逆にする。
                        _pendingPitch += (Settings.InvertY ? -input.DeltaY : input.DeltaY) * Settings.MouseSensitivity;
                    }

                    continue;
                }

                if (input.IsWheel)
                {
                    if (!skipping && Screen == FlowScreen.Play && input.ScreenVersion == ScreenVersion && Run != null)
                    {
                        // 同じ Tick に何回回しても全て数える（保留した選択があればそれを基準にする）。
                        var current = _pendingSelect != 0 ? _pendingSelect : (int)Run.Selected;
                        _pendingSelect = ((current - 1 + input.DeltaY + BlockTiles.KindCount) % BlockTiles.KindCount) + 1;
                    }

                    continue;
                }

                var k = (int)input.Key;
                var bit = 1u << input.Source;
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
                    _stale[k] |= bit;
                    continue;
                }

                _stale[k] &= ~bit;
                if (!wasActive) { Pressed(input.Key); }
            }

            _queue.RemoveRange(0, n);
        }

        private bool Active(FlowKey key) => ActiveMask((int)key) != 0;

        private uint ActiveMask(int key) => _held[key] & ~_stale[key];

        private static bool Repeats(FlowKey key) =>
            key == FlowKey.Left || key == FlowKey.Right || key == FlowKey.Up || key == FlowKey.Down;

        private void Clicked(int item)
        {
            var items = Screen switch
            {
                FlowScreen.Title => TitleItems,
                FlowScreen.HowTo => 1,
                FlowScreen.Paused => PauseItems,
                FlowScreen.Result => ResultItems,
                _ => 0,
            };
            if (item >= items) { return; }
            if (Screen != FlowScreen.HowTo) { Cursor = item; }
            Act(FlowKey.Confirm);
        }

        private void Pressed(FlowKey key)
        {
            if (Screen == FlowScreen.Play)
            {
                _tapped[(int)key] = true;
                if (key == FlowKey.Back) { _pauseRequested = true; }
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
            _pendingYaw = 0;
            _pendingPitch = 0;
            _pendingSelect = 0;
            _pauseRequested = false;
        }

        private void StepTick()
        {
            if (Screen == FlowScreen.Play && ScreenVersion == _tickVersion)
            {
                if (_pauseRequested)
                {
                    _events.Add(FlowEvent.MenuBack);
                    Enter(FlowScreen.Paused, 0);
                }
                else
                {
                    StepRun();
                }
            }

            // 結果への待ちは遊ぶ画面の間だけ数える。一時停止・フォーカス喪失の間は止まり、戻ってから残りを数える
            // （画面が Play 以外のときに満了させると、達成の判定はもう起きないので結果へ移れなくなる）。
            if (Screen == FlowScreen.Play && _goalTimer > 0 && --_goalTimer == 0)
            {
                _goalTimer = -1;
                Enter(FlowScreen.Result, 0);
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

        private void StepRun()
        {
            var run = Run!;
            var strafe = (Held(FlowKey.Right) ? 1 : 0) - (Held(FlowKey.Left) ? 1 : 0);
            var forward = (Held(FlowKey.Up) ? 1 : 0) - (Held(FlowKey.Down) ? 1 : 0);
            var select = _pendingSelect;
            for (var digit = 1; digit <= BlockTiles.KindCount; digit++)
            {
                if (_tapped[(int)FlowKey.Digit1 + digit - 1]) { select = digit; }
            }

            var input = new VoxelInput(
                strafe, forward,
                Held(FlowKey.Jump), _tapped[(int)FlowKey.Jump],
                Held(FlowKey.Mine), _tapped[(int)FlowKey.Mine],
                Held(FlowKey.Place), _tapped[(int)FlowKey.Place],
                select, _pendingYaw, _pendingPitch,
                _tapped[(int)FlowKey.Respawn]);
            if (_records.Count < RecordLimit)
            {
                _records.Add(new TickRecord(Tick, Round, input));
            }

            var goalBefore = run.GoalTick;
            run.Step(input);
            foreach (var runEvent in run.Events)
            {
                switch (runEvent.Kind)
                {
                    case RunEventKind.Mined:
                        _events.Add(FlowEvent.Mined);
                        break;
                    case RunEventKind.Placed:
                        _events.Add(FlowEvent.Placed);
                        break;
                    case RunEventKind.Refused:
                        _events.Add(FlowEvent.Refused);
                        ShowNotice(Texts.Refusal(runEvent.Refusal));
                        break;
                    case RunEventKind.GoalAchieved:
                        _events.Add(FlowEvent.GoalAchieved);
                        break;
                    case RunEventKind.Respawned:
                        _events.Add(FlowEvent.Respawned);
                        break;
                    case RunEventKind.Landed:
                        _events.Add(FlowEvent.Landed);
                        break;
                }
            }

            if (goalBefore < 0 && run.GoalTick >= 0)
            {
                // 達成した世界は自動で保存し、少し待って結果へ。
                // 保存に失敗したら、その理由の案内を残す（達成の案内で上書きしない）。
                if (SaveNow())
                {
                    ShowNotice(Texts.GoalAchieved);
                }

                if (Settings.GoalDelayTicks == 0)
                {
                    Enter(FlowScreen.Result, 0);
                }
                else
                {
                    _goalTimer = Settings.GoalDelayTicks;
                }
            }
        }

        private bool Held(FlowKey key) => Active(key) || _tapped[(int)key];

        private void Act(FlowKey key)
        {
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(key, TitleItems, TitleChoice, null);
                    break;
                case FlowScreen.HowTo:
                    if (IsConfirm(key) || key == FlowKey.Back)
                    {
                        _events.Add(FlowEvent.MenuBack);
                        Enter(FlowScreen.Title, HasSave ? 2 : 1);
                    }

                    break;
                case FlowScreen.Paused:
                    Menu(key, PauseItems, PauseChoice, () => Enter(FlowScreen.Play, 0));
                    break;
                case FlowScreen.Result:
                    Menu(key, ResultItems, ResultChoice, null);
                    break;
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
            if (next == Cursor) { return; }
            Cursor = next;
            _events.Add(FlowEvent.MenuMove);
        }

        private void TitleChoice(int choice)
        {
            if (HasSave && choice == 0)
            {
                LoadSave();
            }
            else if (choice == (HasSave ? 1 : 0))
            {
                BeginNewWorld();
            }
            else
            {
                Enter(FlowScreen.HowTo, 0);
            }
        }

        private void PauseChoice(int choice)
        {
            if (choice == 0)
            {
                Enter(FlowScreen.Play, 0);
            }
            else if (choice == 1)
            {
                SaveNow();
            }
            else if (SaveNow())
            {
                Run = null;
                RefreshSaveState();
                Enter(FlowScreen.Title, 0);
            }
        }

        private void ResultChoice(int choice)
        {
            if (choice == 0)
            {
                Enter(FlowScreen.Play, 0);
            }
            else if (choice == 1)
            {
                if (SaveNow())
                {
                    BeginNewWorld();
                }
            }
            else if (SaveNow())
            {
                Run = null;
                RefreshSaveState();
                Enter(FlowScreen.Title, 0);
            }
        }

        private void BeginNewWorld()
        {
            Run = new VoxelRun(_config, _nextSeed);
            _nextSeed++;
            Round++;
            _records.Clear();
            _goalTimer = -1;
            Run.MarkAllChunksDirty();
            Enter(FlowScreen.Play, 0);
        }

        private void LoadSave()
        {
            var status = _saveStore.TryRead(out var content, out var failure);
            if (status == SaveReadStatus.Missing)
            {
                HasSave = false;
                ShowNotice(Texts.NoSave);
                return;
            }

            if (status == SaveReadStatus.Failed)
            {
                ShowNotice($"読み込めませんでした：{failure}");
                return;
            }

            if (!SaveCodec.TryDecode(content, _config, out var run, out var error))
            {
                ShowNotice($"読み込めませんでした：{error}");
                return;
            }

            Run = run;
            Round++;
            _records.Clear();
            _goalTimer = -1;
            _events.Add(FlowEvent.Loaded);
            Enter(FlowScreen.Play, 0);
        }

        private void Enter(FlowScreen screen, int cursor)
        {
            Screen = screen;
            Cursor = cursor;
            ScreenVersion++;
            Array.Copy(_held, _stale, KeyCount);
            ClearTaps();
            _repeatOrder.Clear();
        }

        private readonly struct Input
        {
            public Input(double time, FlowKey key, bool down, int clickItem, int deltaX, int deltaY, int screenVersion, int source)
            {
                Time = time;
                Key = key;
                Down = down;
                ClickItem = clickItem;
                DeltaX = deltaX;
                DeltaY = deltaY;
                ScreenVersion = screenVersion;
                Source = source;
            }

            public double Time { get; }

            public FlowKey Key { get; }

            public bool Down { get; }

            public int ClickItem { get; }

            public int DeltaX { get; }

            public int DeltaY { get; }

            public int ScreenVersion { get; }

            public int Source { get; }

            public bool IsClick => ClickItem != NoClick;

            /// <summary>マウスの動き（source 0 で Delta を持つ）。</summary>
            public bool IsLook => ClickItem == NoClick && Source == 0 && (DeltaX != 0 || DeltaY != 0) && !Down;

            /// <summary>ホイール（source 1、DeltaY が符号）。</summary>
            public bool IsWheel => ClickItem == NoClick && Source == 1 && DeltaY != 0 && !Down;
        }
    }
}
