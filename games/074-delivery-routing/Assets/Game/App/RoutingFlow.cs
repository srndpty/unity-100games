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

        /// <summary>案を組む。</summary>
        Planning,

        Paused,

        /// <summary>出発した案を Tick で再生する。</summary>
        Playback,

        /// <summary>採点と比較。</summary>
        Result,
    }

    /// <summary>App の設定（遊んで決める値ではないが、テストで変えられるように分ける）。</summary>
    [Serializable]
    public sealed class FlowSettings
    {
        /// <summary>再生の Tick の速さ（1 秒あたり）。</summary>
        public const int TickRate = 60;

        /// <summary>フォーカスが戻った前後に起きたクリックを捨てる秒数（010）。</summary>
        public double FocusGuardSeconds { get; set; } = 0.25;

        /// <summary>1 フレームで進める Tick の上限（処理落ちのときに進めるロジックの量を抑える）。</summary>
        public int MaxTicksPerFrame { get; set; } = 8;

        /// <summary>早送りの倍率（1 Tick に再生を何 Tick 進めるか）。</summary>
        public int FastForward { get; set; } = 4;

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            if (!double.IsFinite(FocusGuardSeconds) || FocusGuardSeconds < 0 || FocusGuardSeconds > 2) { e.Add($"フォーカスの猶予は 0〜2 秒（{FocusGuardSeconds}）"); }
            if (MaxTicksPerFrame < 1 || MaxTicksPerFrame > 60) { e.Add($"1 フレームの Tick の上限は 1〜60（{MaxTicksPerFrame}）"); }
            if (FastForward < 2 || FastForward > 32) { e.Add($"早送りの倍率は 2〜32（{FastForward}）"); }
            return e;
        }

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();
    }

    /// <summary>効果音の合図の累計（Unity 層は前回との差で鳴らす、039）。</summary>
    public sealed class AudioCues
    {
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Select { get; internal set; }
        public int Add { get; internal set; }
        public int Remove { get; internal set; }
        public int Undo { get; internal set; }
        public int Reject { get; internal set; }
        public int Depart { get; internal set; }

        /// <summary>再生で配達した数（出来事ごとに 1）。</summary>
        public int Deliver { get; internal set; }

        public int Win { get; internal set; }
        public int Lose { get; internal set; }
    }

    /// <summary>計画の画面の命令の種類。</summary>
    public enum CommandKind
    {
        /// <summary>車両を選ぶ。</summary>
        Select,

        /// <summary>選んだ車両の列の末尾に、注文の次の作業（積む → 届ける）を足す。</summary>
        Add,

        /// <summary>列の位置の作業を外す（積むを外すと届けるも外れる）。</summary>
        Remove,

        /// <summary>選んだ車両の列の末尾を外す。</summary>
        RemoveLast,

        Undo,
        Redo,

        /// <summary>出発（不備があれば拒否）。</summary>
        Depart,
    }

    /// <summary>命令が拒否された理由。拒否は案・選択・履歴を変えない。</summary>
    public enum CommandRefusal
    {
        None,
        UnknownVehicle,
        UnknownOrder,

        /// <summary>その注文は別の車両に割り当て済み。</summary>
        OtherVehicle,

        /// <summary>その注文はこの車両で積んで届けるところまで組み終えている。</summary>
        AlreadyPlanned,

        /// <summary>外す作業がない。</summary>
        NoSuchJob,

        NothingToUndo,
        NothingToRedo,

        /// <summary>出発できない理由が残っている（<see cref="RoutingFlow.Evaluation"/> の不備）。</summary>
        NotComplete,
    }

    /// <summary>計画の画面の命令。</summary>
    public readonly struct PlanCommand : IEquatable<PlanCommand>
    {
        private PlanCommand(CommandKind kind, int vehicle, int order, int index)
        {
            Kind = kind;
            Vehicle = vehicle;
            Order = order;
            Index = index;
        }

        public CommandKind Kind { get; }
        public int Vehicle { get; }
        public int Order { get; }
        public int Index { get; }

        public static PlanCommand Select(int vehicle) => new(CommandKind.Select, vehicle, -1, -1);

        public static PlanCommand Add(int vehicle, int order) => new(CommandKind.Add, vehicle, order, -1);

        public static PlanCommand Remove(int vehicle, int index) => new(CommandKind.Remove, vehicle, -1, index);

        public static PlanCommand RemoveLast(int vehicle) => new(CommandKind.RemoveLast, vehicle, -1, -1);

        public static PlanCommand Undo() => new(CommandKind.Undo, -1, -1, -1);

        public static PlanCommand Redo() => new(CommandKind.Redo, -1, -1, -1);

        public static PlanCommand Depart() => new(CommandKind.Depart, -1, -1, -1);

        public bool Equals(PlanCommand other) => Kind == other.Kind && Vehicle == other.Vehicle && Order == other.Order && Index == other.Index;

        public override bool Equals(object? obj) => obj is PlanCommand other && Equals(other);

        public override int GetHashCode() => unchecked((((int)Kind * 397) ^ Vehicle) * 397 ^ (Order << 8) ^ (Index << 16));

        public override string ToString() => Kind switch
        {
            CommandKind.Select => $"選ぶ 車両{Vehicle}",
            CommandKind.Add => $"足す 車両{Vehicle} 注文{Order}",
            CommandKind.Remove => $"外す 車両{Vehicle} 位置{Index}",
            CommandKind.RemoveLast => $"末尾を外す 車両{Vehicle}",
            _ => Kind.ToString(),
        };

        public static bool operator ==(PlanCommand left, PlanCommand right) => left.Equals(right);

        public static bool operator !=(PlanCommand left, PlanCommand right) => !left.Equals(right);
    }

    /// <summary>Flow が実行した命令の記録（<see cref="Index"/> は 1 から数えた通し番号）。操縦役とテストが命令と結果の案まで照合する（059・069）。</summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int serial, PlanCommand command, CommandRefusal refusal, Plan after)
        {
            Index = index;
            Serial = serial;
            Command = command;
            Refusal = refusal;
            After = after;
        }

        public int Index { get; }

        /// <summary>何試合目の命令か。</summary>
        public int Serial { get; }

        public PlanCommand Command { get; }
        public CommandRefusal Refusal { get; }

        /// <summary>命令の後の案（不変の値）。</summary>
        public Plan After { get; }

        public bool Accepted => Refusal == CommandRefusal.None;

        public override string ToString() => $"#{Index}（{Serial} 試合目）{Command} → {(Accepted ? "受理" : Refusal.ToString())}";
    }

    /// <summary>
    /// 画面の流れと、プレイヤーの操作を Core へ渡す窓口。意図は届いた順に当て、画面・クリックの版が変わったら残りを捨てる（044・061）。
    /// 再生だけが時計で進む：<see cref="Advance"/> は先に意図を当ててから時計を進めるので、時計の進行で変わった画面に同じフレームの入力は当たらない（061・073）。
    /// </summary>
    public sealed class RoutingFlow
    {
        public const int TitleStart = 0;
        public const int TitleHowTo = 1;
        public const int TitleQuit = 2;
        public const int TitleCount = 3;

        public const int PauseResume = 0;
        public const int PauseRetry = 1;
        public const int PauseTitle = 2;
        public const int PauseCount = 3;

        /// <summary>結果の 1 行目：同じ注文でやり直す。</summary>
        public const int ResultRetry = 0;

        /// <summary>新しい注文（次のシード）。</summary>
        public const int ResultNext = 1;

        public const int ResultTitle = 2;
        public const int ResultCount = 3;

        /// <summary>戻す履歴の上限（古いものから捨てる）。</summary>
        public const int HistoryLimit = 256;

        private const int LogSize = 128;

        private readonly RoutingConfig _config;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<CommandRecord> _log = new();
        private readonly ReadOnlyCollection<CommandRecord> _logView;
        private readonly List<Plan> _undo = new();
        private readonly List<Plan> _redo = new();
        private double _focusRegainedAt = double.NaN;
        private double _clock;
        private int _nextSeed;
        private FlowScreen _pausedFrom;
        private Plan? _plan;

        public RoutingFlow(RoutingConfig config, int seed, FlowSettings? settings = null)
        {
            _logView = _log.AsReadOnly();
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            settings ??= new FlowSettings();
            Map = StandardMap.Create();
            config.Validate(Map);
            var errors = settings.Validate();
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲外です: " + string.Join(" / ", errors)); }
            _config = config.Copy();
            _settings = settings.Copy();
            _nextSeed = seed;
        }

        public RoadMap Map { get; }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>見た目が変わるたびに増える版（HUD の描き直しの要否）。</summary>
        public int Version { get; private set; }

        /// <summary>クリックの受付の版（画面と案が替わるたびに増える。押した後に作業が外れて一覧の位置がずれたクリックを捨てる、059）。</summary>
        public int PickVersion { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MenuCursor { get; private set; }

        /// <summary>今の盤（タイトルでは null）。</summary>
        public DeliveryRound? Round { get; private set; }

        /// <summary>何試合目か（始める・やり直す・次の注文で増える）。</summary>
        public int Serial { get; private set; }

        /// <summary>今の盤のシード。</summary>
        public int Seed { get; private set; }

        /// <summary>初期ルートと最適化後（盤を作ったときに計算する）。</summary>
        public OptimizationResult? Optimization { get; private set; }

        /// <summary>厳密な最適値。</summary>
        public ExactSolution? Exact { get; private set; }

        /// <summary>人の案（試合の外では例外）。</summary>
        public Plan Plan
        {
            get => _plan ?? throw new InvalidOperationException("試合中ではありません。");
            private set => _plan = value;
        }

        /// <summary>人の案の評価（案が変わるたびに作り直す）。</summary>
        public Evaluation? Evaluation { get; private set; }

        public int SelectedVehicle { get; private set; }

        public bool CanUndo => _undo.Count > 0;

        public bool CanRedo => _redo.Count > 0;

        /// <summary>星 3 に届く総距離の上限。</summary>
        public long TargetDistance => Exact == null ? 0 : Grade.Limit(Exact.Total, _config.StarThreePercent);

        public Playback? Playback { get; private set; }

        public bool FastForward { get; private set; }

        /// <summary>出発した人の案の採点（結果の画面）。</summary>
        public Grade? HumanGrade { get; private set; }

        /// <summary>結果の地図に出す案。</summary>
        public ShownPlan Shown { get; private set; }

        public string Notice { get; private set; } = "";

        public bool NoticeIsWarning { get; private set; }

        /// <summary>実行した命令の数（受理・拒否とも）。</summary>
        public int Executed { get; private set; }

        /// <summary>実行した命令の記録（読み取り専用の窓口、012）。</summary>
        public IReadOnlyList<CommandRecord> Log => _logView;

        public CommandRecord? Find(int index)
        {
            foreach (var r in _log)
            {
                if (r.Index == index) { return r; }
            }

            return null;
        }

        /// <summary>星 <paramref name="stars"/>（1〜3）に届く上乗せの百分率。</summary>
        public int StarPercent(int stars) => stars switch
        {
            3 => _config.StarThreePercent,
            2 => _config.StarTwoPercent,
            1 => _config.StarOnePercent,
            _ => throw new ArgumentOutOfRangeException(nameof(stars)),
        };

        /// <summary>結果で比べる案（人の案は出発した案）。</summary>
        public Plan PlanOf(ShownPlan shown) => shown switch
        {
            ShownPlan.Human => Plan,
            ShownPlan.Initial => Optimization!.Initial,
            ShownPlan.Optimized => Optimization!.Optimized,
            ShownPlan.Exact => Exact!.Plan,
            _ => throw new ArgumentOutOfRangeException(nameof(shown)),
        };

        public long TotalOf(ShownPlan shown) => shown switch
        {
            ShownPlan.Human => Evaluation!.TotalDistance,
            ShownPlan.Initial => Optimization!.InitialTotal,
            ShownPlan.Optimized => Optimization!.OptimizedTotal,
            ShownPlan.Exact => Exact!.Total,
            _ => throw new ArgumentOutOfRangeException(nameof(shown)),
        };

        public Grade GradeOf(ShownPlan shown) => Grade.Of(TotalOf(shown), Exact!.Total, _config);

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

        /// <summary>1 フレームの処理：たまった意図を届いた順に当ててから、再生の時計を進める。</summary>
        public void Advance(double seconds)
        {
            FlushIntents();
            if (Screen != FlowScreen.Playback || !HasFocus || !double.IsFinite(seconds) || seconds <= 0) { return; }

            // 時計は Tick 単位の値で持ち、その整数部と端数を分ける（017）。上限を超えた分は捨てる（処理落ちでは再生が遅れる）。
            _clock += seconds * FlowSettings.TickRate;
            var whole = Math.Floor(_clock);
            _clock -= whole;
            RunTicks((int)Math.Min(whole, _settings.MaxTicksPerFrame));
        }

        /// <summary>撮影とテスト：時計を使わずに再生を Tick だけ進める。</summary>
        public void AdvanceTicks(int ticks)
        {
            FlushIntents();
            if (Screen == FlowScreen.Playback) { RunTicks(ticks); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0)
            {
                var screen = Screen;
                var pick = PickVersion;
                Apply(_intents.Dequeue());
                if (Screen != screen || PickVersion != pick) { _intents.Clear(); }
            }
        }

        /// <summary>
        /// フォーカスを失ったら保留の入力を捨て、計画・再生中なら一時停止にする（戻っても手で再開する）。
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
            if (Screen is FlowScreen.Planning or FlowScreen.Playback) { Pause(); }
        }

        /// <summary>
        /// 撮影とテスト：シードを決めて試合を始める（タイトルの「はじめる」と同じ処理）。
        /// 盤を作れなければ（生成の試行の上限・構築法の失敗）今の画面と試合に留まり、理由を警告の案内に出して false を返す。
        /// 盤・最適化・厳密解は全て計算できてからまとめて差し替える。
        /// </summary>
        public bool StartRound(int seed)
        {
            if (Round == null || Seed != seed)
            {
                DeliveryRound round;
                OptimizationResult optimization;
                ExactSolution exact;
                try
                {
                    round = RoundGenerator.Generate(_config, Map, seed);
                    optimization = Optimizer.Run(round, _config.Restarts);
                    exact = ExactSolver.Solve(round);
                }
                catch (InvalidOperationException e)
                {
                    StartError = e.Message;
                    SetNotice(Texts.CannotStart(e.Message), true);
                    Cues.Reject++;
                    Version++;
                    return false;
                }

                Round = round;
                Optimization = optimization;
                Exact = exact;
                Seed = seed;
            }

            StartError = null;

            Serial++;
            _undo.Clear();
            _redo.Clear();
            SelectedVehicle = 0;
            Playback = null;
            FastForward = false;
            HumanGrade = null;
            Shown = ShownPlan.Human;
            SetPlan(Plan.Empty(Round.Vehicles.Count));
            SetNotice("", false);
            Go(FlowScreen.Planning);
            return true;
        }

        /// <summary>最後に盤を作れなかった理由（作れたら null）。</summary>
        public string? StartError { get; private set; }

        /// <summary>まだ当てていない意図の数（操縦役が「捨てられた」を見分ける）。</summary>
        public int QueuedIntents => _intents.Count;

        // ---- 内部：画面 ----

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (intent.Kind == IntentKind.Pick && (!AcceptsPointerAt(intent.Time) || intent.Version != PickVersion)) { return; }

            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if ((intent.Kind == IntentKind.Pick && intent.Target == PickTarget.Next) || (intent.Kind == IntentKind.Key && intent.Key is InputKey.Confirm or InputKey.Back))
                    {
                        Cues.Choose++;
                        Go(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.Planning:
                    ApplyPlanning(intent);
                    break;
                case FlowScreen.Paused:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Back) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Playback:
                    if (intent.Kind == IntentKind.Key && intent.Key == InputKey.Back) { Pause(); }
                    else if ((intent.Kind == IntentKind.Key && intent.Key == InputKey.Skip) || (intent.Kind == IntentKind.Pick && intent.Target == PickTarget.Skip)) { Skip(); }
                    break;
                case FlowScreen.Result:
                    ApplyResult(intent);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void ApplyPlanning(Intent intent)
        {
            if (intent.Kind == IntentKind.Pick)
            {
                switch (intent.Target)
                {
                    case PickTarget.Vehicle: Execute(PlanCommand.Select(intent.Value)); break;
                    case PickTarget.Order: Execute(PlanCommand.Add(SelectedVehicle, intent.Value)); break;
                    case PickTarget.Job: Execute(PlanCommand.Remove(intent.Value, intent.Index)); break;
                    case PickTarget.RemoveLast: Execute(PlanCommand.RemoveLast(SelectedVehicle)); break;
                    case PickTarget.Undo: Execute(PlanCommand.Undo()); break;
                    case PickTarget.Redo: Execute(PlanCommand.Redo()); break;
                    case PickTarget.Depart: Execute(PlanCommand.Depart()); break;
                    default: break;
                }

                return;
            }

            switch (intent.Key)
            {
                case InputKey.Back: Pause(); break;
                case InputKey.Confirm: Execute(PlanCommand.Depart()); break;
                case InputKey.Vehicle: Execute(PlanCommand.Select(intent.Value)); break;
                case InputKey.RemoveLast: Execute(PlanCommand.RemoveLast(SelectedVehicle)); break;
                case InputKey.Undo: Execute(PlanCommand.Undo()); break;
                case InputKey.Redo: Execute(PlanCommand.Redo()); break;
                default: break;
            }
        }

        private void ApplyResult(Intent intent)
        {
            if (intent.Kind == IntentKind.Key && intent.Key == InputKey.NextView)
            {
                SetShown((ShownPlan)(((int)Shown + 1) % 4));
                return;
            }

            if (intent.Kind == IntentKind.Pick && intent.Target == PickTarget.View)
            {
                if (intent.Value >= 0 && intent.Value < 4) { SetShown((ShownPlan)intent.Value); }
                return;
            }

            Menu(intent, ResultCount, ConfirmResult);
        }

        private void SetShown(ShownPlan shown)
        {
            if (Shown == shown) { return; }
            Shown = shown;
            Cues.Cursor++;
            Version++;
        }

        private void Menu(Intent intent, int count, Action<int> confirm)
        {
            if (intent.Kind == IntentKind.Pick)
            {
                if (intent.Target != PickTarget.Menu || intent.Value < 0 || intent.Value >= count) { return; }
                MenuCursor = intent.Value;
                confirm(intent.Value);
                return;
            }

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
                    confirm(MenuCursor);
                    break;
                default: break;
            }
        }

        private void ConfirmTitle(int item)
        {
            Cues.Choose++;
            switch (item)
            {
                case TitleStart: StartRound(TakeSeed()); break;
                case TitleHowTo: Go(FlowScreen.HowTo); break;
                case TitleQuit:
                    QuitRequested = true;
                    Version++;
                    break;
                default: break;
            }
        }

        private void ConfirmPause(int item)
        {
            Cues.Choose++;
            switch (item)
            {
                case PauseResume: Resume(); break;
                case PauseRetry: StartRound(Seed); break;
                case PauseTitle: ToTitle(); break;
                default: break;
            }
        }

        private void ConfirmResult(int item)
        {
            Cues.Choose++;
            switch (item)
            {
                case ResultRetry: StartRound(Seed); break;
                case ResultNext: StartRound(TakeSeed()); break;
                case ResultTitle: ToTitle(); break;
                default: break;
            }
        }

        /// <summary>次の試合のシード：起動時の値から試合ごとに進める（010）。</summary>
        private int TakeSeed()
        {
            var seed = _nextSeed;
            _nextSeed = _nextSeed == int.MaxValue ? 1 : _nextSeed + 1;
            return seed;
        }

        private void Pause()
        {
            _pausedFrom = Screen;
            Go(FlowScreen.Paused);
        }

        private void Resume()
        {
            Cues.Choose++;
            _clock = 0;
            Go(_pausedFrom);
        }

        private void ToTitle()
        {
            Round = null;
            Optimization = null;
            Exact = null;
            Evaluation = null;
            Playback = null;
            HumanGrade = null;
            _plan = null;
            _undo.Clear();
            _redo.Clear();
            SetNotice("", false);
            Go(FlowScreen.Title);
        }

        private void Go(FlowScreen screen)
        {
            Screen = screen;
            MenuCursor = 0;
            PickVersion++;
            Version++;
        }

        // ---- 内部：命令 ----

        /// <summary>命令を 1 つ実行し、結果を記録して音と案内にする。拒否は案・選択・履歴を変えない。</summary>
        private void Execute(PlanCommand command)
        {
            var round = Round!;
            var refusal = Run(round, command);
            Executed++;
            _log.Add(new CommandRecord(Executed, Serial, command, refusal, Plan));
            if (_log.Count > LogSize) { _log.RemoveAt(0); }
            Version++;
            if (refusal != CommandRefusal.None)
            {
                Cues.Reject++;
                SetNotice(refusal == CommandRefusal.NotComplete ? Texts.Issue(round, Evaluation!.Issues[0]) : Texts.Refusal(refusal), true);
            }
        }

        private CommandRefusal Run(DeliveryRound round, PlanCommand command)
        {
            switch (command.Kind)
            {
                case CommandKind.Select:
                    if (command.Vehicle < 0 || command.Vehicle >= round.Vehicles.Count) { return CommandRefusal.UnknownVehicle; }
                    if (SelectedVehicle != command.Vehicle)
                    {
                        // 注文の札・右クリックの意味は選んだ車両で決まるので、選ぶ前に押したクリックは当てない（同じフレームで後に届いても）
                        SelectedVehicle = command.Vehicle;
                        PickVersion++;
                        Cues.Select++;
                    }

                    SetNotice("", false);
                    return CommandRefusal.None;
                case CommandKind.Add:
                    {
                        var edit = PlanEditor.AddNext(round, Plan, command.Vehicle, command.Order);
                        if (!edit.Accepted) { return ToRefusal(edit.Refusal); }
                        Edit(edit.Plan);
                        Cues.Add++;
                        var route = Plan.Route(command.Vehicle);
                        SetNotice(Texts.Added(round, command.Vehicle, route[route.Count - 1]), false);
                        return CommandRefusal.None;
                    }

                case CommandKind.Remove:
                case CommandKind.RemoveLast:
                    {
                        var edit = command.Kind == CommandKind.Remove
                            ? PlanEditor.RemoveAt(Plan, command.Vehicle, command.Index)
                            : PlanEditor.RemoveLast(Plan, command.Vehicle);
                        if (!edit.Accepted) { return ToRefusal(edit.Refusal); }
                        Edit(edit.Plan);
                        Cues.Remove++;
                        SetNotice("", false);
                        return CommandRefusal.None;
                    }

                case CommandKind.Undo:
                    if (_undo.Count == 0) { return CommandRefusal.NothingToUndo; }
                    _redo.Add(Plan);
                    SetPlan(Pop(_undo));
                    Cues.Undo++;
                    SetNotice("", false);
                    return CommandRefusal.None;
                case CommandKind.Redo:
                    if (_redo.Count == 0) { return CommandRefusal.NothingToRedo; }
                    Push(_undo, Plan);
                    SetPlan(Pop(_redo));
                    Cues.Undo++;
                    SetNotice("", false);
                    return CommandRefusal.None;
                case CommandKind.Depart:
                    if (!Evaluation!.IsComplete) { return CommandRefusal.NotComplete; }
                    Playback = new Playback(round, Plan, _config);
                    FastForward = false;
                    _clock = 0;
                    Cues.Depart++;
                    SetNotice("", false);
                    Go(FlowScreen.Playback);
                    return CommandRefusal.None;
                default:
                    throw new ArgumentOutOfRangeException(nameof(command));
            }
        }

        private static CommandRefusal ToRefusal(EditRefusal refusal) => refusal switch
        {
            EditRefusal.UnknownVehicle => CommandRefusal.UnknownVehicle,
            EditRefusal.UnknownOrder => CommandRefusal.UnknownOrder,
            EditRefusal.OtherVehicle => CommandRefusal.OtherVehicle,
            EditRefusal.AlreadyPlanned => CommandRefusal.AlreadyPlanned,
            EditRefusal.NoSuchJob => CommandRefusal.NoSuchJob,
            _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
        };

        private void Edit(Plan plan)
        {
            Push(_undo, Plan);
            _redo.Clear();
            SetPlan(plan);
        }

        private static void Push(List<Plan> stack, Plan plan)
        {
            stack.Add(plan);
            if (stack.Count > HistoryLimit) { stack.RemoveAt(0); }
        }

        private static Plan Pop(List<Plan> stack)
        {
            var plan = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1);
            return plan;
        }

        private void SetPlan(Plan plan)
        {
            Plan = plan;
            Evaluation = RouteEvaluator.Evaluate(Round!, plan);
            PickVersion++;
            Version++;
        }

        private void SetNotice(string text, bool warning)
        {
            Notice = text;
            NoticeIsWarning = warning;
        }

        // ---- 内部：再生 ----

        private void Skip()
        {
            if (!FastForward)
            {
                FastForward = true;
                Cues.Cursor++;
                Version++;
                return;
            }

            var playback = Playback!;
            var before = playback.DeliveredCount;
            playback.SkipToEnd();
            Cues.Deliver += playback.DeliveredCount - before;
            Finish();
        }

        private void RunTicks(int ticks)
        {
            var playback = Playback!;
            var steps = FastForward ? _settings.FastForward : 1;
            for (var t = 0; t < ticks && Screen == FlowScreen.Playback; t++)
            {
                var before = playback.DeliveredCount;
                for (var s = 0; s < steps && !playback.IsFinished; s++) { playback.Step(); }
                Cues.Deliver += playback.DeliveredCount - before;
                Version++;
                if (playback.IsFinished) { Finish(); }
            }
        }

        private void Finish()
        {
            var grade = GradeOf(ShownPlan.Human);
            HumanGrade = grade;
            if (grade.Lost) { Cues.Lose++; }
            else { Cues.Win++; }
            Shown = ShownPlan.Human;
            Go(FlowScreen.Result);
        }
    }
}
