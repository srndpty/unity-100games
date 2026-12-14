using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;

namespace Game.App
{
    public enum FlowScreen { Title, Select, Intro, Play, Paused, Result }

    /// <summary>操作。入力層は物理キーごとに番号（<c>source</c>）を付けて送る。矢印はメニューの移動とポーズのゲームの操作を兼ねる。</summary>
    public enum FlowKey { Up, Down, Left, Right, Space, F, J, Confirm, Back, List, Apply }

    /// <summary>効果音・音の制御のための出来事。描画側が <see cref="RhythmFlow.TakeEvents"/> で取り出す。</summary>
    public enum FlowEvent
    {
        MenuMove,
        MenuConfirm,
        MenuBack,
        OffsetChanged,

        /// <summary>演奏を始めた。<see cref="RhythmFlow.StartDsp"/> に曲を予約する。</summary>
        PlayStarted,
        Paused,
        Resumed,

        /// <summary>演奏を途中でやめた（音を止める）。</summary>
        Aborted,
        Finished,

        /// <summary>今のゲームの操作キーを押した（押した音）。</summary>
        Tapped,
        Stray,
    }

    /// <summary>Flow が演奏に当てた入力の記録（操縦役の照合に使う）。</summary>
    public readonly struct InputRecord
    {
        public InputRecord(int round, GameKey key, bool down, long sample, InputResult result, bool late)
        {
            Round = round;
            Key = key;
            Down = down;
            Sample = sample;
            Result = result;
            Late = late;
        }

        public int Round { get; }
        public GameKey Key { get; }
        public bool Down { get; }

        /// <summary>当てた位置（遅れて届いたら今の位置に寄せた値）。</summary>
        public long Sample { get; }

        public InputResult Result { get; }
        public bool Late { get; }
    }

    /// <summary>
    /// 画面遷移と演奏の進行。時刻は全て DSP 時計の秒（入力層が換算して渡す）。
    /// 演奏の位置は <c>(時刻 − 開始 − 出力の遅れ) × 48000 − 補正</c> のサンプル。曲の終わりは補正前の位置で決める。
    /// </summary>
    public sealed class RhythmFlow
    {
        /// <summary>判定の位置を表示の位置より遅らせる量。これより遅れて届いた入力も、押した時刻で当てられる。</summary>
        public const int HoldMs = 50;

        public const int PendingLimit = 64;
        public const int MaxKeySources = 32;
        public const int RecordLimit = 4096;
        public const int TitleItems = 3;
        public const int PauseItems = 2;
        public const int ResultItems = 3;

        private const int KeyCount = 11;
        private const int NoClick = -1;

        private readonly List<Input> _queue = new();
        private readonly uint[] _held = new uint[KeyCount];
        private readonly uint[] _stale = new uint[KeyCount];
        private readonly List<FlowEvent> _events = new();
        private readonly List<InputRecord> _records = new();
        private readonly Rank[] _best;
        private readonly RhythmRules _rules;
        private double _now = double.NaN;
        private double _pausedAt;
        private bool _applied;

        public RhythmFlow(ChartBook book, RhythmRules rules, FlowSettings settings, int offsetMs)
        {
            Book = book ?? throw new ArgumentNullException(nameof(book));
            _rules = (rules ?? throw new ArgumentNullException(nameof(rules))).Clone();
            _rules.Validate();
            Settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Copy().Validated();
            if (!Calibration.ValidOffset(offsetMs)) { throw new ArgumentOutOfRangeException(nameof(offsetMs)); }

            Offset = offsetMs;
            _best = new Rank[book.Charts.Count];
            Records = _records.AsReadOnly();
        }

        public ChartBook Book { get; }
        public FlowSettings Settings { get; }
        public RhythmRules Rules => _rules.Clone();
        public int GameCount => _best.Length;

        public FlowScreen Screen { get; private set; }

        /// <summary>画面が変わるたびに増える。</summary>
        public int ScreenVersion { get; private set; }

