using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,
        Setup,
        HowTo,
        Playing,
        Paused,
        Result,
    }

    /// <summary>Flow が Core へ送った介入の記録（<see cref="Index"/> は 1 から数えた通し番号）。操縦役とテストが、介入・試合・結果まで照合する。</summary>
    public readonly struct InterventionRecord
    {
        public InterventionRecord(int index, int serial, long tick, Intervention intervention, Refusal refusal, int ticket = 0)
        {
            Index = index;
            Serial = serial;
            Tick = tick;
            Intervention = intervention;
            Refusal = refusal;
            Ticket = ticket;
        }

        public int Index { get; }

        public int Serial { get; }

        /// <summary>積んだ時点の Tick（当たるのは次の Tick の始め）。</summary>
        public long Tick { get; }

        public Intervention Intervention { get; }

        public Refusal Refusal { get; }

        /// <summary>予定に積めた介入の、Core の予定の番号（<see cref="Ecosystem.Resolution"/> で当てた結果を読む）。積めなければ 0。</summary>
        public int Ticket { get; }

        /// <summary>予定に積めた（当たったかは <see cref="Ticket"/> で別に読む）。</summary>
        public bool Accepted => Refusal == Refusal.None;

        public override string ToString() => $"#{Index}（試合 {Serial}・Tick {Tick}・予定 {Ticket}）{Intervention} {Refusal}";
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの介入を Core へ渡す窓口。
    /// 入力は意図の列にため、起きた時刻を含む刻みに効かせる（022・056）。その時刻までの刻みで画面・試合・クリックの版が変わったら、その入力と残りを捨てる（060・061）。
    /// 時計は試合の画面でだけ <see cref="FlowSettings.StepRate"/> 刻み/秒で進み、Core の Tick は 1 倍で 3 刻みに 1 回進む（速さを替えても時計を初期化しない）。
    /// 時間を止めても刻みは進み（案内が消える）、Core は進まない。介入は止めている間も積める（次の Tick の始めに当たる）。
    /// 一時停止メニュー・フォーカス喪失の間は刻みも止まる（044）。試合は 1 試合 = 1 シード（010）。
    /// </summary>
    public sealed class EcoFlow
    {
        public const int TitleStart = 0;
        public const int TitleHowTo = 1;
        public const int TitleQuit = 2;
        public const int TitleCount = 3;

        public const int SetupHerbivores = 0;
        public const int SetupCarnivores = 1;
        public const int SetupRegrow = 2;
        public const int SetupSeed = 3;
        public const int SetupBegin = 4;
        public const int SetupBack = 5;
        public const int SetupCount = 6;

        public const int PauseResume = 0;
        public const int PauseTitle = 1;
        public const int PauseCount = 2;

        public const int ResultAgain = 0;
        public const int ResultSetup = 1;
        public const int ResultTitle = 2;
        public const int ResultCount = 3;

        /// <summary>シードの桁数の上限（int に収まる）。</summary>
        public const int SeedDigits = 9;

        private const int LogSize = 64;

        private readonly EcoConfig _config;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<InterventionRecord> _log = new();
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
        private int _released;
        private int _culled;
        private int _planted;
        private int _burned;
        private int _noticeSteps;

        public EcoFlow(EcoConfig config, int baseSeed, FlowSettings? settings = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            settings ??= new FlowSettings();
            var errors = new List<string>();
            errors.AddRange(config.Validate());
            errors.AddRange(settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _config = config.Copy();
            _settings = settings.Copy();
            _baseSeed = baseSeed;
            Map = EcoMap.Parse(_config.MapRows);
            Log = new ReadOnlyCollection<InterventionRecord>(_log);
            SetupValue = EcoSetup.Default(_config, SeedFor(baseSeed, 1));
        }

        /// <summary>地形（試合をまたいで同じ。タイトルの背景にも使う）。</summary>
        public EcoMap Map { get; }

        /// <summary>規則の設定の深い複製。</summary>
        public EcoConfig Config => _config.Copy();

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>表示の版。画面・道具・速さ・案内・設定の変化と、試合の Tick で進む（HUD の書き換えの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>クリック・ドラッグの照合に使う版。画面が替わるたびに進む。</summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>開始前の設定（次の試合に使う）。</summary>
        public EcoSetup SetupValue { get; private set; }

        /// <summary>遊んでいる試合（タイトル・設定・遊び方では null。結果の画面では終わった試合）。</summary>
        public Ecosystem? Eco { get; private set; }

        /// <summary>試合の通し番号（表示の更新で試合の切り替えを見分ける、052）。</summary>
        public int Serial { get; private set; }

        public ToolKind Tool { get; private set; } = ToolKind.ReleaseHerbivore;

        /// <summary>ドラッグを始めたマス（ドラッグ中でなければ −1）。</summary>
        public int DragCell { get; private set; } = -1;

        public PointerButton DragButton { get; private set; }

        public GameSpeed Speed { get; private set; } = GameSpeed.Stopped;

        /// <summary>画面に出す案内（拒否の理由・介入の結果）。空なら出さない。</summary>
        public string Notice { get; private set; } = "";

        public bool NoticeIsWarning { get; private set; }

        /// <summary>Core へ送った介入の数（操縦役とテストの照合）。</summary>
        public int Executed { get; private set; }

        /// <summary>1 フレームの刻みの上限を超えて捨てた刻みの数（起動からの累計。実時間の進みの計測用）。</summary>
        public long DroppedSteps { get; private set; }

        /// <summary>介入の記録（古い順に最大 64 件。書き換えられない窓口で公開する）。</summary>
        public IReadOnlyList<InterventionRecord> Log { get; }

        public FlowSettings Settings => _settings.Copy();

        /// <summary>試合の通し番号から、その試合のシード（同じ起動では試合ごとに違う、010）。0 以上。</summary>
        public static int SeedFor(int baseSeed, int serial) => (int)((uint)unchecked(baseSeed + (serial * 7919)) % 1_000_000_000u);

        public static InterventionKind KindOf(ToolKind tool) => tool switch
        {
            ToolKind.ReleaseHerbivore => InterventionKind.ReleaseHerbivore,
            ToolKind.ReleaseCarnivore => InterventionKind.ReleaseCarnivore,
            ToolKind.CullHerbivore or ToolKind.CullCarnivore => InterventionKind.Cull,
            ToolKind.Plant => InterventionKind.Plant,
            _ => InterventionKind.Burn,
        };

        public static bool IsAreaTool(ToolKind tool) => tool is not (ToolKind.ReleaseHerbivore or ToolKind.ReleaseCarnivore);

        public InterventionRecord? Find(int index)
        {
            foreach (var r in _log)
            {
                if (r.Index == index) { return r; }
            }

            return null;
        }

        /// <summary>
        /// ドラッグ（マス <paramref name="from"/> → <paramref name="to"/>）を 1 つの介入にする（プレビューと受付で同じものを使う）。
        /// 放つは離したマス。他は押したマスを角とし、離したマスの側へ 1 辺が上限を超えないように切り詰めた矩形。
        /// </summary>
        public Intervention Resolve(int from, int to, ToolKind tool)
        {
            var b = Map.PointOf(to);
            if (!IsAreaTool(tool)) { return Intervention.Release(tool == ToolKind.ReleaseHerbivore ? Animal.Herbivore : Animal.Carnivore, b); }
            var a = Map.PointOf(from);
            var max = _config.MaxAreaSide - 1;
            var clamped = new Vec2i(a.X + Math.Max(-max, Math.Min(max, b.X - a.X)), a.Y + Math.Max(-max, Math.Min(max, b.Y - a.Y)));
            var area = Area.FromCorners(a, clamped);
            return tool switch
            {
                ToolKind.CullHerbivore => Intervention.Cull(area, Animal.Herbivore),
                ToolKind.CullCarnivore => Intervention.Cull(area, Animal.Carnivore),
                ToolKind.Plant => Intervention.Plant(area),
                _ => Intervention.Burn(area),
            };
        }

        /// <summary>マウスを置いたマスで何が起きるか（プレビュー。状態を変えない）。ドラッグ中ならそのドラッグ、そうでなければ今の道具を 1 マスに。試合中でない・地図の外なら null。</summary>
        public (Intervention Intervention, Refusal Refusal)? Preview(int hover)
        {
            if (Screen != FlowScreen.Playing || Eco == null || hover < 0 || hover >= Map.CellCount) { return null; }
            var iv = DragCell >= 0 ? Resolve(DragCell, hover, _dragTool) : Resolve(hover, hover, Tool);
            return (iv, Eco.Check(iv));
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

                // その時刻までの刻みで画面が変わった（試合が終わった）なら、この入力は前の画面で押したもの。残りも捨てる（061）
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

        /// <summary>撮影とテスト：開始前の設定（シードを含む）で新しい試合をはじめる。</summary>
        public void StartNew(EcoSetup setup)
        {
            var error = setup.Validate(_config);
            if (error != null) { throw new ArgumentException(error); }
            SetupValue = setup;
            Serial++;
            Eco = Ecosystem.Create(_config, setup);
            Tool = ToolKind.ReleaseHerbivore;
            _released = 0;
            _culled = 0;
            _planted = 0;
            _burned = 0;

            // 試合は時間を止めた状態で始まる（眺めてから Space で動かす）
            Speed = GameSpeed.Stopped;
            _resumeSpeed = GameSpeed.Normal;
            _subTicks = 0;
            _log.Clear();
            Executed = 0;
            SetNotice("Space で時間を進めます", false);
            SetScreen(FlowScreen.Playing);
        }

        // ---- 内部：時計 ----

        private bool IsTicking => Eco != null && Screen == FlowScreen.Playing && HasFocus;

        private void AdvanceTo(double time)
        {
            if (!IsTicking) { return; }
            var elapsed = Math.Floor((time - _origin) * FlowSettings.StepRate);
            if (elapsed <= _stepsDone) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _stepsDone > _frameBudget)
            {
                // 1 フレームの上限を超えた分は追いつかずに捨てる（処理落ちの連鎖を防ぐ）。捨てた分は数えておく
                DroppedSteps += target - _frameBudget - _stepsDone;
                _stepsDone = target - _frameBudget;
            }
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
            if (_noticeSteps > 0 && --_noticeSteps == 0)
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
            var eco = Eco!;
            var day = eco.Day;
            eco.Step();
            Version++;
            CollectEvents(eco);
            if (eco.Day != day && !eco.IsFinished) { Cues.Dawn++; }
            if (!eco.IsFinished) { return; }
            if (eco.Outcome == Outcome.Won) { Cues.Win++; }
            else { Cues.Lose++; }
            MenuCursor = ResultAgain;
            SetScreen(FlowScreen.Result);
        }

        /// <summary>介入が当たった数を前回との差から音にし、当てる時点で拒否された介入を案内にする（039）。</summary>
        private void CollectEvents(Ecosystem eco)
        {
            var t = eco.Tally;
            var released = t.Released(Animal.Herbivore) + t.Released(Animal.Carnivore);
            var culled = t.Culled(Animal.Herbivore) + t.Culled(Animal.Carnivore);
            if (released > _released) { Cues.Released++; }
            if (culled > _culled) { Cues.Culled++; }
            if (t.Planted > _planted) { Cues.Planted++; }
            if (t.Burned > _burned) { Cues.Burned++; }
            _released = released;
            _culled = culled;
            _planted = t.Planted;
            _burned = t.Burned;
            if (eco.LateRefusals.Count > 0)
            {
                var late = eco.LateRefusals[eco.LateRefusals.Count - 1];
                Cues.Reject++;
                SetNotice($"{Texts.ToolName(late.Intervention)}は当てられませんでした：{Texts.RefusalText(late.Reason)}", true);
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
            if (intent.IsPointer && ((intent.IsPress && !AcceptsPointerAt(intent.Time)) || intent.Version != PickVersion)) { return; }

            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.Setup:
                    ApplySetup(intent);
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

        private void ApplySetup(Intent intent)
        {
            if (intent.Kind == IntentKind.Pick && intent.Target == PickTarget.Adjust)
            {
                var row = intent.Value / 2;
                if (row < SetupHerbivores || row > SetupSeed) { return; }
                MenuCursor = row;
                Adjust(row, intent.Value % 2 == 0 ? -1 : 1);
                return;
            }

            if (intent.Kind == IntentKind.Key)
            {
                switch (intent.Key)
                {
                    case InputKey.Left:
                        Adjust(MenuCursor, -1);
                        return;
                    case InputKey.Right:
                        Adjust(MenuCursor, 1);
                        return;
                    case InputKey.Cancel:
                        Cues.Choose++;
                        ToTitle();
                        return;
                    case InputKey.Backspace:
                        SetSeed(SetupValue.Seed / 10);
                        return;
                    default:
                        if (intent.Key >= InputKey.Digit0 && intent.Key <= InputKey.Digit9)
                        {
                            var digits = SetupValue.Seed.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
                            var next = SetupValue.Seed == 0 ? 0L : SetupValue.Seed * 10L;
                            if (SetupValue.Seed != 0 && digits >= SeedDigits) { Reject(); return; }
                            SetSeed((int)(next + (intent.Key - InputKey.Digit0)));
                            return;
                        }

                        break;
                }
            }

            Menu(intent, SetupCount, ConfirmSetup);
        }

        /// <summary>開始前の設定の行を増減する（範囲の端で止める）。シードは ±1。</summary>
        private void Adjust(int row, int sign)
        {
            var s = SetupValue;
            switch (row)
            {
                case SetupHerbivores:
                    Change(new EcoSetup(Clamp(s.Herbivores + (5 * sign), 1, _config.MaxInitialHerbivores), s.Carnivores, s.RegrowLevel, s.Seed));
                    break;
                case SetupCarnivores:
                    Change(new EcoSetup(s.Herbivores, Clamp(s.Carnivores + sign, 1, _config.MaxInitialCarnivores), s.RegrowLevel, s.Seed));
                    break;
                case SetupRegrow:
                    Change(new EcoSetup(s.Herbivores, s.Carnivores, Clamp(s.RegrowLevel + sign, 0, EcoConfig.RegrowLevels - 1), s.Seed));
                    break;
                case SetupSeed:
                    SetSeed(Clamp(s.Seed + sign, 0, 999_999_999));
                    break;
                default:
                    break;
            }
        }

        private static int Clamp(int v, int min, int max) => Math.Max(min, Math.Min(max, v));

        private void SetSeed(int seed) => Change(SetupValue.WithSeed(seed));

        private void Change(EcoSetup next)
        {
            if (next.Herbivores == SetupValue.Herbivores && next.Carnivores == SetupValue.Carnivores && next.RegrowLevel == SetupValue.RegrowLevel && next.Seed == SetupValue.Seed)
            {
                Reject();
                return;
            }

            SetupValue = next;
            Cues.Cursor++;
            Version++;
        }

        private void Reject()
        {
            Cues.Reject++;
            Version++;
        }

        private void ApplyPlaying(Intent intent)
        {
            switch (intent.Kind)
            {
                case IntentKind.DragBegin:
                    // ドラッグは最初に押したボタンが持つ。離すか取り消すまで、別のボタンの押下で上書きしない（067）
                    if (DragCell >= 0) { return; }
                    if (intent.Button == PointerButton.Right || intent.Cell < 0 || intent.Cell >= Map.CellCount) { return; }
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
                        if (intent.Cell < 0 || intent.Cell >= Map.CellCount) { return; }
                        Execute(Resolve(from, intent.Cell, _dragTool), _dragTool);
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
                case InputKey.Speed1: SetSpeed(GameSpeed.Normal); break;
                case InputKey.Speed4: SetSpeed(GameSpeed.Fast); break;
                case InputKey.Speed16: SetSpeed(GameSpeed.Fastest); break;
                default:
                    if (intent.Key >= InputKey.Digit1 && intent.Key <= InputKey.Digit6)
                    {
                        SelectTool((ToolKind)(intent.Key - InputKey.Digit1));
                    }

                    break;
            }
        }

        private void PickPlaying(Intent intent)
        {
            switch (intent.Target)
            {
                case PickTarget.Tool when intent.Value >= (int)ToolKind.ReleaseHerbivore && intent.Value <= (int)ToolKind.Burn:
                    SelectTool((ToolKind)intent.Value);
                    break;
                case PickTarget.Speed when intent.Value is (int)GameSpeed.Stopped or (int)GameSpeed.Normal or (int)GameSpeed.Fast or (int)GameSpeed.Fastest:
                    SetSpeed((GameSpeed)intent.Value);
                    break;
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

        /// <summary>介入を 1 つ予定に積み、結果を記録して音と案内にする。</summary>
        private void Execute(Intervention iv, ToolKind tool)
        {
            var eco = Eco!;
            var r = eco.Enqueue(iv);
            Executed++;
            _log.Add(new InterventionRecord(Executed, Serial, eco.Tick, iv, r, r == Refusal.None ? eco.Queued : 0));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (r != Refusal.None)
            {
                Cues.Reject++;
                SetNotice($"{Texts.ToolName(tool)}：{Texts.RefusalText(r)}", true);
                return;
            }

            Cues.Order++;
            SetNotice(Speed == GameSpeed.Stopped
                ? $"{Texts.ToolName(tool)}を予定しました（時間を進めると当たります）"
                : $"{Texts.ToolName(tool)}（残り {eco.UsesAvailable(iv.Kind)} 回）", false);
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
                    ToSetup(SetupValue.WithSeed(SeedFor(_baseSeed, Serial + 1)));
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

        private void ConfirmSetup()
        {
            Cues.Choose++;
            if (MenuCursor == SetupBack) { ToTitle(); }
            else { StartNew(SetupValue); }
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
            switch (MenuCursor)
            {
                case ResultAgain:
                    // 同じ設定で新しいシード（再戦は 1 試合 = 1 シード）
                    StartNew(SetupValue.WithSeed(SeedFor(_baseSeed, Serial + 1)));
                    break;
                case ResultSetup:
                    ToSetup(SetupValue.WithSeed(SeedFor(_baseSeed, Serial + 1)));
                    break;
                default:
                    ToTitle();
                    break;
            }
        }

        private void ToSetup(EcoSetup setup)
        {
            SetupValue = setup;
            Eco = null;
            MenuCursor = SetupBegin;
            SetScreen(FlowScreen.Setup);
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
            Eco = null;
            MenuCursor = TitleStart;
            Notice = "";
            _noticeSteps = 0;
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
            _noticeSteps = _settings.NoticeSteps;
            Version++;
        }
    }
}
