using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum FlowScreen
    {
        Title,

        /// <summary>遊び方。決定で運行を始める。</summary>
        HowTo,

        /// <summary>運行中（時計を止めている間も含む）。</summary>
        Running,

        /// <summary>一時停止メニュー（Esc・フォーカス喪失）。時計も進路の設定も止まる。</summary>
        Paused,

        /// <summary>結果（完走・立ち往生・時間切れ）。</summary>
        Result,
    }

    public enum CommandKind
    {
        /// <summary>列車を選んだ（選び直しも含む）。</summary>
        Select,

        /// <summary>列車の選択を外した。</summary>
        Deselect,

        /// <summary>行き先の指示（<see cref="CommandRecord.Answer"/> が答え）。</summary>
        Dispatch,

        /// <summary>予約・進路の取り消し（<see cref="CommandRecord.Cancel"/> が答え）。</summary>
        Cancel,
    }

    /// <summary>
    /// Flow が当てたクリックの記録（操縦役の照合用、059・069）。<see cref="Index"/> は 1 から数える通し番号。
    /// <see cref="Train"/> は対象の列車、<see cref="Value"/> は Dispatch では行程（それ以外は -1）。
    /// </summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int index, int match, int tick, CommandKind kind, int train, int value, bool rush, RouteAnswer answer, CancelResult cancel)
        {
            Index = index;
            Match = match;
            Tick = tick;
            Kind = kind;
            Train = train;
            Value = value;
            Rush = rush;
            Answer = answer;
            Cancel = cancel;
        }

        public int Index { get; }
        public int Match { get; }
        public int Tick { get; }
        public CommandKind Kind { get; }
        public int Train { get; }
        public int Value { get; }
        public bool Rush { get; }
        public RouteAnswer Answer { get; }
        public CancelResult Cancel { get; }

        /// <summary>命令が効いた（選択は常に、指示は開通・予約・急ぎ、取り消しは取り消せた）。</summary>
        public bool Accepted => Kind switch
        {
            CommandKind.Dispatch => Answer.Accepted,
            CommandKind.Cancel => Cancel == CancelResult.Booking || Cancel == CancelResult.Route,
            _ => true,
        };

        public override string ToString() =>
            $"#{Index} 試合 {Match} Tick {Tick} {Kind} 列車 {Train} {Value}{(Rush ? "（Shift）" : "")} {(Kind == CommandKind.Cancel ? Cancel.ToString() : Answer.Result.ToString())}";
    }

    /// <summary>画面に反映する出来事（効果音など）。<see cref="DispatchFlow.TakeEvents"/> で取り出す。</summary>
    [Flags]
    public enum FlowEvents
    {
        None = 0,
        Started = 1,
        ScreenChanged = 1 << 1,
        Selected = 1 << 2,
        RouteSet = 1 << 3,
        Booked = 1 << 4,
        Refused = 1 << 5,
        Cancelled = 1 << 6,
        Entered = 1 << 7,
        Arrived = 1 << 8,
        Departed = 1 << 9,
        Exited = 1 << 10,
        Won = 1 << 11,
        Lost = 1 << 12,
    }

    /// <summary>
    /// 画面遷移と、クリックの意図を Core の進路の命令へ渡す窓口。
    /// <para>
    /// 時計：運行を始めた（再開した・速さを変えた）時刻を t0、Tick の速さを r（＝ 等速の Tick × 倍率）とし、
    /// 時刻 τ までに進める Tick は floor((τ − t0) × r)。時刻 τ の意図は τ までの Tick を進めてから当てる（022・056）。
    /// 一時停止・時計を止めている間・結果では Tick は進まない（044）。速さを変えたら t0 をその時刻に取り直す（端数は捨てる）。
    /// </para>
    /// <para>
    /// 意図は <see cref="Enqueue"/> でためて <see cref="Advance"/> が順に当てる。Tick を進めて画面が変わった（試合が終わった）フレームは、
    /// その意図と残りの意図を捨てる（060・073）。クリックは押したときの <see cref="PickVersion"/> と違えば捨てる。版は画面・試合・列車の選択が
    /// 変わるたびに進める（074）。フォーカスを失うと運行中は一時停止にして列を空にし、戻った直後の最初のクリックを捨てる（010）。
    /// </para>
    /// <para>シード：新しい運行は <c>firstSeed</c> から 1 ずつ進めた値、やり直しは同じシード。</para>
    /// </summary>
    public sealed class DispatchFlow
    {
        public const int TitleStart = 0;
        public const int TitleQuit = 1;
        public const int TitleItems = 2;

        public const int PauseResume = 0;
        public const int PauseRetry = 1;
        public const int PauseTitle = 2;
        public const int PauseItems = 3;

        /// <summary>結果の行（既定の行は「新しい運行」なので Enter で新しい運行、R で同じ運行をやり直す）。</summary>
        public const int ResultNext = 0;
        public const int ResultRetry = 1;
        public const int ResultTitle = 2;
        public const int ResultItems = 3;

        /// <summary>1 フレームにためられる意図の上限（超えた分は捨てる）。</summary>
        public const int MaxQueuedIntents = 256;

        private readonly RailConfig _config;
        private readonly ClockConfig _settings;
        private readonly TrackLayout _layout;
        private readonly Queue<Intent> _queue = new();
        private readonly List<CommandRecord> _log = new();
        private int _logBase;
        private int _nextSeed;
        private double _origin;
        private long _ticksDone;
        private int _frameBudget;
        private bool _hasFocus = true;
        private bool _dropNextPick;
        private string _toast = string.Empty;
        private FlowEvents _events;

        /// <summary>Tick の前の各列車の予約（予約から開通したかを知らせるため。試合ごとに作り直す）。</summary>
        private int[] _bookedBefore = Array.Empty<int>();

        public DispatchFlow(RailConfig config, ClockConfig settings, int firstSeed, TrackLayout? layout = null)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (settings == null) { throw new ArgumentNullException(nameof(settings)); }
            _layout = layout ?? StandardLayout.Create();
            config.Validate(_layout);
            settings.Validate();
            _config = config.Copy();
            _settings = settings.Copy();
            _nextSeed = firstSeed;
            _frameBudget = _settings.MaxTicksPerFrame;
            SelectedTrain = -1;
        }

        public FlowScreen Screen { get; private set; }

        public TrackLayout Layout => _layout;

        /// <summary>今の試合（タイトルでは null）。</summary>
        public RailRun? Run { get; private set; }

        /// <summary>何試合目か（新しいダイヤもやり直しも 1 つずつ数える）。</summary>
        public int Match { get; private set; }

        /// <summary>今の試合のシード。</summary>
        public int Seed { get; private set; }

        /// <summary>クリックの受付の版。</summary>
        public int PickVersion { get; private set; }

        /// <summary>選んでいる列車（なければ -1）。</summary>
        public int SelectedTrain { get; private set; }

        /// <summary>時計を止めているか（運行中だけ意味を持つ）。</summary>
        public bool Halted { get; private set; }

        /// <summary>速さの番号（<see cref="ClockConfig.Speeds"/>）。</summary>
        public int SpeedIndex { get; private set; }

        public int SpeedMultiplier => _settings.Speeds[SpeedIndex];

        public int SpeedCount => _settings.Speeds.Length;

        /// <summary>メニューで選んでいる行。</summary>
        public int MenuIndex { get; private set; }

        /// <summary>タイトルで「終わる」を選んだ（Unity が終了する）。</summary>
        public bool QuitRequested { get; private set; }

        /// <summary>今の試合で、1 フレームの上限を超えて飛ばした Tick の数。</summary>
        public long DroppedTicks { get; private set; }

        /// <summary>当てた命令の数（全試合の通し番号の最後）。</summary>
        public int Executed { get; private set; }

        /// <summary>まだ当てていない意図の数。</summary>
        public int QueuedIntents => _queue.Count;

        /// <summary>結果の採点（結果の画面でだけ）。</summary>
        public Grade? Result => Screen == FlowScreen.Result && Run != null ? Grade.Of(Run) : null;

        public RailConfig Config => _config.Copy();

        public ClockConfig Settings => _settings.Copy();

        /// <summary>今の画面のメニューの行数（メニューがなければ 0）。</summary>
        public int MenuItems => Screen switch
        {
            FlowScreen.Title => TitleItems,
            FlowScreen.Paused => PauseItems,
            FlowScreen.Result => ResultItems,
            _ => 0,
        };

        /// <summary>通し番号の命令の記録（今の試合の分だけ持つ。なければ null）。</summary>
        public CommandRecord? Find(int index)
        {
            var i = index - _logBase - 1;
            return i >= 0 && i < _log.Count ? _log[i] : null;
        }

        public void Enqueue(Intent intent)
        {
            if (_queue.Count < MaxQueuedIntents) { _queue.Enqueue(intent); }
        }

        /// <summary>ためた意図を順に当て、時刻 <paramref name="now"/> までの Tick を進めてフレームを終える。1 フレームに 1 回呼ぶ。</summary>
        public void Advance(double now)
        {
            while (_queue.Count > 0)
            {
                var intent = _queue.Dequeue();
                if (!_hasFocus) { continue; }
                var before = Screen;
                AdvanceTo(intent.Time);
                if (Screen != before)
                {
                    // Tick を進めて画面が変わった：前の画面で押した入力なので、このフレームの残りも当てない。
                    _queue.Clear();
                    break;
                }

                Apply(intent);
            }

            if (_hasFocus) { AdvanceTo(now); }
            _frameBudget = _settings.MaxTicksPerFrame;
        }

        /// <summary>時計と無関係に 1 Tick 進める（撮影・テスト用）。運行中でなければ何もしない（時計を止めていても進める）。</summary>
        public void StepTick()
        {
            if (Screen != FlowScreen.Running) { return; }
            Step();
        }

        /// <summary>フォーカスを失うと運行中は一時停止にし、ためた意図を捨てる。戻っても自動では再開せず、戻った直後の最初のクリックを捨てる。</summary>
        public void SetFocus(bool focus)
        {
            if (focus == _hasFocus) { return; }
            _hasFocus = focus;
            _queue.Clear();
            if (focus)
            {
                _dropNextPick = true;
                return;
            }

            if (Screen == FlowScreen.Running) { SwitchTo(FlowScreen.Paused); }
        }

        /// <summary>前回の呼び出し以降で最後に出た知らせ（なければ空）。</summary>
        public string TakeToast()
        {
            var toast = _toast;
            _toast = string.Empty;
            return toast;
        }

        /// <summary>前回の呼び出し以降に起きた出来事。</summary>
        public FlowEvents TakeEvents()
        {
            var events = _events;
            _events = FlowEvents.None;
            return events;
        }

        private void Apply(Intent intent)
        {
            if (intent.Kind == IntentKind.Pick)
            {
                if (_dropNextPick)
                {
                    _dropNextPick = false;
                    return;
                }

                if (intent.Version != PickVersion) { return; }
                ApplyPick(intent);
                return;
            }

            switch (intent.Key)
            {
                case InputKey.Up:
                case InputKey.Down:
                    if (MenuItems > 0) { MenuIndex = (MenuIndex + (intent.Key == InputKey.Up ? MenuItems - 1 : 1)) % MenuItems; }
                    break;
                case InputKey.Confirm:
                    if (Screen == FlowScreen.HowTo) { Begin(_nextSeed, intent.Time); }
                    else if (MenuItems > 0) { Choose(MenuIndex, intent.Time); }
                    break;
                case InputKey.Back:
                    if (Screen == FlowScreen.Running && SelectedTrain >= 0) { Select(-1); }
                    else if (Screen == FlowScreen.Running) { SwitchTo(FlowScreen.Paused); }
                    else if (Screen == FlowScreen.Paused) { Resume(intent.Time); }
                    else if (Screen == FlowScreen.HowTo) { SwitchTo(FlowScreen.Title); }
                    break;
                case InputKey.Halt:
                    ToggleHalt(intent.Time);
                    break;
                case InputKey.Speed:
                    ChangeSpeed(intent.Value, intent.Time);
                    break;
                case InputKey.Retry:
                    if (Screen == FlowScreen.Paused || Screen == FlowScreen.Result) { Begin(Seed, intent.Time); }
                    break;
                case InputKey.Title:
                    if (Screen == FlowScreen.Paused || Screen == FlowScreen.Result) { ToTitle(); }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(intent), intent.Key, "未定義のキーです。");
            }
        }

        private void ApplyPick(Intent intent)
        {
            switch (intent.Target)
            {
                case PickTarget.Menu:
                    if (intent.Value >= 0 && intent.Value < MenuItems)
                    {
                        MenuIndex = intent.Value;
                        Choose(intent.Value, intent.Time);
                    }

                    break;
                case PickTarget.Next:
                    if (Screen == FlowScreen.HowTo) { Begin(_nextSeed, intent.Time); }
                    break;
                case PickTarget.Halt:
                    ToggleHalt(intent.Time);
                    break;
                case PickTarget.Speed:
                    ChangeSpeed(intent.Value, intent.Time);
                    break;
                case PickTarget.Train:
                    if (Screen == FlowScreen.Running && intent.Value >= 0 && intent.Value < Run!.TrainCount) { PickTrain(intent.Value); }
                    break;
                case PickTarget.Destination:
                    if (Screen == FlowScreen.Running) { DispatchSelected(intent.Value, intent.Rush); }
                    break;
                case PickTarget.Cancel:
                    if (Screen == FlowScreen.Running && intent.Value >= 0 && intent.Value < Run!.TrainCount) { CancelTrain(intent.Value); }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(intent), intent.Target, "未定義のクリックです。");
            }
        }

        private void PickTrain(int train)
        {
            if (SelectedTrain == train)
            {
                Record(CommandKind.Deselect, train, -1, false, default, default);
                Select(-1);
                return;
            }

            Record(CommandKind.Select, train, -1, false, default, default);
            Select(train);
            _events |= FlowEvents.Selected;
            _toast = Texts.Selected(Run!, train);
        }

        /// <summary>選んでいる列車に行程を指示する。列車を選んでいなければ命令にしない。</summary>
        private void DispatchSelected(int itinerary, bool rush)
        {
            if (SelectedTrain < 0)
            {
                _toast = Texts.SelectTrainFirst;
                return;
            }

            var run = Run!;
            var train = SelectedTrain;
            var answer = run.Dispatch(train, itinerary, rush);
            Record(CommandKind.Dispatch, train, itinerary, rush, answer, default);
            _toast = Texts.DispatchAnswer(run, train, itinerary, answer);
            _events |= answer.Result switch
            {
                RouteResult.Set => FlowEvents.RouteSet,
                RouteResult.Booked or RouteResult.Advanced => FlowEvents.Booked,
                _ => FlowEvents.Refused,
            };

            // 受け付けたら選択を外す（次の列車を選べる）。拒否なら選んだまま。
            if (answer.Accepted) { Select(-1); }
        }

        private void CancelTrain(int train)
        {
            var run = Run!;
            var result = run.Cancel(train);
            Record(CommandKind.Cancel, train, -1, false, default, result);
            _toast = Texts.CancelAnswer(run, train, result);
            _events |= result == CancelResult.Booking || result == CancelResult.Route ? FlowEvents.Cancelled : FlowEvents.Refused;
            if (SelectedTrain >= 0) { Select(-1); }
        }

        private void Record(CommandKind kind, int train, int value, bool rush, RouteAnswer answer, CancelResult cancel)
        {
            Executed++;
            _log.Add(new CommandRecord(Executed, Match, Run?.Tick ?? 0, kind, train, value, rush, answer, cancel));
        }

        private void Select(int train)
        {
            if (SelectedTrain == train) { return; }
            SelectedTrain = train;
            PickVersion++;
        }

        private void Choose(int item, double time)
        {
            switch (Screen)
            {
                case FlowScreen.Title:
                    if (item == TitleStart) { SwitchTo(FlowScreen.HowTo); }
                    else if (item == TitleQuit) { QuitRequested = true; }
                    break;
                case FlowScreen.Paused:
                    if (item == PauseResume) { Resume(time); }
                    else if (item == PauseRetry) { Begin(Seed, time); }
                    else if (item == PauseTitle) { ToTitle(); }
                    break;
                case FlowScreen.Result:
                    if (item == ResultRetry) { Begin(Seed, time); }
                    else if (item == ResultNext) { Begin(_nextSeed, time); }
                    else if (item == ResultTitle) { ToTitle(); }
                    break;
            }
        }

        private void ToggleHalt(double time)
        {
            if (Screen != FlowScreen.Running) { return; }
            Halted = !Halted;
            Rebase(time);
        }

        private void ChangeSpeed(int index, double time)
        {
            if (Screen != FlowScreen.Running || index < 0 || index >= _settings.Speeds.Length || index == SpeedIndex) { return; }
            SpeedIndex = index;
            Rebase(time);
        }

        /// <summary>新しいシードなら <c>_nextSeed</c> を進める。</summary>
        private void Begin(int seed, double time)
        {
            if (seed == _nextSeed) { _nextSeed = unchecked(_nextSeed + 1); }
            Seed = seed;
            Run = new RailRun(_config, _layout, seed);
            _bookedBefore = new int[Run.TrainCount];
            Match++;
            _logBase = Executed;
            _log.Clear();
            DroppedTicks = 0;
            Halted = false;
            _toast = string.Empty;
            _events |= FlowEvents.Started;
            SelectedTrain = -1;
            SwitchTo(FlowScreen.Running);
            PickVersion++;
            Rebase(time);
        }

        private void Resume(double time)
        {
            SwitchTo(FlowScreen.Running);
            Rebase(time);
        }

        private void ToTitle()
        {
            Run = null;
            SwitchTo(FlowScreen.Title);
        }

        /// <summary>時計の起点を取り直す（NaN の時刻なら次に時刻の付いた呼び出しで決める）。</summary>
        private void Rebase(double time)
        {
            _origin = time;
            _ticksDone = 0;
        }

        private void AdvanceTo(double time)
        {
            if (Screen != FlowScreen.Running || Halted || double.IsNaN(time)) { return; }
            if (double.IsNaN(_origin))
            {
                _origin = time;
                return;
            }

            var elapsed = Math.Floor((time - _origin) * _settings.TicksPerSecond * SpeedMultiplier);
            if (!(elapsed > _ticksDone)) { return; }
            var target = elapsed > long.MaxValue / 2 ? long.MaxValue / 2 : (long)elapsed;
            if (target - _ticksDone > _frameBudget)
            {
                DroppedTicks += target - _frameBudget - _ticksDone;
                _ticksDone = target - _frameBudget;
            }

            while (_ticksDone < target && Screen == FlowScreen.Running)
            {
                _ticksDone++;
                _frameBudget--;
                Step();
            }
        }

        private void Step()
        {
            var run = Run!;
            var booked = _bookedBefore;
            for (var t = 0; t < booked.Length; t++) { booked[t] = run.BookingOf(t); }
            run.Step();
            foreach (var e in run.Events)
            {
                _events |= e.Kind switch
                {
                    RailEventKind.Entered => FlowEvents.Entered,
                    RailEventKind.Arrived => FlowEvents.Arrived,
                    RailEventKind.Departed => FlowEvents.Departed,
                    RailEventKind.Exited => FlowEvents.Exited,
                    RailEventKind.RouteSet when e.FromBooking => FlowEvents.RouteSet,
                    RailEventKind.Won => FlowEvents.Won,
                    RailEventKind.Deadlock or RailEventKind.Timeout => FlowEvents.Lost,
                    _ => FlowEvents.None,
                };
            }

            for (var t = 0; t < booked.Length; t++)
            {
                if (booked[t] >= 0 && run.BookingOf(t) < 0 && run.Status == RunStatus.Running && OpenedFromBooking(run, t)) { _toast = Texts.BookingOpened(run, t, booked[t]); }
            }

            // 選んでいる列車が退場したら選択を外す（行き先の印を出す相手がいない）。
            if (SelectedTrain >= 0 && run.TrainAt(SelectedTrain).Phase == TrainPhase.Exited) { Select(-1); }

            if (run.Status != RunStatus.Running)
            {
                _toast = Texts.Outcome(run);
                SwitchTo(FlowScreen.Result);
            }
        }

        private static bool OpenedFromBooking(RailRun run, int train)
        {
            foreach (var e in run.Events)
            {
                if (e.Kind == RailEventKind.RouteSet && e.FromBooking && e.Train == train) { return true; }
            }

            return false;
        }

        private void SwitchTo(FlowScreen screen)
        {
            if (Screen == screen) { return; }
            Screen = screen;
            if (screen != FlowScreen.Running) { SelectedTrain = -1; }
            MenuIndex = 0;
            PickVersion++;
            _events |= FlowEvents.ScreenChanged;
        }
    }
}