        /// <summary>タイトル・一覧・一時停止・結果の画面のカーソル。</summary>
        public int Cursor { get; private set; }

        /// <summary>選んだゲーム（譜面集の番号）。</summary>
        public int GameIndex { get; private set; }

        public Chart Chart => Book.Charts[GameIndex];

        /// <summary>音ずれ補正（ms）。</summary>
        public int Offset { get; private set; }

        /// <summary>出力バッファの遅れ（秒）。予約した音は DSP 時刻よりこれだけ遅れて聞こえる。</summary>
        public double Latency { get; private set; }

        /// <summary>今の演奏（結果の画面でも残す）。一覧へ戻ると null。</summary>
        public Performance? Performance { get; private set; }

        /// <summary>演奏を始めるたびに増える番号。</summary>
        public int Round { get; private set; }

        /// <summary>曲の始まりを予約する DSP 時刻。</summary>
        public double StartDsp { get; private set; }

        /// <summary>補正前の再生位置（サンプル）。</summary>
        public long Played { get; private set; }

        /// <summary>表示と判定の位置（サンプル、補正後）。</summary>
        public long Position { get; private set; }

        /// <summary>この演奏で、判定の位置（表示の位置の <see cref="HoldMs"/> 前）より前の時刻で遅れて届いた入力の数。</summary>
        public int LateInputs { get; private set; }

        /// <summary>結果の同期誤差（結果の画面だけ）。</summary>
        public SyncStats? Stats { get; private set; }

        /// <summary>この演奏で当てた入力（演奏を始めるたびに空にする）。</summary>
        public ReadOnlyCollection<InputRecord> Records { get; }

        /// <summary>このセッションでの最高の評価。</summary>
        public Rank BestRank(int game) => _best[game];

        /// <summary>結果の画面で、測ったずれを補正に反映できるか。</summary>
        public bool CanApply => Screen == FlowScreen.Result && !_applied && Stats is { Count: > 0 } && Suggestion != Offset;

        /// <summary>測ったずれから求めた補正値（結果の画面以外では今の値）。</summary>
        public int Suggestion => Stats is { Count: > 0 } stats ? Calibration.Suggest(Offset, stats.Median) : Offset;

        public void SetLatency(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0 || seconds > 1) { throw new ArgumentOutOfRangeException(nameof(seconds)); }
            Latency = seconds;
        }

        /// <summary>DSP 時刻を演奏の位置（補正後のサンプル）にする。</summary>
        public long SampleAt(double dsp) => PlayedAt(dsp) - ((long)Offset * Clock.SamplesPerMs);

        /// <summary>物理キー <paramref name="source"/> の押下・解放。時刻の順でなくてもよい。溜まりすぎた押下は捨てる。</summary>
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

        /// <summary>フォーカスを失った：溜まった入力と押している状態を捨て、遊んでいたら一時停止にする。</summary>
        public void FocusLost()
        {
            _queue.Clear();
            Array.Clear(_held, 0, _held.Length);
            Array.Clear(_stale, 0, _stale.Length);
            if (Screen == FlowScreen.Play) { Pause(); }
        }

        /// <summary>今（DSP 時刻）までの入力を時刻順に当て、演奏を進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (!double.IsNaN(_now) && now < _now) { now = _now; }
            _now = now;

            var n = 0;
            while (n < _queue.Count && _queue[n].Time <= now) { Apply(_queue[n++]); }
            _queue.RemoveRange(0, n);

