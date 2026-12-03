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
        Playing,
        Paused,
        Result,
    }

    /// <summary>
    /// Flow が Core へ渡した命令の記録（<see cref="Index"/> はその試合で 1 から数えた通し番号）。操縦役とテストが、命令・試合・結果・当たったマスまで照合する（067・068）。
    /// </summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int serial, long tick, SurvivalCommand command, Outcome outcome, int cell)
        {
            Index = index;
            Serial = serial;
            Tick = tick;
            Command = command;
            Outcome = outcome;
            Cell = cell;
        }

        public int Index { get; }
        public int Serial { get; }

        /// <summary>当てた時点の Tick。</summary>
        public long Tick { get; }
        public SurvivalCommand Command { get; }
        public Outcome Outcome { get; }

        /// <summary>命令が当たったマス：採り始めた採集物・置いた火・くべた火（それ以外と拒否は -1）。</summary>
        public int Cell { get; }

        public override string ToString() => $"#{Index}（試合 {Serial}・Tick {Tick}）{Command} {Outcome} マス {Cell}";
    }

    /// <summary>
    /// 画面の流れと、入力を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む Tick に効かせる（022・062 と同じ時計）。時刻まで Tick を進めて画面が変わったら、その入力と同じフレームの残りを捨てる（061）。
    /// 押している移動キーはキーごとに持ち（035）、反対の 2 つを押していたら後に押した方が効く。採集・クラフト・使う・捨てるは当てた時点で Core の命令にする。
    /// 一時停止・フォーカス喪失の間は Tick が止まり、押しているキーを捨てる（044）。
    /// </summary>
    public sealed class SurvivalFlow
    {
        public const int TitleStart = 0;
        public const int TitleHowTo = 1;
        public const int TitleQuit = 2;
        public const int TitleCount = 3;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseCount = 2;

        public const int ResultAgain = 0;
        public const int ResultTitle = 1;
        public const int ResultCount = 2;

        /// <summary>命令の記録を残す数（古いものから捨てる）。</summary>
        public const int LogSize = 64;

        private readonly SurvivalRules _rules;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<(InputButton Button, int Key)> _held = new();
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;
        private int _noticeTicks;
        private double _focusRegainedAt = double.NaN;
        private readonly List<CommandRecord> _log = new();
        private readonly ReadOnlyCollection<CommandRecord> _logView;

        public SurvivalFlow(SurvivalConfig config, int firstSeed, FlowSettings? settings = null)
        {
            settings ??= new FlowSettings();
            var errors = settings.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _rules = SurvivalRules.Create(config);
            _settings = settings.Copy();
            _nextSeed = firstSeed;
            _logView = _log.AsReadOnly();
        }

        public SurvivalRules Rules => _rules;

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版。画面の切り替え・メニューの選択・案内の変化で進む。</summary>
        public int Version { get; private set; }

        public AudioCues Cues { get; } = new();
        public bool QuitRequested { get; private set; }
        public bool HasFocus { get; private set; } = true;
        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる試合（タイトル・遊び方では null）。結果の画面でも最後の試合を持つ。</summary>
        public SurvivalRun? Run { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        /// <summary>拒否の理由の案内（空なら出さない）。</summary>
        public string Notice { get; private set; } = "";

        /// <summary>最後に拒否された理由（テスト・操縦役の確認用）。</summary>
        public Reject LastRefusal { get; private set; }

        /// <summary>今の試合で Core に渡した命令の数と、受理された数（試合ごとに 0 から）。</summary>
        public int CommandsSent { get; private set; }
        public int CommandsAccepted { get; private set; }

        /// <summary>今の試合の最近の命令の記録（<see cref="LogSize"/> 件まで、古い順）。</summary>
        public IReadOnlyList<CommandRecord> Log => _logView;

        // ---- 入力 ----

        /// <summary>意図をためる。フォーカスを失っている間に届いた意図は、戻った後にも当てない（捨てる）。</summary>
        public void Enqueue(Intent intent)
        {
            if (!HasFocus) { return; }
            _intents.Enqueue(intent);
        }

        public void Press(InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Press(button, key, time));

        public void Release(InputButton button, int key = 0, double time = double.NaN) => Enqueue(Intent.Release(button, key, time));

        /// <summary>1 フレームの処理：たまった入力を起きた順に、その時刻までの Tick を進めてから当てはめ、最後に <paramref name="now"/>（秒）までの Tick を進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now)) { _now = now; }
            _frameBudget = _settings.MaxTicksPerFrame;
            while (_intents.Count > 0)
            {
                var intent = _intents.Dequeue();
                var time = double.IsFinite(intent.Time) ? Math.Min(intent.Time, now) : _now;
                var screen = Screen;
                AdvanceTo(time);
                if (time > _now) { _now = time; }

                // その時刻までの Tick で画面が変わった（終わった）なら、この入力は前の画面で押したもの。残りも捨てる
                if (Screen != screen)
                {
                    _intents.Clear();
                    break;
                }

                ApplyOne(intent);
            }

            AdvanceTo(now);
            if (now > _now) { _now = now; }
        }

        /// <summary>時計を使わずに、たまった入力を当ててから Tick を進める（テスト・撮影・操縦役）。</summary>
        public void StepTicks(int ticks)
        {
            FlushIntents();
            for (var i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0) { ApplyOne(_intents.Dequeue()); }
        }

        /// <summary>
        /// フォーカスを失ったら保留の入力と押しているキーを捨て、試合中なら一時停止にする（戻っても手で再開する）。
        /// 戻った時刻 <paramref name="time"/> の前後 <see cref="FlowSettings.FocusGuardSeconds"/> のクリックは、ウィンドウを選び直すクリックとして捨てる（010）。
        /// </summary>
        public void OnFocusChanged(bool hasFocus, double time = double.NaN)
        {
            HasFocus = hasFocus;
            if (hasFocus)
            {
                _focusRegainedAt = time;
                return;
            }

            _intents.Clear();
            _held.Clear();
            if (Screen == FlowScreen.Playing) { Pause(); }
        }

        /// <summary>時刻 <paramref name="time"/> のクリックを受け付けるか（フォーカスがあり、戻った直後でない）。</summary>
        public bool AcceptsPointerAt(double time) =>
            HasFocus && !(double.IsFinite(_focusRegainedAt) && double.IsFinite(time) && Math.Abs(time - _focusRegainedAt) <= _settings.FocusGuardSeconds);

        /// <summary>押しているキーから決まる歩く向き（反対の 2 つは後に押した方）。</summary>
        public (int Dx, int Dy) HeldMove()
        {
            var dx = 0;
            var dy = 0;
            foreach (var (button, _) in _held)
            {
                switch (button)
                {
                    case InputButton.Right: dx = 1; break;
                    case InputButton.Left: dx = -1; break;
                    case InputButton.Up: dy = 1; break;
                    case InputButton.Down: dy = -1; break;
                    default: break;
                }
            }

            return (dx, dy);
        }

        // ---- 内部：時計 ----

        private bool IsTicking => Screen == FlowScreen.Playing && HasFocus;

        private void AdvanceTo(double time)
        {
            if (!IsTicking) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.TickRate);
            if (elapsed <= _ticksDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget) { _ticksDone = target - _frameBudget; }
            while (_ticksDone < target && IsTicking && _frameBudget > 0)
            {
                _ticksDone++;
                _frameBudget--;
                TickOnce();
            }
        }

        private void RestartClock()
        {
            _origin = double.IsNaN(_now) ? 0 : _now;
            _ticksDone = 0;
        }

        private void TickOnce()
        {
            if (!IsTicking) { return; }
            if (_noticeTicks > 0 && --_noticeTicks == 0)
            {
                Notice = "";
                Version++;
            }

            var run = Run!;
            var (dx, dy) = HeldMove();
            run.SetMove(dx, dy);
            run.Step();
            Collect(run, 0);
            if (run.Finished) { ToResult(); }
        }

        /// <summary>出来事から音の合図を決める（<paramref name="from"/> 番目から。命令の直後は命令が足した分だけ拾う、060）。</summary>
        private void Collect(SurvivalRun run, int from)
        {
            var events = run.Events;
            for (var i = from; i < events.Count; i++)
            {
                var e = events[i];
                switch (e.Kind)
                {
                    case SurvivalEventKind.GatherStarted: Cues.GatherStart++; break;
                    case SurvivalEventKind.Gathered: Cues.Gathered++; break;
                    case SurvivalEventKind.Crafted: Cues.Crafted++; break;
                    case SurvivalEventKind.FirePlaced: Cues.FirePlaced++; break;
                    case SurvivalEventKind.Ate: Cues.Ate++; break;
                    case SurvivalEventKind.Fed: Cues.Fed++; break;
                    case SurvivalEventKind.TorchLit: Cues.TorchLit++; break;
                    case SurvivalEventKind.FireOut: Cues.FireOut++; break;
                    case SurvivalEventKind.DarkHurt:
                    case SurvivalEventKind.StarveHurt:
                        Cues.Hurt++;
                        break;
                    case SurvivalEventKind.PhaseChanged:
                        switch ((DayPhase)e.Value)
                        {
                            case DayPhase.Dusk: Cues.Dusk++; break;
                            case DayPhase.Night: Cues.Night++; break;
                            default: Cues.Dawn++; break;
                        }

                        break;
                    case SurvivalEventKind.Won: Cues.Won++; break;
                    case SurvivalEventKind.Lost: Cues.Lost++; break;
                    default: break;
                }
            }
        }

        // ---- 内部：入力 ----

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            Apply(intent);
            if (Screen != screen) { _intents.Clear(); }
        }

        private void Apply(Intent intent)
        {
            // フォーカスを失っている間は当てはめない（喪失の通知の後に届いた入力も遷移させない）
            if (!HasFocus) { return; }
            if (Screen == FlowScreen.Playing)
            {
                ApplyPlaying(intent);
                return;
            }

            if (intent.Kind == IntentKind.Menu)
            {
                if (intent.Version != Version || !AcceptsPointerAt(intent.Time)) { return; }
                var count = Screen switch { FlowScreen.Title => TitleCount, FlowScreen.Paused => PauseCount, FlowScreen.Result => ResultCount, _ => 0 };
                if (intent.Index < 0 || intent.Index >= count) { return; }
                MenuCursor = intent.Index;
                Confirm();
                return;
            }

            if (intent.Kind != IntentKind.Button || !intent.Pressed) { return; }
            switch (Screen)
            {
                case FlowScreen.HowTo:
                    if (intent.Button is InputButton.Confirm or InputButton.Cancel or InputButton.Gather) { ToTitle(); }
                    break;
                case FlowScreen.Paused when intent.Button == InputButton.Cancel:
                    Resume();
                    break;
                case FlowScreen.Title:
                case FlowScreen.Paused:
                case FlowScreen.Result:
                    Menu(intent.Button);
                    break;
                default:
                    break;
            }
        }

        private void ApplyPlaying(Intent intent)
        {
            var run = Run!;
            switch (intent.Kind)
            {
                case IntentKind.Button:
                    switch (intent.Button)
                    {
                        case InputButton.Cancel:
                            if (intent.Pressed) { Pause(); }
                            return;
                        case InputButton.Up:
                        case InputButton.Down:
                        case InputButton.Left:
                        case InputButton.Right:
                            _held.RemoveAll(h => h.Button == intent.Button && h.Key == intent.Key);
                            if (intent.Pressed) { _held.Add((intent.Button, intent.Key)); }
                            return;
                        case InputButton.Gather:
                            if (intent.Pressed) { Command(run, SurvivalCommand.Gather()); }
                            return;
                        default:
                            return;
                    }

                case IntentKind.Craft:
                    Command(run, SurvivalCommand.Craft(intent.Index));
                    return;
                case IntentKind.Slot:
                    // 枠の意図は押したときに描かれていた品目を必ず持つ（空の枠を押した意図は作らない）。品目のない意図は照合できないので当てない
                    if (!AcceptsPointerAt(intent.Time) || intent.Item == ItemKind.None) { return; }
                    Command(run, intent.Discard ? SurvivalCommand.Discard(intent.Index, intent.Item) : SurvivalCommand.Use(intent.Index, intent.Item));
                    return;
                default:
                    return;
            }
        }

        private void Command(SurvivalRun run, SurvivalCommand command)
        {
            var before = run.Events.Count;
            CommandsSent++;
            var tick = run.Tick;
            var outcome = run.Apply(command);
            _log.Add(new CommandRecord(CommandsSent, Serial, tick, command, outcome, outcome.Accepted ? CellOf(run, before) : -1));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            if (outcome.Accepted)
            {
                CommandsAccepted++;
                Collect(run, before);
                return;
            }

            LastRefusal = outcome.Reason;
            Cues.Reject++;
            Notice = Texts.Refusal(outcome.Reason);
            _noticeTicks = _settings.NoticeTicks;
            Version++;
        }

        /// <summary>命令が足した出来事から、当たったマス（採り始めた・置いた・くべた）を探す。</summary>
        private static int CellOf(SurvivalRun run, int from)
        {
            var events = run.Events;
            for (var i = from; i < events.Count; i++)
            {
                var e = events[i];
                if (e.Kind is SurvivalEventKind.GatherStarted or SurvivalEventKind.FirePlaced or SurvivalEventKind.Fed) { return e.Cell; }
            }

            return -1;
        }

        private void Menu(InputButton button)
        {
            var count = Screen switch { FlowScreen.Title => TitleCount, FlowScreen.Paused => PauseCount, _ => ResultCount };
            switch (button)
            {
                case InputButton.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputButton.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputButton.Confirm:
                case InputButton.Gather:
                    Confirm();
                    break;
                default:
                    break;
            }
        }

        private void Confirm()
        {
            Cues.Choose++;
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (MenuCursor == TitleStart) { StartNew(); }
                    else if (MenuCursor == TitleHowTo) { SetScreen(FlowScreen.HowTo); }
                    else { QuitRequested = true; }
                    break;
                case FlowScreen.Paused:
                    if (MenuCursor == PauseResume) { Resume(); }
                    else { ToTitle(); }
                    break;
                case FlowScreen.Result:
                    if (MenuCursor == ResultAgain) { StartNew(); }
                    else { ToTitle(); }
                    break;
                default:
                    break;
            }
        }

        /// <summary>新しい試合（1 試合 = 1 シード。時刻を読み直さず、起動時の値から試合ごとに進める、010）。</summary>
        public void StartNew()
        {
            var seed = _nextSeed;
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            StartWithSeed(seed);
        }

        /// <summary>シードを決めて試合を始める（撮影・テスト）。</summary>
        public void StartWithSeed(int seed)
        {
            Run = new SurvivalRun(_rules, seed);
            Serial++;
            CommandsSent = 0;
            CommandsAccepted = 0;
            _log.Clear();
            _held.Clear();
            ClearNotice();
            LastRefusal = Reject.None;
            SetScreen(FlowScreen.Playing);
        }

        private void ToResult()
        {
            _held.Clear();
            ClearNotice();
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
        }

        private void Pause()
        {
            _held.Clear();
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume() => SetScreen(FlowScreen.Playing);

        private void ToTitle()
        {
            Run = null;
            MenuCursor = TitleStart;
            _held.Clear();
            ClearNotice();
            SetScreen(FlowScreen.Title);
        }

        private void ClearNotice()
        {
            Notice = "";
            _noticeTicks = 0;
        }

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            RestartClock();
            Version++;
        }
    }
}
