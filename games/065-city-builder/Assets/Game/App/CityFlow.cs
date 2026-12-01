using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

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
    /// Flow が Core へ送った建設の記録（<see cref="Index"/> は 1 から数えた通し番号）。操縦役とテストが、道具・範囲・費用・試合まで照合する。
    /// </summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int serial, int month, long ticks, BuildTool tool, Vec2i from, Vec2i to, long cost, IReadOnlyList<int> tiles, Outcome outcome)
        {
            Ticks = ticks;
            Tiles = tiles;
            Index = index;
            Serial = serial;
            Month = month;
            Tool = tool;
            From = from;
            To = to;
            Cost = cost;
            Outcome = outcome;
        }

        public int Index { get; }
        public int Serial { get; }

        /// <summary>送った時点の終わった月の数。</summary>
        public int Month { get; }
        public BuildTool Tool { get; }
        public Vec2i From { get; }
        public Vec2i To { get; }

        /// <summary>見積もりの費用（拒否でも記録する）。</summary>
        public long Cost { get; }

        /// <summary>送った時点の Tick（はじめから）。</summary>
        public long Ticks { get; }

        /// <summary>実際に置いた・壊したマス（拒否なら空）。</summary>
        public IReadOnlyList<int> Tiles { get; }
        public Outcome Outcome { get; }

        public override string ToString() => $"#{Index}（試合 {Serial}・{Month} か月）{Tool} {From} → {To}（{Cost} 円）{Outcome}";
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む刻みに効かせる（022・056）。その時刻までの刻みで画面・試合・クリックの版が変わったら、その入力と残りを捨てる（060・061）。
    /// 時計は試合の画面でだけ <see cref="FlowSettings.StepRate"/> 刻み/秒で進み、Core の Tick は速さに応じて 1 倍で 3 刻みに 1 回、3 倍で毎刻み進む
    /// （速さを替えても時計を初期化しない）。時間を止めても刻みは進み（案内が消える）、Core は進まない。一時停止メニュー・フォーカス喪失の間は刻みも止まる（044）。
    /// </summary>
    public sealed class CityFlow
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

        private const int LogSize = 32;

        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<CommandRecord> _log = new();
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _stepsDone;
        private int _frameBudget;
        private int _subTicks;
        private double _focusRegainedAt = double.NaN;
        private GameSpeed _resumeSpeed = GameSpeed.Normal;
        private BuildTool? _dragTool;
        private int _dragVersion;
        private int _seenMonths;
        private int _seenGrowths;

        public CityFlow(CityConfig config, int firstSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            Rules = CityRules.Create(config);
            _settings = settings.Copy();
            _nextSeed = firstSeed;
        }

        public CityRules Rules { get; }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>表示の版。画面・選択・道具・速さ・案内の変化と、試合の Tick で進む（HUD の書き換えの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>クリック・ドラッグの照合に使う版。画面が替わるたびに進む。</summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる試合（タイトル・遊び方では null。結果の画面では終わった試合）。</summary>
        public CityRun? Run { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        /// <summary>選んでいる道具。</summary>
        public BuildTool Tool { get; private set; } = BuildTool.Road;

        /// <summary>ドラッグを始めた（押した）時点の道具。ドラッグ中でなければ null。</summary>
        public BuildTool? DragTool => _dragTool;

        public GameSpeed Speed { get; private set; } = GameSpeed.Normal;

        /// <summary>電力の重ね表示。</summary>
        public bool PowerOverlay { get; private set; }

        /// <summary>画面に出す案内（拒否の理由・建てた費用）。空なら出さない。</summary>
        public string Notice { get; private set; } = "";

        public bool NoticeIsWarning { get; private set; }

        public int NoticeSteps { get; private set; }

        /// <summary>Core へ送った建設の数・最後の結果（操縦役とテストの照合）。</summary>
        public int Executed { get; private set; }

        public Outcome LastOutcome { get; private set; }

        /// <summary>最近送った建設（古い順に最大 32 件）。</summary>
        public IReadOnlyList<CommandRecord> Log => _log;

        public CommandRecord? Find(int index)
        {
            foreach (var r in _log)
            {
                if (r.Index == index) { return r; }
            }

            return null;
        }

        public static string RejectText(Reject reason) => reason switch
        {
            Reject.Finished => "試合は終わっています",
            Reject.OutOfMap => "マップの外です",
            Reject.NothingToBuild => "ここには置けません",
            Reject.NoFunds => "お金が足りません",
            Reject.BadTool => "その道具はありません",
            _ => reason.ToString(),
        };

        public static string ToolName(BuildTool tool) => tool switch
        {
            BuildTool.Road => "道路",
            BuildTool.Line => "電線",
            BuildTool.Residential => "住宅",
            BuildTool.Commercial => "商業",
            BuildTool.Industrial => "工業",
            BuildTool.Plant => "発電所",
            BuildTool.Bulldoze => "撤去",
            _ => tool.ToString(),
        };

        /// <summary>今の試合で建てたときの見積もり（プレビュー。状態を変えない）。試合の画面でなければ null。</summary>
        public BuildPlan? Preview(BuildTool tool, Vec2i from, Vec2i to) => Screen == FlowScreen.Playing && Run != null ? Run.Plan(tool, from, to) : null;

        // ---- 入力 ----

        /// <summary>この時刻に押したクリックを受け付けるか（フォーカスが戻った前後のクリックは捨てる、010）。ドラッグは押した時刻で確かめる。</summary>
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

        /// <summary>時計を使わずに、たまった入力を当ててから刻みを進める（テスト・撮影・操縦役）。</summary>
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
        /// フォーカスを失ったら保留の入力を捨て、試合中なら一時停止にする（戻っても手で再開する）。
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

        /// <summary>撮影とテスト：新しい試合をはじめる（タイトルの「はじめる」と同じ）。</summary>
        public void StartNew()
        {
            var seed = _nextSeed;

            // 再プレイは新しいシード（時刻を読み直さず、起動時の値から試合ごとに進める、010）
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Run = new CityRun(Rules, seed);
            Serial++;
            Tool = BuildTool.Road;
            Speed = GameSpeed.Normal;
            _resumeSpeed = GameSpeed.Normal;
            PowerOverlay = false;
            _subTicks = 0;
            _seenMonths = 0;
            _seenGrowths = 0;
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
            run.Tick();
            Version++;
            if (run.Counters.Months != _seenMonths)
            {
                _seenMonths = run.Counters.Months;
                Cues.Month++;
            }

            if (run.Counters.Growths != _seenGrowths)
            {
                _seenGrowths = run.Counters.Growths;
                Cues.Grow++;
            }

            if (!run.Finished) { return; }
            if (run.Result == CityOutcome.Won) { Cues.Success++; }
            else { Cues.Failure++; }
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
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
                case IntentKind.Drag:
                    Build(intent.Tool, intent.From, intent.To);
                    return;
                case IntentKind.DragBegin:
                    _dragTool = Tool;
                    _dragVersion = intent.Version;
                    Version++;
                    return;
                case IntentKind.DragEnd:
                    if (_dragTool is not { } tool || _dragVersion != intent.Version) { return; }
                    _dragTool = null;
                    Build(tool, intent.From, intent.To);
                    return;
                case IntentKind.DragCancel:
                    if (_dragTool == null) { return; }
                    _dragTool = null;
                    Version++;
                    return;
                case IntentKind.Pick:
                    switch (intent.Target)
                    {
                        case PickTarget.Tool when intent.Value >= (int)BuildTool.Road && intent.Value <= (int)BuildTool.Bulldoze:
                            SelectTool((BuildTool)intent.Value);
                            break;
                        case PickTarget.Speed when intent.Value is (int)GameSpeed.Stopped or (int)GameSpeed.Normal or (int)GameSpeed.Fast:
                            SetSpeed((GameSpeed)intent.Value);
                            break;
                        case PickTarget.Overlay:
                            ToggleOverlay();
                            break;
                        default:
                            break;
                    }

                    return;
                default:
                    break;
            }

            switch (intent.Key)
            {
                case InputKey.Cancel: Pause(); break;
                case InputKey.Stop: SetSpeed(Speed == GameSpeed.Stopped ? _resumeSpeed : GameSpeed.Stopped); break;
                case InputKey.Normal: SetSpeed(GameSpeed.Normal); break;
                case InputKey.Fast: SetSpeed(GameSpeed.Fast); break;
                case InputKey.Overlay: ToggleOverlay(); break;
                case InputKey.ToolRoad: SelectTool(BuildTool.Road); break;
                case InputKey.ToolLine: SelectTool(BuildTool.Line); break;
                case InputKey.ToolResidential: SelectTool(BuildTool.Residential); break;
                case InputKey.ToolCommercial: SelectTool(BuildTool.Commercial); break;
                case InputKey.ToolIndustrial: SelectTool(BuildTool.Industrial); break;
                case InputKey.ToolPlant: SelectTool(BuildTool.Plant); break;
                case InputKey.ToolBulldoze: SelectTool(BuildTool.Bulldoze); break;
                default: break;
            }
        }

        private void SelectTool(BuildTool tool)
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

        private void ToggleOverlay()
        {
            PowerOverlay = !PowerOverlay;
            Cues.Cursor++;
            Version++;
        }

        /// <summary>建設を 1 つ送り、結果を記録して音と案内にする。</summary>
        private void Build(BuildTool tool, Vec2i from, Vec2i to)
        {
            var run = Run!;
            var plan = run.Plan(tool, from, to);
            var ticks = run.Ticks;
            var o = run.Build(tool, from, to);
            Executed++;
            LastOutcome = o;
            _log.Add(new CommandRecord(Executed, Serial, run.Month, ticks, tool, from, to, plan.Cost, o.Accepted ? run.LastBuilt!.Tiles : Array.Empty<int>(), o));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (!o.Accepted)
            {
                Cues.Reject++;
                var text = RejectText(o.Reason);
                if (o.Reason == Reject.NoFunds) { text += $"（{plan.Cost:N0} 円かかります）"; }
                SetNotice(text, true);
                return;
            }

            if (tool == BuildTool.Bulldoze)
            {
                Cues.Bulldoze++;
                SetNotice($"{plan.Tiles.Count} マスを撤去しました（{plan.Cost:N0} 円）", false);
            }
            else
            {
                Cues.Build++;
                var count = tool == BuildTool.Plant ? "1 基" : $"{plan.Tiles.Count} マス";
                SetNotice($"{ToolName(tool)}を {count} 建てました（{plan.Cost:N0} 円）", false);
            }
        }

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
            PowerOverlay = false;
            SetScreen(FlowScreen.Title);
        }

        private void SetScreen(FlowScreen screen)
        {
            // 画面が替わるたびに時計を初期化する（一時停止の間の時間は数えず、再開した時刻から数え直す）。ドラッグは捨てる
            Screen = screen;
            _dragTool = null;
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
