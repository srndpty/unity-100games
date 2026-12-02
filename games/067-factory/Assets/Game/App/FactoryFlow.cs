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
        public CommandRecord(int index, int serial, long ticks, FactoryCommand command, Outcome outcome)
        {
            Index = index;
            Serial = serial;
            Ticks = ticks;
            Command = command;
            Outcome = outcome;
        }

        public int Index { get; }
        public int Serial { get; }

        /// <summary>送った時点の Tick（はじめから）。</summary>
        public long Ticks { get; }
        public FactoryCommand Command { get; }
        public Outcome Outcome { get; }

        public override string ToString() => $"#{Index}（試合 {Serial}・Tick {Ticks}）{Command} {Outcome}";
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む刻みに効かせる（022・056）。その時刻までの刻みで画面・試合・クリックの版が変わったら、その入力と残りを捨てる（060・061）。
    /// 時計は試合の画面でだけ <see cref="FlowSettings.StepRate"/> 刻み/秒で進み、Core の Tick は 1 倍で 2 刻みに 1 回、3 倍で 1 刻みに 1.5 回進む
    /// （速さを替えても時計を初期化しない）。時間を止めても刻みは進み（案内が消える）、Core は進まない。建設は止めている間もできる。
    /// 一時停止メニュー・フォーカス喪失の間は刻みも止まる（044）。
    /// ドラッグは押したマス・ボタン・道具・向きを覚え、離したときに <see cref="Resolve"/> で 1 つの命令にする。
    /// </summary>
    public sealed class FactoryFlow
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
        private double _now = double.NaN;
        private double _origin;
        private long _stepsDone;
        private int _frameBudget;
        private int _subTicks;
        private double _focusRegainedAt = double.NaN;
        private GameSpeed _resumeSpeed = GameSpeed.Normal;
        private int _dragVersion;
        private BuildingKind _dragTool;
        private Dir _dragDir;

        public FactoryFlow(FactoryConfig config, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            _logView = _log.AsReadOnly();
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            Rules = FactoryRules.Create(config);
            _settings = settings.Copy();
        }

        public FactoryRules Rules { get; }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>表示の版。画面・道具・向き・速さ・案内の変化と、試合の Tick で進む（HUD の書き換えの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>クリック・ドラッグの照合に使う版。画面が替わるたびに進む。</summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>遊んでいる試合（タイトル・遊び方では null。結果の画面では終わった試合）。</summary>
        public FactoryRun? Run { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        /// <summary>選んでいる道具。</summary>
        public BuildingKind Tool { get; private set; } = BuildingKind.Belt;

        /// <summary>置く向き（R で右回り）。</summary>
        public Dir PlaceDir { get; private set; } = Dir.Right;

        /// <summary>滞留の重ね表示。</summary>
        public bool Overlay { get; private set; }

        /// <summary>ドラッグを始めたマス（ドラッグ中でなければ −1）。</summary>
        public int DragCell { get; private set; } = -1;

        public PointerButton DragButton { get; private set; }

        public GameSpeed Speed { get; private set; } = GameSpeed.Normal;

        /// <summary>画面に出す案内（拒否の理由・建設の結果）。空なら出さない。</summary>
        public string Notice { get; private set; } = "";

        public bool NoticeIsWarning { get; private set; }

        public int NoticeSteps { get; private set; }

        /// <summary>Core へ送った命令の数（操縦役とテストの照合）。</summary>
        public int Executed { get; private set; }

        public Outcome LastOutcome { get; private set; }

        /// <summary>命令の記録（古い順に最大 64 件。操縦役の照合に使うので、書き換えられない窓口で公開する）。</summary>
        public IReadOnlyList<CommandRecord> Log => _logView;

        public FlowSettings Settings => _settings.Copy();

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
            Reject.OutOfMap => "地図の外です",
            Reject.Blocked => "壁と納品口の上には置けません",
            Reject.NotOre => "採掘機は鉱床の上に置きます",
            Reject.Occupied => "別の建物があります（右クリックで撤去）",
            Reject.LimitReached => "その機械はもう置けません（台数の上限）",
            Reject.NoChange => "同じ建物が同じ向きであります",
            Reject.Empty => "撤去する建物がありません",
            _ => reason.ToString(),
        };

        public static string KindName(BuildingKind kind) => kind switch
        {
            BuildingKind.Belt => "コンベヤ",
            BuildingKind.Splitter => "分岐",
            BuildingKind.Miner => "採掘機",
            BuildingKind.Smelter => "精錬炉",
            BuildingKind.Assembler => "組立機",
            _ => kind.ToString(),
        };

        public static string ItemName(ItemKind kind) => kind switch
        {
            ItemKind.IronOre => "鉄鉱石",
            ItemKind.CopperOre => "銅鉱石",
            ItemKind.IronPlate => "鉄板",
            ItemKind.CopperPlate => "銅板",
            _ => "製品",
        };

        public static string StageName(Stage stage) => stage switch
        {
            Stage.MineIron => "採掘（鉄）",
            Stage.MineCopper => "採掘（銅）",
            Stage.SmeltIron => "精錬（鉄）",
            Stage.SmeltCopper => "精錬（銅）",
            _ => "組立",
        };

        public static string DirName(Dir dir) => dir switch
        {
            Dir.Up => "↑",
            Dir.Right => "→",
            Dir.Down => "↓",
            _ => "←",
        };

        /// <summary>
        /// ドラッグ（マス <paramref name="from"/> → <paramref name="to"/>）を 1 つの命令にする（プレビューと受付で同じものを使う）。
        /// 右ボタンは 2 マスを角とする矩形の撤去。左ボタンはコンベヤなら L 字に並べ（横の差が縦の差以上なら横を先、1 マスなら置く向き）、
        /// 他の道具は離したマスに置く。
        /// </summary>
        public static FactoryCommand Resolve(FactoryMap map, int from, int to, PointerButton button, BuildingKind tool, Dir dir)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            if (button == PointerButton.Right) { return FactoryCommand.Remove(from, to); }
            if (tool != BuildingKind.Belt) { return FactoryCommand.Place(tool, to, dir); }
            var dx = Math.Abs(map.XOf(to) - map.XOf(from));
            var dy = Math.Abs(map.YOf(to) - map.YOf(from));
            return FactoryCommand.PlaceBelts(from, to, dx >= dy, dir);
        }

        /// <summary>
        /// マウスを置いたマスで何が起きるか（プレビュー。状態を変えない）。ドラッグ中ならそのドラッグ、そうでなければ今の道具を 1 マスに置く。
        /// 試合中でない・地図の外なら null。
        /// </summary>
        public (FactoryCommand Command, Outcome Outcome)? Preview(int hover)
        {
            if (Screen != FlowScreen.Playing || Run == null || !Rules.Map.IsCell(hover)) { return null; }
            var cmd = DragCell >= 0
                ? Resolve(Rules.Map, DragCell, hover, DragButton, _dragTool, _dragDir)
                : Resolve(Rules.Map, hover, hover, PointerButton.Left, Tool, PlaceDir);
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

        /// <summary>撮影とテスト：新しい試合をはじめる（タイトルの「はじめる」と同じ）。</summary>
        public void StartNew()
        {
            Run = new FactoryRun(Rules);
            Serial++;
            Tool = BuildingKind.Belt;
            PlaceDir = Dir.Right;
            Overlay = false;

            // 試合は時間を止めた状態で始まる（組んでから Space で動かす。制限時間は工場が動いた時間で数える）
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
            foreach (var e in run.Events)
            {
                if (e.Kind == FactoryEventKind.Delivered) { Cues.Deliver++; }
                else if (e.Kind == FactoryEventKind.Made && e.Item == ItemKind.Product) { Cues.Assemble++; }
            }

            if (run.Result == FactoryOutcome.Playing) { return; }
            if (run.Result == FactoryOutcome.Won) { Cues.Win++; }
            else { Cues.Lose++; }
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
                case IntentKind.DragBegin:
                    // ドラッグは最初に押したボタンが持つ。離すか取り消すまで、別のボタンの押下で上書きしない
                    if (DragCell >= 0 || !Rules.Map.IsCell(intent.Cell)) { return; }
                    DragCell = intent.Cell;
                    DragButton = intent.Button;
                    _dragVersion = intent.Version;
                    _dragTool = Tool;
                    _dragDir = PlaceDir;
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
                        Execute(Resolve(Rules.Map, from, intent.Cell, intent.Button, _dragTool, _dragDir));
                        return;
                    }

                case IntentKind.DragCancel:
                    CancelDrag();
                    return;
                case IntentKind.Pick:
                    switch (intent.Target)
                    {
                        case PickTarget.Tool when intent.Value >= (int)BuildingKind.Belt && intent.Value <= (int)BuildingKind.Assembler:
                            SelectTool((BuildingKind)intent.Value);
                            break;
                        case PickTarget.Speed when intent.Value is (int)GameSpeed.Stopped or (int)GameSpeed.Normal or (int)GameSpeed.Fast:
                            SetSpeed((GameSpeed)intent.Value);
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
                case InputKey.Cancel:
                    if (DragCell >= 0) { CancelDrag(); }
                    else { Pause(); }
                    break;
                case InputKey.Stop: SetSpeed(Speed == GameSpeed.Stopped ? _resumeSpeed : GameSpeed.Stopped); break;
                case InputKey.Normal: SetSpeed(GameSpeed.Normal); break;
                case InputKey.Fast: SetSpeed(GameSpeed.Fast); break;
                case InputKey.Tool1: SelectTool(BuildingKind.Belt); break;
                case InputKey.Tool2: SelectTool(BuildingKind.Splitter); break;
                case InputKey.Tool3: SelectTool(BuildingKind.Miner); break;
                case InputKey.Tool4: SelectTool(BuildingKind.Smelter); break;
                case InputKey.Tool5: SelectTool(BuildingKind.Assembler); break;
                case InputKey.Rotate:
                    PlaceDir = Dirs.Clockwise(PlaceDir);
                    Cues.Cursor++;
                    Version++;
                    break;
                case InputKey.Overlay:
                    Overlay = !Overlay;
                    Cues.Cursor++;
                    Version++;
                    break;
                default: break;
            }
        }

        private void CancelDrag()
        {
            if (DragCell < 0) { return; }
            DragCell = -1;
            Version++;
        }

        private void SelectTool(BuildingKind kind)
        {
            if (Tool == kind) { return; }
            Tool = kind;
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
        private void Execute(FactoryCommand command)
        {
            var run = Run!;
            var ticks = run.Ticks;
            var o = run.Apply(command);
            Executed++;
            LastOutcome = o;
            _log.Add(new CommandRecord(Executed, Serial, ticks, command, o));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (!o.Accepted)
            {
                Cues.Reject++;
                SetNotice(RejectText(o.Reason), true);
                return;
            }

            if (command.Kind == CommandKind.Remove)
            {
                Cues.Remove++;
                SetNotice("撤去しました（上の物は回収）", false);
                return;
            }

            Cues.Build++;
            var left = run.Remaining(command.Building);
            SetNotice(left == int.MaxValue ? $"{KindName(command.Building)}を置きました" : $"{KindName(command.Building)}を置きました（あと {left} 台）", false);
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
