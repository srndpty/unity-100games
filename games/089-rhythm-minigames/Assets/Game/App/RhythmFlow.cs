using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 画面。<see cref="Measure"/> はずれ測定（クリックに合わせて押す）、<see cref="Measured"/> はその結果、
    /// <see cref="OffsetEntry"/> は補正値の数値入力。
    /// </summary>
    public enum FlowScreen { Title, Select, Intro, Play, Paused, Result, Measure, Measured, OffsetEntry }

    /// <summary>
    /// 操作。入力層は物理キーごとに番号（<c>source</c>）を付けて送る。矢印はメニューの移動とポーズのゲームの操作を兼ねる。
    /// 数字・マイナス・消すは補正値の数値入力だけで使う。
    /// </summary>
    public enum FlowKey
    {
        Up, Down, Left, Right, Space, F, J, Confirm, Back, List, Apply,
        Digit0, Digit1, Digit2, Digit3, Digit4, Digit5, Digit6, Digit7, Digit8, Digit9, Minus, Erase,
    }

    /// <summary>
    /// 打鍵音の鳴らし方。押した時に鳴らす音は、出力の遅れ（Bluetooth なら 150 ms 以上）だけ必ず遅れて聞こえる。
    /// 譜面どおりは打鍵音を曲に書き込んで対象の時刻に鳴らす（遅れが大きくても曲とそろうが、押さなくても鳴る）。
    /// </summary>
    public enum TapSound { OnPress, OnChart, Off }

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

        /// <summary>再開のとき、今から曲を予約するまでの余裕（秒）。この間と出力の遅れの間は、表示と判定を止めた位置に置く。</summary>
        public const double ResumeLeadSeconds = 0.1;

        public const int PendingLimit = 64;
        public const int MaxKeySources = 64;
        public const int RecordLimit = 4096;

        /// <summary>タイトルの項目：あそぶ・ずれを測る・補正値を入力・打鍵音。補正の ±5 ms は ←→。</summary>
        public const int TitleItems = 4;

        public const int TitlePlay = 0;
        public const int TitleMeasure = 1;
        public const int TitleEntry = 2;
        public const int TitleTapSound = 3;
        public const int PauseItems = 2;
        public const int ResultItems = 3;

        /// <summary>ずれ測定の結果の項目：もう一度測る・タイトルへ。</summary>
        public const int MeasuredItems = 2;

        /// <summary>数値入力の項目：決定・やめる。</summary>
        public const int EntryItems = 2;

        /// <summary>数値入力で打てる数字の桁数（符号を除く）。</summary>
        public const int EntryDigits = 3;

        private const int KeyCount = (int)FlowKey.Erase + 1;
        private const int NoClick = -1;

        private readonly List<Input> _queue = new();
        private readonly ulong[] _held = new ulong[KeyCount];
        private readonly ulong[] _stale = new ulong[KeyCount];
        private readonly ulong[] _pausedHeld = new ulong[KeyCount];
        private readonly List<long> _taps = new();
        private readonly List<FlowEvent> _events = new();
        private readonly List<InputRecord> _records = new();
        private readonly Rank[] _best;
        private readonly RhythmRules _rules;
        private readonly FlowSettings _settings;
        private double _now = double.NaN;
        private double _resumeAt = double.NegativeInfinity;
        private double _steppedTo = double.NegativeInfinity;
        private bool _applied;
        private bool _entryFresh;

        public RhythmFlow(ChartBook book, RhythmRules rules, FlowSettings settings, int offsetMs)
        {
            Book = book ?? throw new ArgumentNullException(nameof(book));
            _rules = (rules ?? throw new ArgumentNullException(nameof(rules))).Clone();
            _rules.Validate();
            _settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Copy().Validated();
            if (!Calibration.ValidOffset(offsetMs)) { throw new ArgumentOutOfRangeException(nameof(offsetMs)); }

            Offset = offsetMs;
            MeasureChart = Calibration.MeasureChart(_settings.MeasureClicks);
            _best = new Rank[book.Charts.Count];
            Records = _records.AsReadOnly();
        }

        public ChartBook Book { get; }
        /// <summary>検証済みの設定の複製（書き換えても演奏には効かない）。</summary>
        public FlowSettings Settings => _settings.Copy();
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

        /// <summary>ずれ測定の譜面（単調なクリック）。</summary>
        public Chart MeasureChart { get; }

        /// <summary>今鳴らす曲の譜面（ずれ測定の画面では測定の譜面）。</summary>
        public Chart SongChart => Screen is FlowScreen.Measure or FlowScreen.Measured ? MeasureChart : Chart;

        /// <summary>ずれ測定で押した数。</summary>
        public int TapCount => _taps.Count;

        /// <summary>最後のずれ測定の結果（測定の結果の画面だけ）。</summary>
        public Measurement? Measurement { get; private set; }

        /// <summary>最後のずれ測定の前の補正値。</summary>
        public int MeasuredFrom { get; private set; }

        /// <summary>数値入力の画面で打った文字（符号と数字）。</summary>
        public string EntryText { get; private set; } = string.Empty;

        /// <summary>数値入力を決定できなかった理由（なければ null）。</summary>
        public string? EntryError { get; private set; }

        /// <summary>打鍵音の鳴らし方。</summary>
        public TapSound TapSound { get; private set; }

        /// <summary>今鳴らす曲に打鍵音を書き込むか（演奏中で、譜面どおりのとき）。</summary>
        public bool SongHasHits => TapSound == TapSound.OnChart && Screen is not (FlowScreen.Measure or FlowScreen.Measured);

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

        /// <summary>最後に再開したとき、曲を鳴らし直す DSP 時刻。</summary>
        public double MusicResumeDsp { get; private set; }

        /// <summary>最後に再開したとき、曲を鳴らし直すサンプル（止めた時の補正前の再生位置。負なら曲の前）。</summary>
        public long MusicResumeSample { get; private set; }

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

        /// <summary>保存していた打鍵音の鳴らし方を戻す。</summary>
        public void SetTapSound(TapSound mode)
        {
            if (!Enum.IsDefined(typeof(TapSound), mode)) { throw new ArgumentOutOfRangeException(nameof(mode)); }
            TapSound = mode;
        }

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

        /// <summary>
        /// フォーカスを失った：溜まった入力と押している状態を捨て、遊んでいたら一時停止にする。
        /// 押していた操作キーは、止めた位置（表示の位置）で離したとみなす（溜めの途中なら早く離したことになる）。
        /// </summary>
        public void FocusLost()
        {
            _queue.Clear();
            if (Screen == FlowScreen.Play)
            {
                for (var k = 0; k < KeyCount; k++) { ReleaseAtStop(k, _held[k] & ~_stale[k]); }
            }
            else if (Screen == FlowScreen.Paused)
            {
                for (var k = 0; k < KeyCount; k++) { ReleaseAtStop(k, _pausedHeld[k]); }
            }

            Array.Clear(_pausedHeld, 0, _pausedHeld.Length);
            Array.Clear(_held, 0, _held.Length);
            Array.Clear(_stale, 0, _stale.Length);
            if (Screen == FlowScreen.Play) { Pause(); }
            else if (Screen == FlowScreen.Measure) { CancelMeasure(); }
        }

        /// <summary>
        /// 音声の構成が変わった（出力の機器・バッファ・DSP 時計の巻き戻り）。時刻の対応が切れるので、溜まった入力を捨て、
        /// 出力の遅れを測り直し、演奏中なら一覧へ戻し、ずれ測定中なら補正値を変えずにやめる。
        /// </summary>
        public void AudioReset(double latency)
        {
            SetLatency(latency);
            _queue.Clear();
            _now = double.NaN;
            if (Screen is FlowScreen.Play or FlowScreen.Paused) { ToSelect(FlowEvent.Aborted); }
            else if (Screen == FlowScreen.Measure) { CancelMeasure(); }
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

            if (Screen == FlowScreen.Play) { StepPlayTo(now); }
            else if (Screen == FlowScreen.Measure) { StepMeasure(now); }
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
            var bit = 1UL << input.Source;
            if (!input.Down)
            {
                if ((_held[k] & bit) == 0) { return; }
                var live = (_stale[k] & bit) == 0;
                if (Screen == FlowScreen.Paused) { ReleaseAtStop(k, _pausedHeld[k] & bit); }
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
                if (input.Key == FlowKey.Back)
                {
                    // 止める前に押した時刻まで進める（フレームの分け方によらず同じ位置で止まる）。曲が終われば止めない。
                    StepPlayTo(input.Time);
                    if (Screen == FlowScreen.Play) { Pause(); }
                }
                else if (GameKeyOf(input.Key) is { } pressed) { Play(pressed, true, input.Time); }
                return;
            }

            if (Screen == FlowScreen.Measure)
            {
                if (input.Key == FlowKey.Back) { CancelMeasure(); }
                else if (input.Key == FlowKey.Space) { MeasureTap(input.Time); }
                return;
            }

            Act(input.Key);
        }

        /// <summary>押下・解放を時刻で当てる。再開の直後で曲がまだ鳴っていない間の時刻は、止めた位置に寄せる。</summary>
        private void Play(GameKey key, bool down, double time) => Hit(key, down, SampleAt(Math.Max(time, _resumeAt)));

        /// <summary>一時停止の前から押していたキー（<paramref name="bits"/>）を、止めた位置で離したとして当てる。</summary>
        private void ReleaseAtStop(int k, ulong bits)
        {
            if (bits == 0 || Performance == null || GameKeyOf((FlowKey)k) is not { } key) { return; }
            _pausedHeld[k] &= ~bits;
            Hit(key, false, Position);
        }

        private void Hit(GameKey key, bool down, long sample)
        {
            var performance = Performance!;
            if (performance.Game.Map(key, down) == null) { return; }
            if (sample < 0) { return; }

            var late = sample < performance.Position;
            if (late)
            {
                sample = performance.Position;
                LateInputs++;
            }

            var result = performance.Input(key, down, sample);
            if (_records.Count < RecordLimit) { _records.Add(new InputRecord(Round, key, down, sample, result, late)); }
            // 押した時の音は「押した時」だけ。空打ちの音は「なし」以外で鳴らす（遅れて聞こえても失敗の知らせには足りる）。
            if (down && result == InputResult.Stray && TapSound != TapSound.Off) { _events.Add(FlowEvent.Stray); }
            else if (down && result != InputResult.Rejected && result != InputResult.Stray && TapSound == TapSound.OnPress) { _events.Add(FlowEvent.Tapped); }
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

        /// <summary>演奏を時刻まで進める。前に進めた時刻より前の時刻（遅れて届いた入力）では戻さない。</summary>
        private void StepPlayTo(double now)
        {
            if (now <= _steppedTo) { return; }
            _steppedTo = now;
            var performance = Performance!;
            var at = Math.Max(now, _resumeAt);
            Played = PlayedAt(at);
            Position = SampleAt(at);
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
                FlowScreen.Measured => MeasuredItems,
                FlowScreen.OffsetEntry => EntryItems,
                _ => 0,
            };
            if (item >= items) { return; }
            if (Screen != FlowScreen.Intro) { Cursor = item; }
            Act(FlowKey.Confirm);
        }

        private void Act(FlowKey key)
        {
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (key is FlowKey.Up or FlowKey.Down) { Move(key, TitleItems); }
                    else if (key == FlowKey.Confirm) { TitleChoose(Cursor); }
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
                case FlowScreen.Measured:
                    if (key is FlowKey.Up or FlowKey.Down) { Move(key, MeasuredItems); }
                    else if (key == FlowKey.Confirm && Cursor == 0) { StartMeasure(); }
                    else if (key is FlowKey.Confirm or FlowKey.Back or FlowKey.List) { Enter(FlowScreen.Title, TitleMeasure, FlowEvent.MenuBack); }
                    break;
                case FlowScreen.OffsetEntry:
                    if (key is FlowKey.Up or FlowKey.Down) { Move(key, EntryItems); }
                    else if (key == FlowKey.Confirm && Cursor == 0) { CommitEntry(); }
                    else if (key is FlowKey.Confirm or FlowKey.Back) { Enter(FlowScreen.Title, TitleEntry, FlowEvent.MenuBack); }
                    else if (key >= FlowKey.Digit0) { Edit(key); }
                    break;
                default:
                    break;
            }
        }

        private void TitleChoose(int item)
        {
            switch (item)
            {
                case TitlePlay:
                    Enter(FlowScreen.Select, GameIndex, FlowEvent.MenuConfirm);
                    break;
                case TitleMeasure:
                    StartMeasure();
                    break;
                case TitleEntry:
                    EntryText = Offset.ToString(CultureInfo.InvariantCulture);
                    EntryError = null;
                    _entryFresh = true;
                    Enter(FlowScreen.OffsetEntry, 0, FlowEvent.MenuConfirm);
                    break;
                default:
                    TapSound = (TapSound)(((int)TapSound + 1) % 3);
                    _events.Add(FlowEvent.MenuMove);
                    break;
            }
        }

        /// <summary>数値入力の 1 打。最初の数字・マイナスは今の値を置き換える。</summary>
        private void Edit(FlowKey key)
        {
            var text = _entryFresh && key != FlowKey.Erase ? string.Empty : EntryText;
            _entryFresh = false;
            if (key == FlowKey.Erase)
            {
                if (text.Length > 0) { text = text.Substring(0, text.Length - 1); }
            }
            else if (key == FlowKey.Minus)
            {
                text = (text.Length > 0 && text[0] == '-') ? text.Substring(1) : "-" + text;
            }
            else
            {
                var digits = (text.Length > 0 && text[0] == '-') ? text.Length - 1 : text.Length;
                if (digits >= EntryDigits) { return; }
                text += (char)('0' + (key - FlowKey.Digit0));
            }

            EntryText = text;
            EntryError = null;
            _events.Add(FlowEvent.MenuMove);
        }

        private void CommitEntry()
        {
            if (!int.TryParse(EntryText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            {
                EntryError = Texts.EntryEmpty;
                _events.Add(FlowEvent.Stray);
                return;
            }

            if (!Calibration.ValidOffset(value))
            {
                EntryError = Texts.EntryRange;
                _events.Add(FlowEvent.Stray);
                return;
            }

            if (value != Offset)
            {
                Offset = value;
                _events.Add(FlowEvent.OffsetChanged);
            }

            Enter(FlowScreen.Title, TitleEntry, FlowEvent.MenuConfirm);
        }

        private void StartMeasure()
        {
            Round++;
            Performance = null;
            Stats = null;
            Measurement = null;
            MeasuredFrom = Offset;
            _taps.Clear();
            _records.Clear();
            LateInputs = 0;
            StartDsp = _now + _settings.LeadInSeconds;
            Played = PlayedAt(_now);
            Position = Played;
            Enter(FlowScreen.Measure, 0, FlowEvent.PlayStarted);
        }

        /// <summary>ずれ測定の押下。補正をかけない再生位置で記録する。</summary>
        private void MeasureTap(double time)
        {
            var sample = PlayedAt(time);
            if (sample < 0 || sample > MeasureChart.Length || _taps.Count >= RecordLimit) { return; }
            // 押した音は鳴らさない（出力の遅れだけ遅れて聞こえ、クリックに合わせる妨げになる）。
            _taps.Add(sample);
        }

        private void StepMeasure(double now)
        {
            // ずれ測定は補正をかけずに進める（測った値がそのまま補正値になる）。
            Played = PlayedAt(now);
            Position = Played;
            if (Played < MeasureChart.Length) { return; }

            var measurement = Calibration.Measure(MeasureChart, _taps);
            Measurement = measurement;
            if (measurement.Offset is { } offset && offset != Offset)
            {
                Offset = offset;
                _events.Add(FlowEvent.OffsetChanged);
            }

            Enter(FlowScreen.Measured, 0, FlowEvent.Finished);
        }

        private void CancelMeasure()
        {
            _taps.Clear();
            Enter(FlowScreen.Title, TitleMeasure, FlowEvent.Aborted);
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
            StartDsp = _now + _settings.LeadInSeconds;
            LateInputs = 0;
            Stats = null;
            _records.Clear();
            _resumeAt = double.NegativeInfinity;
            _steppedTo = _now;
            Played = PlayedAt(_now);
            Position = SampleAt(_now);
            Enter(FlowScreen.Play, 0, FlowEvent.PlayStarted);
        }

        /// <summary>一時停止。押していた操作キーを覚え、再開したときに押したままなら離しを効かせる（溜めを続けられる）。</summary>
        private void Pause()
        {
            for (var k = 0; k < KeyCount; k++)
            {
                _pausedHeld[k] = GameKeyOf((FlowKey)k) != null ? _held[k] & ~_stale[k] : 0;
            }

            Enter(FlowScreen.Paused, 0, FlowEvent.Paused);
        }

        /// <summary>
        /// 再開。止めた時の再生位置（<see cref="Played"/>）の音を、今から <see cref="ResumeLeadSeconds"/> 後に鳴らし直す。
        /// その音が聞こえる（出力の遅れの後）まで、表示と判定は止めた位置に置くので、止めた位置からの音を飛ばさない。
        /// </summary>
        private void Resume()
        {
            var at = _now + ResumeLeadSeconds;
            MusicResumeDsp = at;
            MusicResumeSample = Played;
            StartDsp = at - (Played / (double)Clock.SampleRate);
            _resumeAt = at + Latency;
            _steppedTo = _now;
            Enter(FlowScreen.Play, 0, FlowEvent.Resumed);

            // 一時停止の前から押したままの操作キーは、押し直さなくても離しを効かせる。
            for (var k = 0; k < KeyCount; k++) { _stale[k] &= ~(_pausedHeld[k] & _held[k]); }
            Array.Clear(_pausedHeld, 0, _pausedHeld.Length);
        }

        private void ToSelect(FlowEvent sound)
        {
            Array.Clear(_pausedHeld, 0, _pausedHeld.Length);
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
