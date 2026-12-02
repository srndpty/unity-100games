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

    /// <summary>Flow が Core へ送った命令の記録（<see cref="Index"/> は 1 から数えた通し番号）。操縦役とテストが、命令・試合・結果まで照合する。</summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int serial, long tick, ColonyCommand command, Outcome outcome)
        {
            Index = index;
            Serial = serial;
            Tick = tick;
            Command = command;
            Outcome = outcome;
        }

        public int Index { get; }
        public int Serial { get; }

        /// <summary>送った時点の Tick。</summary>
        public long Tick { get; }
        public ColonyCommand Command { get; }
        public Outcome Outcome { get; }

        public override string ToString() => $"#{Index}（試合 {Serial}・Tick {Tick}）{Command} {Outcome}";
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作（間接指示）を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む刻みに効かせる（022・056）。その時刻までの刻みで画面・試合・クリックの版が変わったら、その入力と残りを捨てる（060・061）。
    /// 時計は試合の画面でだけ <see cref="FlowSettings.StepRate"/> 刻み/秒で進み、Core の Tick は 1 倍で 2 刻みに 1 回、3 倍で 1 刻みに 1.5 回進む
    /// （速さを替えても時計を初期化しない）。時間を止めても刻みは進み（案内が消える）、Core は進まない。指示は止めている間も出せる。
    /// 一時停止メニュー・フォーカス喪失の間は刻みも止まる（044）。
    /// 試合は 1 試合 = 1 シードで、再プレイは起動時のシードから試合ごとに進めた新しいシード（010）。
    /// </summary>
    public sealed class ColonyFlow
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

        private const int LogSize = 64;

        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<CommandRecord> _log = new();
        private readonly ReadOnlyCollection<CommandRecord> _logView;
        private readonly int _baseSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _stepsDone;
        private int _frameBudget;
        private int _subTicks;
        private double _focusRegainedAt = double.NaN;
        private GameSpeed _resumeSpeed = GameSpeed.Normal;
        private int _dragVersion;
        private ToolKind _dragTool;

        public ColonyFlow(ColonyConfig config, int baseSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            _logView = _log.AsReadOnly();
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            Rules = ColonyRules.Create(config);
            _settings = settings.Copy();
            _baseSeed = baseSeed;
        }

        public ColonyRules Rules { get; }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>表示の版。画面・道具・選んだ住民・速さ・案内の変化と、試合の Tick で進む（HUD の書き換えの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>クリック・ドラッグの照合に使う版。画面が替わるたびに進む。</summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる試合（タイトル・遊び方では null。結果の画面では終わった試合）。</summary>
        public ColonyRun? Run { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        /// <summary>今の試合のシード。</summary>
        public int Seed { get; private set; }

        public ToolKind Tool { get; private set; } = ToolKind.Stockpile;

        /// <summary>札を開いている住民。</summary>
        public int Selected { get; private set; }

        /// <summary>ドラッグを始めたマス（ドラッグ中でなければ −1）。</summary>
        public int DragCell { get; private set; } = -1;

        public PointerButton DragButton { get; private set; }

        public GameSpeed Speed { get; private set; } = GameSpeed.Normal;

        /// <summary>画面に出す案内（拒否の理由・指示の結果・出来事）。空なら出さない。</summary>
        public string Notice { get; private set; } = "";

        public bool NoticeIsWarning { get; private set; }

        public int NoticeSteps { get; private set; }

        /// <summary>Core へ送った命令の数（操縦役とテストの照合）。</summary>
        public int Executed { get; private set; }

        public Outcome LastOutcome { get; private set; }

        /// <summary>命令の記録（古い順に最大 64 件。操縦役の照合に使うので、書き換えられない窓口で公開する）。</summary>
        public IReadOnlyList<CommandRecord> Log => _logView;

        public FlowSettings Settings => _settings.Copy();

        /// <summary>試合の通し番号から、その試合のシード（同じ起動では試合ごとに違う、010）。</summary>
        public static int SeedFor(int baseSeed, int serial) => unchecked(baseSeed + (serial * 7919));

        public CommandRecord? Find(int index)
        {
            foreach (var r in _log)
            {
                if (r.Index == index) { return r; }
            }

            return null;
        }

        /// <summary>
        /// ドラッグ（マス <paramref name="from"/> → <paramref name="to"/>）を 1 つの命令にする（プレビューと受付で同じものを使う）。
        /// 右ボタンは 2 マスを角とする矩形の取消。左ボタンは伐採の道具なら矩形の伐採の指定、設備の道具なら矩形に置く。
        /// </summary>
        public static ColonyCommand Resolve(int from, int to, PointerButton button, ToolKind tool)
        {
            if (button == PointerButton.Right) { return ColonyCommand.Cancel(from, to); }
            return tool == ToolKind.Chop ? ColonyCommand.Chop(from, to) : ColonyCommand.Place((StructureKind)tool, from, to);
        }

        /// <summary>
        /// マウスを置いたマスで何が起きるか（プレビュー。状態を変えない）。ドラッグ中ならそのドラッグ、そうでなければ今の道具を 1 マスに。
        /// 試合中でない・地図の外なら null。
        /// </summary>
        public (ColonyCommand Command, Outcome Outcome)? Preview(int hover)
        {
            if (Screen != FlowScreen.Playing || Run == null || !Rules.Map.IsCell(hover)) { return null; }
            var cmd = DragCell >= 0 ? Resolve(DragCell, hover, DragButton, _dragTool) : Resolve(hover, hover, PointerButton.Left, Tool);
            return (cmd, Run.Check(cmd));
        }

        // ---- 入力 ----

        /// <summary>この時刻に押したクリックを受け付けるか（フォーカスが戻った前後のクリックは捨てる、010）。</summary>
        public bool AcceptsPointerAt(double time) =>
            HasFocus && !(double.IsFinite(_focusRegainedAt) && double.IsFinite(time) && Math.Abs(time - _focusRegainedAt) <= _settings.FocusGuardSeconds);

        /// <summary>意図をためる。フォーカスを失っている間に届いた意図は捨てる。</summary>
        public void Enqueue(Intent intent)
        {
            if (!HasFocus) { return; }
            _intents.Enqueue(intent);
        }

        /// <summary>1 フレームの処理：たまった入力を起きた順に、その時刻までの刻みを進めてから当てはめ、最後に <paramref name="now"/>（秒）までの刻みを進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now)) { _now = now; }
            _frameBudget = _settings.MaxStepsPerFrame;
            while (_intents.Count > 0)
            {
                var intent = _intents.Dequeue();
                var time = double.IsFinite(intent.Time) ? Math.Min(intent.Time, now) : _now;
                var screen = Screen;
                var serial = Serial;
                var pick = PickVersion;
                AdvanceTo(time);
                if (time > _now) { _now = time; }

                // その時刻までの刻みで画面が変わった（試合が終わった）なら、この入力は前の画面で押したもの。残りも捨てる
                if (Screen != screen || Serial != serial || PickVersion != pick)
                {
                    _intents.Clear();
                    break;
                }

                ApplyOne(intent);
            }

            AdvanceTo(now);
            if (now > _now) { _now = now; }
        }

        /// <summary>時計を使わずに、たまった入力を当ててから刻みを進める（テスト・撮影）。</summary>
        public void Step(int steps)
        {
            FlushIntents();
            for (var i = 0; i < steps; i++) { StepOnce(); }
        }

        /// <summary>時計を使わずに、Core の Tick を <paramref name="ticks"/> 進める（速さに依らない。テスト・撮影・操縦役）。</summary>
        public void StepTicks(int ticks)
        {
            FlushIntents();
            for (var i = 0; i < ticks && IsTicking; i++) { TickCore(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0) { ApplyOne(_intents.Dequeue()); }
        }

        /// <summary>
        /// フォーカスを失ったら保留の入力とドラッグを捨て、試合中なら一時停止にする（戻っても手で再開する）。
        /// 戻ったときは時刻を覚え、その前後に起きたクリック（ウィンドウを選び直すクリック）を捨てる（010）。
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
            if (Screen == FlowScreen.Playing) { Pause(); }
        }

        /// <summary>撮影とテスト：新しい試合をはじめる（タイトルの「はじめる」と同じ）。シードを渡せば、それで作る。</summary>
        public void StartNew(int? seed = null)
        {
            Serial++;
            Seed = seed ?? SeedFor(_baseSeed, Serial);
            Run = new ColonyRun(Rules, Seed);
            Tool = ToolKind.Stockpile;
            Selected = 0;

            // 試合は時間を止めた状態で始まる（指示を出してから Space で動かす）
            Speed = GameSpeed.Stopped;
            _resumeSpeed = GameSpeed.Normal;
            _subTicks = 0;
            Notice = "";
            NoticeSteps = 0;
            SetScreen(FlowScreen.Playing);
        }

        // ---- 内部：時計 ----

        private bool IsTicking => Run != null && Screen == FlowScreen.Playing && HasFocus;

        private void AdvanceTo(double time)
        {
            if (!IsTicking) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.StepRate);
            if (elapsed <= _stepsDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _stepsDone > _frameBudget) { _stepsDone = target - _frameBudget; }
            while (_stepsDone < target && IsTicking && _frameBudget > 0)
            {
                _stepsDone++;
                _frameBudget--;
                StepOnce();
            }
        }

        private void RestartClock()
        {
            _origin = double.IsNaN(_now) ? 0 : _now;
            _stepsDone = 0;
        }

        private void StepOnce()
        {
            if (!IsTicking) { return; }
            if (NoticeSteps > 0 && --NoticeSteps == 0)
            {
                Notice = "";
                Version++;
            }

            _subTicks += (int)Speed;
            while (_subTicks >= FlowSettings.StepsPerTick && IsTicking)
            {
                _subTicks -= FlowSettings.StepsPerTick;
                TickCore();
            }
        }

        private void TickCore()
        {
            var run = Run!;
            run.Step();
            Version++;
            CollectEvents(run);
            if (run.Result == ColonyOutcome.Playing) { return; }
            if (run.Result == ColonyOutcome.Won) { Cues.Win++; }
            else { Cues.Lose++; }
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
        }

        /// <summary>Tick の出来事を音と案内にする。</summary>
        private void CollectEvents(ColonyRun run)
        {
            foreach (var e in run.Events)
            {
                switch (e.Kind)
                {
                    case ColonyEventKind.Built: Cues.Built++; break;
                    case ColonyEventKind.Chopped: Cues.Chopped++; break;
                    case ColonyEventKind.Harvested: Cues.Harvested++; break;
                    case ColonyEventKind.Cooked: Cues.Cooked++; break;
                    case ColonyEventKind.Interrupted when e.Value == (int)ReasonKind.StarvingInterrupt:
                        Cues.Starving++;
                        SetNotice($"{run.ColonistAt(e.Colonist).Name}が飢えて仕事を中断しました", true);
                        break;
                    case ColonyEventKind.Collapsed:
                        Cues.Collapsed++;
                        SetNotice($"{run.ColonistAt(e.Colonist).Name}が倒れました", true);
                        break;
                    case ColonyEventKind.DayBegan:
                        Cues.Dawn++;
                        SetNotice($"{e.Value} 日目の朝", false);
                        break;
                    default: break;
                }
            }
        }

        // ---- 内部：入力 ----

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            var pick = PickVersion;
            Apply(intent);
            if (Screen != screen || PickVersion != pick) { _intents.Clear(); }
        }

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (intent.IsPointer)
            {
                if ((intent.IsPress && !AcceptsPointerAt(intent.Time)) || intent.Version != PickVersion) { return; }
            }

            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if ((intent.Kind == IntentKind.Pick && intent.Target == PickTarget.Next) || (intent.Kind == IntentKind.Key && intent.Key is InputKey.Confirm or InputKey.Cancel)) { ToTitle(); }
                    break;
                case FlowScreen.Playing:
                    ApplyPlaying(intent);
                    break;
                case FlowScreen.Paused:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyPlaying(Intent intent)
        {
            switch (intent.Kind)
            {
                case IntentKind.DragBegin:
                    // ドラッグは最初に押したボタンが持つ。離すか取り消すまで、別のボタンの押下で上書きしない（067）
                    if (DragCell >= 0 || !Rules.Map.IsCell(intent.Cell)) { return; }
                    DragCell = intent.Cell;
                    DragButton = intent.Button;
                    _dragVersion = intent.Version;
                    _dragTool = Tool;
                    Version++;
                    return;
                case IntentKind.DragEnd:
                    {
                        if (DragCell < 0 || _dragVersion != intent.Version || DragButton != intent.Button) { return; }
                        var from = DragCell;
                        DragCell = -1;
                        Version++;

                        // 地図の外で離したら取り消し
                        if (!Rules.Map.IsCell(intent.Cell)) { return; }
                        Execute(Resolve(from, intent.Cell, intent.Button, _dragTool));
                        return;
                    }

                case IntentKind.DragCancel:
                    CancelDrag();
                    return;
                case IntentKind.Pick:
                    PickPlaying(intent);
                    return;
                default:
                    break;
            }

            switch (intent.Key)
            {
                case InputKey.Cancel:
                    if (DragCell >= 0) { CancelDrag(); }
                    else { Pause(); }
                    break;
                case InputKey.Stop: SetSpeed(Speed == GameSpeed.Stopped ? _resumeSpeed : GameSpeed.Stopped); break;
                case InputKey.Normal: SetSpeed(GameSpeed.Normal); break;
                case InputKey.Fast: SetSpeed(GameSpeed.Fast); break;
                case InputKey.ToolChop: SelectTool(ToolKind.Chop); break;
                case InputKey.NextColonist:
                    Selected = (Selected + 1) % ColonyConfig.ColonistCount;
                    Cues.Cursor++;
                    Version++;
                    break;
                default:
                    if (intent.Key >= InputKey.Tool1 && intent.Key <= InputKey.Tool10)
                    {
                        SelectTool((ToolKind)(intent.Key - InputKey.Tool1 + 1));
                    }

                    break;
            }
        }

        private void PickPlaying(Intent intent)
        {
            switch (intent.Target)
            {
                case PickTarget.Tool when intent.Value >= (int)ToolKind.Bed && intent.Value <= (int)ToolKind.Chop:
                    SelectTool((ToolKind)intent.Value);
                    break;
                case PickTarget.Speed when intent.Value is (int)GameSpeed.Stopped or (int)GameSpeed.Normal or (int)GameSpeed.Fast:
                    SetSpeed((GameSpeed)intent.Value);
                    break;
                case PickTarget.Colonist when intent.Value >= 0 && intent.Value < ColonyConfig.ColonistCount:
                    if (Selected != intent.Value)
                    {
                        Selected = intent.Value;
                        Cues.Cursor++;
                        Version++;
                    }

                    break;
                case PickTarget.Priority when intent.Value >= 0 && intent.Value < ColonyConfig.ColonistCount * Kinds.JobCount:
                    {
                        var colonist = intent.Value / Kinds.JobCount;
                        var job = (JobKind)(intent.Value % Kinds.JobCount);
                        var now = Run!.ColonistAt(colonist).PriorityOf(job);

                        // 押した時に描いていた値から変わっていたら（同じフレームの 2 回押しなど）、描いていた値からの変更を当てない（063）
                        if (now != intent.Shown) { return; }
                        var next = intent.Button == PointerButton.Left ? (now + 1) % 5 : (now + 4) % 5;
                        Execute(ColonyCommand.Priority(colonist, job, next));
                        break;
                    }

                default:
                    break;
            }
        }

        private void CancelDrag()
        {
            if (DragCell < 0) { return; }
            DragCell = -1;
            Version++;
        }

        private void SelectTool(ToolKind tool)
        {
            if (Tool == tool) { return; }
            Tool = tool;
            Cues.Cursor++;
            Version++;
        }

        private void SetSpeed(GameSpeed speed)
        {
            if (Speed == speed) { return; }
            Speed = speed;
            if (speed != GameSpeed.Stopped) { _resumeSpeed = speed; }
            Cues.Cursor++;
            Version++;
        }

        /// <summary>命令を 1 つ送り、結果を記録して音と案内にする。</summary>
        private void Execute(ColonyCommand command)
        {
            var run = Run!;
            var tick = run.Tick;
            var o = run.Apply(command);
            Executed++;
            LastOutcome = o;
            _log.Add(new CommandRecord(Executed, Serial, tick, command, o));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (!o.Accepted)
            {
                Cues.Reject++;
                SetNotice(Texts.RejectText(o.Reason), true);
                return;
            }

            switch (command.Kind)
            {
                case CommandKind.Cancel:
                    Cues.Cancel++;
                    SetNotice("取り消しました（納めた木材は地面に戻ります）", false);
                    break;
                case CommandKind.Chop:
                    Cues.Order++;
                    SetNotice("木に伐採の印を付けました", false);
                    break;
                case CommandKind.Priority:
                    Cues.Order++;
                    SetNotice($"{run.ColonistAt(command.Colonist).Name}の{Texts.JobName(command.Job)}を{PriorityText(command.Value)}にしました（次に仕事を選ぶときから）", false);
                    break;
                default:
                    Cues.Order++;
                    SetNotice(Kinds.IsZone(command.Structure)
                        ? $"{Texts.StructureName(command.Structure)}を作りました"
                        : $"{Texts.StructureName(command.Structure)}の設計図を置きました（木材 {run.Rules.CostOf(command.Structure)} ずつ）", false);
                    break;
            }
        }

        public static string PriorityText(int value) => value == 0 ? "しない" : $"優先度 {value}";

        private void Menu(Intent intent, int count, Action confirm)
        {
            if (intent.Kind == IntentKind.Pick)
            {
                if (intent.Target != PickTarget.Menu || intent.Value < 0 || intent.Value >= count) { return; }
                MenuCursor = intent.Value;
                Version++;
                confirm();
                return;
            }

            if (intent.Kind != IntentKind.Key) { return; }
            switch (intent.Key)
            {
                case InputKey.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Confirm:
                    confirm();
                    break;
                default:
                    break;
            }
        }

        private void ConfirmTitle()
        {
            switch (MenuCursor)
            {
                case TitleStart:
                    Cues.Choose++;
                    StartNew();
                    break;
                case TitleHowTo:
                    Cues.Choose++;
                    SetScreen(FlowScreen.HowTo);
                    break;
                case TitleQuit:
                    QuitRequested = true;
                    break;
                default:
                    throw new InvalidOperationException($"未知の項目 {MenuCursor}");
            }
        }

        private void ConfirmPause()
        {
            Cues.Choose++;
            if (MenuCursor == PauseResume) { Resume(); }
            else { ToTitle(); }
        }

        private void ConfirmResult()
        {
            Cues.Choose++;
            if (MenuCursor == ResultAgain) { StartNew(); }
            else { ToTitle(); }
        }

        private void Pause()
        {
            MenuCursor = PauseResume;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume()
        {
            Cues.Choose++;
            SetScreen(FlowScreen.Playing);
        }

        private void ToTitle()
        {
            Run = null;
            MenuCursor = TitleStart;
            Notice = "";
            NoticeSteps = 0;
            SetScreen(FlowScreen.Title);
        }

        private void SetScreen(FlowScreen screen)
        {
            // 画面が替わるたびに時計を初期化する（一時停止の間の時間は数えず、再開した時刻から数え直す）。ドラッグは捨てる
            Screen = screen;
            DragCell = -1;
            RestartClock();
            PickVersion++;
            Version++;
        }

        private void SetNotice(string text, bool warning)
        {
            Notice = text;
            NoticeIsWarning = warning;
            NoticeSteps = _settings.NoticeSteps;
            Version++;
        }
    }
}