            if (Screen == FlowScreen.Play) { StepPlay(now); }
        }

        public IReadOnlyList<FlowEvent> TakeEvents()
        {
            var copy = _events.ToArray();
            _events.Clear();
            return copy;
        }

        private long PlayedAt(double dsp)
        {
            var samples = Math.Round((dsp - StartDsp - Latency) * Clock.SampleRate, MidpointRounding.AwayFromZero);
            return (long)Math.Clamp(samples, -1e15, 1e15);
        }

        private void Insert(Input input)
        {
            var index = _queue.Count;
            while (index > 0 && input.Time < _queue[index - 1].Time) { index--; }
            _queue.Insert(index, input);
        }

        private void Apply(Input input)
        {
            if (input.IsClick)
            {
                if (input.ScreenVersion == ScreenVersion) { Clicked(input.ClickItem); }
                return;
            }

            var k = (int)input.Key;
            var bit = 1u << input.Source;
            if (!input.Down)
            {
                if ((_held[k] & bit) == 0) { return; }
                var live = (_stale[k] & bit) == 0;
                _held[k] &= ~bit;
                _stale[k] &= ~bit;
                if (live && Screen == FlowScreen.Play && GameKeyOf(input.Key) is { } released) { Play(released, false, input.Time); }
                return;
            }

            if ((_held[k] & bit) != 0) { return; }
            _held[k] |= bit;
            if (input.ScreenVersion != ScreenVersion)
            {
                // 押した後に画面が変わった：このキーは押し直すまで効かせない。
                _stale[k] |= bit;
                return;
            }

            if (Screen == FlowScreen.Play)
            {
                if (input.Key == FlowKey.Back) { Pause(); }
                else if (GameKeyOf(input.Key) is { } pressed) { Play(pressed, true, input.Time); }
                return;
            }

            Act(input.Key);
        }

        private void Play(GameKey key, bool down, double time)
        {
            var performance = Performance!;
            if (performance.Game.Map(key, down) == null) { return; }

            var sample = SampleAt(time);
            if (sample < 0) { return; }

            var late = sample < performance.Position;
            if (late)
            {
                sample = performance.Position;
                LateInputs++;
            }

            var result = performance.Input(key, down, sample);
            if (_records.Count < RecordLimit) { _records.Add(new InputRecord(Round, key, down, sample, result, late)); }
            if (down && result != InputResult.Rejected) { _events.Add(result == InputResult.Stray ? FlowEvent.Stray : FlowEvent.Tapped); }
        }

        private static GameKey? GameKeyOf(FlowKey key) => key switch
        {
            FlowKey.Space => GameKey.Space,
            FlowKey.F => GameKey.F,
            FlowKey.J => GameKey.J,
            FlowKey.Up => GameKey.Up,
            FlowKey.Down => GameKey.Down,
            FlowKey.Left => GameKey.Left,
            FlowKey.Right => GameKey.Right,
            _ => null,
        };

        private void StepPlay(double now)
        {
            var performance = Performance!;
            Played = PlayedAt(now);
            Position = SampleAt(now);
            performance.AdvanceTo(Position - Clock.Ms(HoldMs));
            if (Played < performance.Chart.Length) { return; }

            // 曲の終わりは補正前の位置で決める。補正で判定の位置が遅れていても、残りの対象は終わりの位置まで進めて決める。
            performance.AdvanceTo(Math.Max(Position, performance.Chart.Length));
            Stats = performance.Stats();
            if (performance.Score.Rank > _best[GameIndex]) { _best[GameIndex] = performance.Score.Rank; }
            _applied = false;
            Enter(FlowScreen.Result, 0, FlowEvent.Finished);
        }

        private void Clicked(int item)
        {
            var items = Screen switch
            {
                FlowScreen.Title => TitleItems,
                FlowScreen.Select => GameCount,
                FlowScreen.Intro => 1,
                FlowScreen.Paused => PauseItems,
                FlowScreen.Result => ResultItems,
                _ => 0,
            };
            if (item >= items) { return; }
            if (Screen == FlowScreen.Title && item > 0)
            {
                ChangeOffset(item == 1 ? -Calibration.StepMs : Calibration.StepMs);
                return;
            }

            if (Screen != FlowScreen.Intro) { Cursor = item; }
            Act(FlowKey.Confirm);
        }

        private void Act(FlowKey key)
        {
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (key == FlowKey.Confirm) { Enter(FlowScreen.Select, GameIndex, FlowEvent.MenuConfirm); }
                    else if (key is FlowKey.Left or FlowKey.Right) { ChangeOffset(key == FlowKey.Left ? -Calibration.StepMs : Calibration.StepMs); }
                    break;
                case FlowScreen.Select:
                    if (key is FlowKey.Up or FlowKey.Down) { Move(key, GameCount); }
                    else if (key is FlowKey.Left or FlowKey.Right) { ChangeOffset(key == FlowKey.Left ? -Calibration.StepMs : Calibration.StepMs); }
                    else if (key == FlowKey.Confirm)
                    {
                        GameIndex = Cursor;
                        Enter(FlowScreen.Intro, 0, FlowEvent.MenuConfirm);
                    }
                    else if (key == FlowKey.Back) { Enter(FlowScreen.Title, 0, FlowEvent.MenuBack); }
                    break;
                case FlowScreen.Intro:
                    if (key == FlowKey.Confirm) { StartPlay(); }
                    else if (key == FlowKey.Back) { Enter(FlowScreen.Select, GameIndex, FlowEvent.MenuBack); }
                    break;
                case FlowScreen.Paused:
                    if (key is FlowKey.Up or FlowKey.Down) { Move(key, PauseItems); }
                    else if (key == FlowKey.Back || (key == FlowKey.Confirm && Cursor == 0)) { Resume(); }
                    else if (key == FlowKey.List || key == FlowKey.Confirm) { ToSelect(FlowEvent.Aborted); }
                    break;
                case FlowScreen.Result:
                    if (key is FlowKey.Up or FlowKey.Down) { Move(key, ResultItems); }
                    else if (key == FlowKey.Apply || (key == FlowKey.Confirm && Cursor == 1)) { ApplySuggestion(); }
                    else if (key == FlowKey.Confirm && Cursor == 0) { Enter(FlowScreen.Intro, 0, FlowEvent.MenuConfirm); }
                    else if (key is FlowKey.List or FlowKey.Back || key == FlowKey.Confirm) { ToSelect(FlowEvent.MenuBack); }
                    break;
                default:
                    break;
            }
        }

        private void Move(FlowKey key, int count)
        {
            Cursor = (Cursor + (key == FlowKey.Up ? count - 1 : 1)) % count;
            _events.Add(FlowEvent.MenuMove);
        }

        private void ChangeOffset(int delta)
        {
            var next = Calibration.ClampOffset(Offset + delta);
            if (next == Offset) { return; }
            Offset = next;
            _events.Add(FlowEvent.OffsetChanged);
        }

        private void ApplySuggestion()
        {
            if (!CanApply) { return; }
            Offset = Suggestion;
            _applied = true;
            _events.Add(FlowEvent.OffsetChanged);
        }

        private void StartPlay()
        {
            Round++;
            Performance = new Performance(Chart, _rules);
            StartDsp = _now + Settings.LeadInSeconds;
            LateInputs = 0;
            Stats = null;
            _records.Clear();
            Played = PlayedAt(_now);
            Position = SampleAt(_now);
            Enter(FlowScreen.Play, 0, FlowEvent.PlayStarted);
        }

        private void Pause()
        {
            _pausedAt = _now;
            Enter(FlowScreen.Paused, 0, FlowEvent.Paused);
        }

        private void Resume()
        {
            // 止まっていた DSP 時間のぶん開始をずらす（DSP 時計ごと止まっていれば 0）。
            StartDsp += _now - _pausedAt;
            Enter(FlowScreen.Play, 0, FlowEvent.Resumed);
        }

        private void ToSelect(FlowEvent sound)
        {
            Performance = null;
            Stats = null;
            Enter(FlowScreen.Select, GameIndex, sound);
        }

        private void Enter(FlowScreen screen, int cursor, FlowEvent sound)
        {
            Screen = screen;
            Cursor = cursor;
            ScreenVersion++;
            _events.Add(sound);

            // 画面が変わったら、押しているキーは押し直すまで効かせない。
            for (var i = 0; i < KeyCount; i++) { _stale[i] |= _held[i]; }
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
