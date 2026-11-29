using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 画面の流れ：タイトル（始める・遊び方・終了）→ 遊び方 → 対戦（人間 = 陣営 0、CPU = 陣営 1）→ 一時停止 → 結果（もう一度・タイトルへ）。
    /// 対戦は実時間で 20 Tick/秒に進み、入力は起きた時刻を含む Tick に効かせる。1 フレームで進める Tick には上限がある（入力の反映と時計の進行で分け合う、022）。
    /// マウスの意図は押した画面の版で照合し、フォーカスが戻った直後の 1 回を捨てる。一時停止とフォーカス喪失の間は Tick も止める（044）。
    /// 人間の入力を <see cref="Command"/> に変えるのはここだけ（選択・箱選択・右クリックの文脈・配置・攻撃移動のモード）。
    /// </summary>
    public sealed class RtsFlow
    {
        public const int Human = 0;
        public const int Computer = 1;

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

        private readonly GameRules _rules;
        private readonly CpuSettings _cpuSettings;
        private readonly FlowSettings _settings;
        private readonly Queue<Intent> _intents = new();
        private readonly List<string> _log = new();
        private readonly List<int> _selected = new();
        private int _nextSeed;
        private double _now = double.NaN;
        private double _origin;
        private long _ticksDone;
        private int _budget;
        private bool _dropNextPointer;
        private bool _pointerWhileUnfocused;
        private int _lastAlert = int.MinValue / 2;
        private int _idleCursor;

        public RtsFlow(GameRules rules, CpuSettings cpu, int firstSeed, FlowSettings? settings = null)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _cpuSettings = cpu?.Copy() ?? throw new ArgumentNullException(nameof(cpu));
            _settings = settings?.Copy() ?? new FlowSettings();
            var errors = new List<string>(_cpuSettings.Validate());
            errors.AddRange(_settings.Validate());
            if (errors.Count > 0) { throw new ArgumentException("設定が範囲の外です：" + string.Join("、", errors)); }
            _nextSeed = firstSeed;
            Log = _log.AsReadOnly();
            Selected = _selected.AsReadOnly();
            Stats = new[] { new SideStats(), new SideStats() };
        }

        public FlowScreen Screen { get; private set; } = FlowScreen.Title;

        /// <summary>画面の版：画面が替わるたびに進む。マウスの意図は押したときの版で照合する。</summary>
        public int Version { get; private set; }

        public int MenuCursor { get; private set; }

        /// <summary>描き直しの版（画面・選択・モードが替わるたびに進む）。</summary>
        public int Changes { get; private set; }

        public AudioCues Cues { get; } = new();

        public bool QuitRequested { get; private set; }

        public bool HasFocus { get; private set; } = true;

        public int MatchSeed { get; private set; }

        /// <summary>試合の通し番号（再戦で進む）。</summary>
        public int MatchSerial { get; private set; }

        public Match? Match { get; private set; }

        public CpuPlayer? Cpu { get; private set; }

        public Outcome? Outcome { get; private set; }

        public int FinishTicks { get; private set; }

        /// <summary>出来事の欄（新しい物が後ろ）。</summary>
        public IReadOnlyList<string> Log { get; }

        /// <summary>選んでいる自分のユニット（ID の順）。</summary>
        public IReadOnlyList<int> Selected { get; }

        /// <summary>選んでいる自分の建物（無ければ −1。ユニットと同時には選ばない）。</summary>
        public int SelectedBuilding { get; private set; } = -1;

        /// <summary>見ている相手のユニット・建物（情報の表示だけ。無ければ −1）。</summary>
        public int Inspected { get; private set; } = -1;

        public PointerMode Mode { get; private set; }

        /// <summary>選択の版：選んだユニット・建物が替わるたびに進む（倒れて選択から外れたときも）。HUD の板のボタンは押したときの版で照合する。</summary>
        public int SelectionVersion { get; private set; }

        /// <summary>配置のモードで置く建物。</summary>
        public BuildingKind PlaceKind { get; private set; }

        /// <summary>箱選択の始点（ドラッグしていなければ null）。</summary>
        public Vec2i? DragStart { get; private set; }

        /// <summary>陣営ごとの集計。</summary>
        public IReadOnlyList<SideStats> Stats { get; private set; }

        /// <summary>人間の指示の通し番号・最後の指示・その結果（操縦役が実行を確かめる、048）。</summary>
        public int CommandSerial { get; private set; }

        public Command? LastCommand { get; private set; }

        public Rejection LastRejection { get; private set; }

        /// <summary>試合を作る関数（テスト・撮影の場面。無ければシードから作る）。</summary>
        public Func<int, Match>? MatchFactory { get; set; }

        /// <summary>CPU を止める（テスト・撮影の場面）。</summary>
        public bool CpuEnabled { get; set; } = true;

        /// <summary>次の Tick までの進み具合（0〜1。描画の補間用。時計で進めないときは 1）。</summary>
        public float Alpha { get; private set; } = 1f;

        public bool IsPlaying => Screen == FlowScreen.Playing && Match != null && !Match.IsOver;

        public GameRules Rules => _rules;

        // ================================================================
        // 入力
        // ================================================================

        /// <summary>
        /// 意図を積む。フォーカスの無い間に届いたマウスの押下は、ウィンドウを選び直す押下なのでその場で捨て、
        /// 戻った後に捨てる物は無いと覚える（復帰の通知と押下のどちらが先に届いても、捨てるのは選び直しの 1 回だけ、058）。
        /// </summary>
        public void Enqueue(Intent intent)
        {
            if (intent.FromMouse && !HasFocus)
            {
                if (intent.Kind is IntentKind.PointerDown or IntentKind.RightClick || (intent.Kind == IntentKind.Ui)) { _pointerWhileUnfocused = true; }
                return;
            }

            _intents.Enqueue(intent);
        }

        public void Press(InputButton button, double time = double.NaN) => Enqueue(Intent.Press(button, time));

        public void Ui(UiAction action, UnitKind unit = UnitKind.Worker, BuildingKind building = BuildingKind.Base, int index = -1) => Enqueue(Intent.Ui(action, Version, unit, building, index, selection: SelectionVersion));

        /// <summary>1 フレーム：入力をその時刻の Tick で当てながら、今の時刻までの Tick を進める。</summary>
        public void Advance(double now)
        {
            if (!double.IsFinite(now)) { return; }
            if (double.IsNaN(_now))
            {
                _now = now;
                _origin = now;
            }

            _now = Math.Max(_now, now);
            _budget = _settings.MaxTicksPerFrame;
            while (_intents.Count > 0)
            {
                var intent = _intents.Dequeue();
                if (!double.IsNaN(intent.Time))
                {
                    // 入力の時刻まで進める間に画面が替わった（決着から結果へ）なら、その入力と後に続く入力は前の画面に向けたものなので捨てる（057）。
                    var screen = Screen;
                    RunTo(TickAt(Math.Min(intent.Time, _now)));
                    if (Screen != screen)
                    {
                        _intents.Clear();
                        break;
                    }
                }

                ApplyOne(intent);
            }

            RunTo(TickAt(_now));
            var fraction = ((_now - _origin) * Match.TicksPerSecond) - _ticksDone;
            Alpha = Screen == FlowScreen.Playing ? (float)Math.Min(1.0, Math.Max(0.0, fraction)) : 1f;
        }

        private long TickAt(double time) => (long)Math.Floor((time - _origin) * Match.TicksPerSecond);

        private void RunTo(long target)
        {
            while (_ticksDone < target)
            {
                if (_budget <= 0)
                {
                    // 処理落ち：残りの時間は飛ばす（入力は順に当て続ける）。
                    _ticksDone = target;
                    return;
                }

                _budget--;
                _ticksDone++;
                TickOnce();
            }
        }

        /// <summary>時計を使わずに、入力を当ててから Tick を進める（テスト・撮影）。</summary>
        public void StepTicks(int ticks)
        {
            Alpha = 1f;
            FlushIntents();
            for (var i = 0; i < ticks; i++) { TickOnce(); }
        }

        public void FlushIntents()
        {
            while (_intents.Count > 0) { ApplyOne(_intents.Dequeue()); }
        }

        private void ApplyOne(Intent intent)
        {
            var screen = Screen;
            Apply(intent);
            if (Screen != screen) { _intents.Clear(); }
        }

        /// <summary>フォーカスを失ったら保留の入力・ドラッグ・モードを捨てて一時停止し、戻った直後のマウスの押下を 1 つ捨てる。</summary>
        public void OnFocusChanged(bool hasFocus)
        {
            if (hasFocus == HasFocus) { return; }
            HasFocus = hasFocus;
            if (hasFocus)
            {
                _dropNextPointer = !_pointerWhileUnfocused;
                return;
            }

            _pointerWhileUnfocused = false;
            _dropNextPointer = false;
            _intents.Clear();
            DragStart = null;
            SetMode(PointerMode.Select);
            if (Screen == FlowScreen.Playing) { Pause(); }
        }

        private void Apply(Intent intent)
        {
            if (!HasFocus) { return; }
            if (intent.FromMouse && intent.Kind != IntentKind.PointerUp && _dropNextPointer)
            {
                _dropNextPointer = false;
                return;
            }

            if (intent.Kind != IntentKind.Button && intent.Version != Version) { return; }
            switch (Screen)
            {
                case FlowScreen.Title:
                    Menu(intent, TitleCount, ConfirmTitle);
                    break;
                case FlowScreen.HowTo:
                    if ((intent.Kind == IntentKind.Button && intent.Button is InputButton.Confirm or InputButton.Cancel) || (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Menu))
                    {
                        Cues.Choose++;
                        SetScreen(FlowScreen.Title);
                    }

                    break;
                case FlowScreen.Paused:
                    if (intent.Kind == IntentKind.Button && intent.Button == InputButton.Cancel) { Resume(); }
                    else { Menu(intent, PauseCount, ConfirmPause); }
                    break;
                case FlowScreen.Result:
                    Menu(intent, ResultCount, ConfirmResult);
                    break;
                case FlowScreen.Playing:
                    ApplyPlaying(intent);
                    break;
                default:
                    throw new InvalidOperationException($"未知の画面 {Screen}");
            }
        }

        private void Menu(Intent intent, int count, Action confirm)
        {
            if (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Menu && intent.Index >= 0 && intent.Index < count)
            {
                MenuCursor = intent.Index;
                confirm();
                return;
            }

            if (intent.Kind != IntentKind.Button) { return; }
            switch (intent.Button)
            {
                case InputButton.Up:
                    MenuCursor = (MenuCursor + count - 1) % count;
                    Cues.Cursor++;
                    Changes++;
                    break;
                case InputButton.Down:
                    MenuCursor = (MenuCursor + 1) % count;
                    Cues.Cursor++;
                    Changes++;
                    break;
                case InputButton.Confirm:
                    confirm();
                    break;
            }
        }

        private void ApplyPlaying(Intent intent)
        {
            var match = Match!;
            if (intent.Kind == IntentKind.Button && intent.Button == InputButton.Cancel)
            {
                if (Mode != PointerMode.Select) { SetMode(PointerMode.Select); }
                else if (DragStart != null) { DragStart = null; }
                else if (_selected.Count > 0 || SelectedBuilding >= 0 || Inspected >= 0) { ClearSelection(); }
                else { Pause(); }
                return;
            }

            if (intent.Kind == IntentKind.Ui && intent.Action == UiAction.Pause)
            {
                Pause();
                return;
            }

            // 決着の後は、盤の操作を捨てる（一時停止は上で受け付ける）。
            if (match.IsOver) { return; }
            switch (intent.Kind)
            {
                case IntentKind.Button:
                    Key(intent.Button);
                    break;
                case IntentKind.Ui:
                    UiPlaying(intent);
                    break;
                case IntentKind.PointerDown:
                    PointerDown(intent.Point, intent.Shift);
                    break;
                case IntentKind.PointerUp:
                    PointerUp(intent.Point, intent.Shift);
                    break;
                case IntentKind.RightClick:
                    RightClick(intent.Point);
                    break;
            }
        }

        private void Key(InputButton button)
        {
            switch (button)
            {
                case InputButton.Stop:
                    Order(Command.Stop(_selected));
                    break;
                case InputButton.AttackMove:
                    BeginAttackMove();
                    break;
                case InputButton.BuildBarracks:
                    BeginPlace(BuildingKind.Barracks);
                    break;
                case InputButton.BuildDepot:
                    BeginPlace(BuildingKind.Depot);
                    break;
                case InputButton.SelectArmy:
                    SelectArmy();
                    break;
                case InputButton.SelectIdleWorker:
                    SelectIdleWorker();
                    break;
            }
        }

        private void UiPlaying(Intent intent)
        {
            // 選んだ物に向けたボタンは、押した後に選択が替わっていれば捨てる（別の建物の生産・別のユニットへの指示にしない）。
            var targeted = intent.Action is UiAction.Train or UiAction.CancelTrain or UiAction.CancelFoundation or UiAction.Build or UiAction.Stop or UiAction.AttackMove;
            if (targeted && intent.Selection >= 0 && intent.Selection != SelectionVersion) { return; }
            switch (intent.Action)
            {
                case UiAction.Train:
                    if (SelectedBuilding >= 0) { Order(Command.Train(SelectedBuilding, intent.Unit)); }
                    break;
                case UiAction.CancelTrain:
                    if (SelectedBuilding >= 0) { Order(Command.CancelTrain(SelectedBuilding, intent.Index)); }
                    break;
                case UiAction.CancelFoundation:
                    if (SelectedBuilding >= 0) { Order(Command.CancelFoundation(SelectedBuilding)); }
                    break;
                case UiAction.Build:
                    BeginPlace(intent.Building);
                    break;
                case UiAction.Stop:
                    Order(Command.Stop(_selected));
                    break;
                case UiAction.AttackMove:
                    BeginAttackMove();
                    break;
                case UiAction.SelectArmy:
                    SelectArmy();
                    break;
                case UiAction.SelectIdleWorker:
                    SelectIdleWorker();
                    break;
            }
        }

        private void BeginAttackMove()
        {
            if (!HasSoldiersOrWorkers()) { return; }
            SetMode(PointerMode.AttackMove);
        }

        private bool HasSoldiersOrWorkers() => _selected.Count > 0;

        private void BeginPlace(BuildingKind kind)
        {
            if (FirstSelectedWorker() == null)
            {
                Reject("作業員を選んでから建ててください");
                return;
            }

            if (!GameRules.CanBuild(kind)) { return; }
            if (!Match!.TreasuryOf(Human).CanAfford(_rules.CostOf(kind)))
            {
                Reject($"{Messages.BuildingName(kind)}には{Messages.Cost(_rules.CostOf(kind))}が要ります");
                return;
            }

            PlaceKind = kind;
            SetMode(PointerMode.Place);
        }

        private Unit? FirstSelectedWorker()
        {
            foreach (var id in _selected)
            {
                if (Match!.UnitById(id) is { Kind: UnitKind.Worker } u) { return u; }
            }

            return null;
        }

        /// <summary>配置の矩形の左下のマス（カーソルを建物の中心に合わせる）。</summary>
        public (int X, int Y) PlaceCell(Vec2i point, BuildingKind kind)
        {
            var size = _rules.Size(kind);
            return (Space.CellOf(point.X - ((size - 1) * Space.Half)), Space.CellOf(point.Y - ((size - 1) * Space.Half)));
        }

        private void PointerDown(Vec2i p, bool shift)
        {
            switch (Mode)
            {
                case PointerMode.Place:
                    {
                        var worker = NearestSelectedWorker(p);
                        if (worker == null)
                        {
                            SetMode(PointerMode.Select);
                            return;
                        }

                        var (x, y) = PlaceCell(p, PlaceKind);
                        var r = Order(Command.Build(worker.Id, PlaceKind, x, y));
                        if (r == Rejection.None && !shift) { SetMode(PointerMode.Select); }
                        return;
                    }

                case PointerMode.AttackMove:
                    Order(Command.AttackMove(_selected, p));
                    SetMode(PointerMode.Select);
                    return;
                default:
                    DragStart = p;
                    Changes++;
                    return;
            }
        }

        private Unit? NearestSelectedWorker(Vec2i p)
        {
            Unit? best = null;
            long bestD = long.MaxValue;
            foreach (var id in _selected)
            {
                if (Match!.UnitById(id) is not { Kind: UnitKind.Worker } u) { continue; }
                var d = Vec2i.DistanceSquared(u.Position, p);
                if (d < bestD)
                {
                    best = u;
                    bestD = d;
                }
            }

            return best;
        }

        private void PointerUp(Vec2i p, bool shift)
        {
            if (DragStart is not { } start) { return; }
            DragStart = null;
            Changes++;
            var dx = Math.Abs(p.X - start.X);
            var dy = Math.Abs(p.Y - start.Y);
            if (Math.Max(dx, dy) < _settings.DragThreshold) { ClickSelect(p, shift); }
            else { BoxSelect(start, p, shift); }
        }

        /// <summary>点の上の自分のユニット（中心に最も近い者）、無ければ建物。</summary>
        public Unit? UnitAt(Vec2i p, int side)
        {
            Unit? best = null;
            long bestD = long.MaxValue;
            foreach (var u in Match!.Units)
            {
                if (u.Side != side) { continue; }
                long reach = _rules.Radius(u.Kind) + 64;
                var d = Vec2i.DistanceSquared(u.Position, p);
                if (d <= reach * reach && d < bestD)
                {
                    best = u;
                    bestD = d;
                }
            }

            return best;
        }

        public Building? BuildingAt(Vec2i p, int side)
        {
            foreach (var b in Match!.Buildings)
            {
                if (b.Side == side && b.Rect.DistanceSquared(p) == 0) { return b; }
            }

            return null;
        }

        public ResourceNode? NodeAt(Vec2i p)
        {
            var x = Space.CellOf(p.X);
            var y = Space.CellOf(p.Y);
            foreach (var n in Match!.Nodes)
            {
                if (n.X == x && n.Y == y) { return n; }
            }

            return null;
        }

        private void ClickSelect(Vec2i p, bool shift)
        {
            if (UnitAt(p, Human) is { } u)
            {
                SelectedBuilding = -1;
                Inspected = -1;
                if (shift)
                {
                    if (!_selected.Remove(u.Id)) { Insert(u.Id); }
                }
                else
                {
                    _selected.Clear();
                    _selected.Add(u.Id);
                }

                Selection();
                return;
            }

            if (BuildingAt(p, Human) is { } b)
            {
                _selected.Clear();
                Inspected = -1;
                SelectedBuilding = b.Id;
                Selection();
                return;
            }

            var foe = UnitAt(p, Computer)?.Id ?? BuildingAt(p, Computer)?.Id ?? -1;
            if (foe >= 0 && !shift)
            {
                _selected.Clear();
                SelectedBuilding = -1;
                Inspected = foe;
                Selection();
                return;
            }

            if (!shift) { ClearSelection(); }
        }

        private void Insert(int id)
        {
            if (_selected.Count >= Command.MaxUnits) { return; }
            var i = 0;
            while (i < _selected.Count && _selected[i] < id) { i++; }
            _selected.Insert(i, id);
        }

        private void BoxSelect(Vec2i a, Vec2i b, bool shift)
        {
            var x0 = Math.Min(a.X, b.X);
            var x1 = Math.Max(a.X, b.X);
            var y0 = Math.Min(a.Y, b.Y);
            var y1 = Math.Max(a.Y, b.Y);
            var found = new List<int>();
            foreach (var u in Match!.Units)
            {
                if (u.Side != Human) { continue; }
                var r = _rules.Radius(u.Kind);
                if (u.Position.X + r < x0 || u.Position.X - r > x1 || u.Position.Y + r < y0 || u.Position.Y - r > y1) { continue; }
                found.Add(u.Id);
            }

            if (found.Count == 0)
            {
                if (!shift) { ClearSelection(); }
                return;
            }

            if (!shift) { _selected.Clear(); }
            SelectedBuilding = -1;
            Inspected = -1;
            foreach (var id in found)
            {
                if (!_selected.Contains(id)) { Insert(id); }
            }

            Selection();
        }

        private void SelectArmy()
        {
            _selected.Clear();
            foreach (var u in Match!.Units)
            {
                if (u.Side == Human && u.Kind != UnitKind.Worker && _selected.Count < Command.MaxUnits) { _selected.Add(u.Id); }
            }

            SelectedBuilding = -1;
            Inspected = -1;
            Selection();
        }

        /// <summary>何もしていない作業員を順に 1 人ずつ選ぶ。</summary>
        private void SelectIdleWorker()
        {
            var idle = new List<Unit>();
            foreach (var u in Match!.Units)
            {
                if (u.Side == Human && u.Kind == UnitKind.Worker && u.Order.Kind == OrderKind.Idle) { idle.Add(u); }
            }

            if (idle.Count == 0)
            {
                Reject("何もしていない作業員はいません");
                return;
            }

            var pick = idle[_idleCursor % idle.Count];
            _idleCursor++;
            _selected.Clear();
            _selected.Add(pick.Id);
            SelectedBuilding = -1;
            Inspected = -1;
            Selection();
        }

        private void ClearSelection()
        {
            if (_selected.Count == 0 && SelectedBuilding < 0 && Inspected < 0) { return; }
            _selected.Clear();
            SelectedBuilding = -1;
            Inspected = -1;
            SetMode(PointerMode.Select);
            SelectionVersion++;
            Changes++;
        }

        private void Selection()
        {
            SetMode(PointerMode.Select);
            Cues.Select++;
            SelectionVersion++;
            Changes++;
        }

        /// <summary>右クリック：モードを取り消すか、選んだユニットへ文脈の指示（敵 = 攻撃、資源 = 採掘、自分の基礎 = 建設の再開、地面 = 移動）。</summary>
        private void RightClick(Vec2i p)
        {
            if (Mode != PointerMode.Select)
            {
                SetMode(PointerMode.Select);
                return;
            }

            if (_selected.Count == 0) { return; }
            var match = Match!;
            var foe = UnitAt(p, Computer)?.Id ?? BuildingAt(p, Computer)?.Id ?? -1;
            if (foe >= 0)
            {
                Order(Command.Attack(_selected, foe));
                return;
            }

            var workers = new List<int>();
            var others = new List<int>();
            foreach (var id in _selected)
            {
                if (match.UnitById(id)?.Kind == UnitKind.Worker) { workers.Add(id); }
                else { others.Add(id); }
            }

            var node = NodeAt(p);
            var site = BuildingAt(p, Human) is { Complete: false } f ? f : null;
            if (workers.Count > 0 && (node != null || site != null))
            {
                Order(node != null ? Command.Gather(workers, node.Id) : Command.Resume(workers, site!.Id));
                if (others.Count > 0) { Order(Command.Move(others, p), false); }
                return;
            }

            Order(Command.Move(_selected, p));
        }

        /// <summary>人間の指示を当て、結果を記録する（拒否は理由を出し、音を鳴らす）。</summary>
        private Rejection Order(Command command, bool sound = true)
        {
            var match = Match!;
            var start = match.Events.Count;
            var r = match.Issue(Human, command);
            CommandSerial++;
            LastCommand = command;
            LastRejection = r;
            if (r != Rejection.None)
            {
                if (r != Rejection.NoUnits) { Reject(Messages.Reason(r)); }
                return r;
            }

            if (sound) { Cues.Order++; }
            Collect(match, start);
            Changes++;
            return r;
        }

        private void Reject(string text)
        {
            Cues.Reject++;
            AddLog(text);
            Changes++;
        }

        private void SetMode(PointerMode mode)
        {
            if (Mode == mode) { return; }
            Mode = mode;
            Changes++;
        }

        // ================================================================
        // 進行
        // ================================================================

        private void TickOnce()
        {
            if (Screen != FlowScreen.Playing || Match == null || !HasFocus) { return; }
            var match = Match;
            if (match.IsOver)
            {
                if (--FinishTicks <= 0) { ToResult(); }
                return;
            }

            if (CpuEnabled && Cpu != null)
            {
                foreach (var c in Cpu.Think(match)) { Cpu.Report(c, match.Issue(Computer, c)); }
            }

            match.Step();
            Collect(match, 0);
            Prune(match);
        }

        /// <summary>倒れたユニット・壊れた建物を選択から外す。</summary>
        private void Prune(Match match)
        {
            var changed = _selected.RemoveAll(id => match.UnitById(id) == null) > 0;
            if (SelectedBuilding >= 0 && match.BuildingById(SelectedBuilding) == null)
            {
                SelectedBuilding = -1;
                changed = true;
            }

            if (Inspected >= 0 && match.UnitById(Inspected) == null && match.BuildingById(Inspected) == null)
            {
                Inspected = -1;
                changed = true;
            }

            if (Mode == PointerMode.Place && FirstSelectedWorker() == null) { SetMode(PointerMode.Select); }
            if (Mode == PointerMode.AttackMove && _selected.Count == 0) { SetMode(PointerMode.Select); }
            if (!changed) { return; }
            SelectionVersion++;
            Changes++;
        }

        /// <summary>出来事を音の合図・出来事の欄・集計へ。</summary>
        private void Collect(Match match, int start)
        {
            for (var i = start; i < match.Events.Count; i++)
            {
                var e = match.Events[i];
                var mine = e.Side == Human;
                switch (e.Kind)
                {
                    case GameEventKind.Trained:
                        Stats[e.Side].Trained++;
                        if (mine)
                        {
                            Cues.Trained++;
                            AddLog($"{Messages.UnitName((UnitKind)e.Amount)}ができました");
                        }

                        break;
                    case GameEventKind.QueueBlocked:
                        if (mine) { AddLog((QueueBlock)e.Other == QueueBlock.Supply ? "人口が足りません（補給所を建てる）" : "建物の周りがふさがっていて、ユニットが出られません"); }
                        break;
                    case GameEventKind.JobFailed:
                        if (mine) { Reject((OrderKind)e.Amount == OrderKind.Gather ? "作業員が資源へ行けないので、待機に戻りました" : "作業員が基礎へ行けないので、待機に戻りました"); }
                        break;
                    case GameEventKind.FoundationPlaced:
                        if (mine) { Cues.Place++; }
                        break;
                    case GameEventKind.BuildFailed:
                        if (mine) { Reject($"{Messages.BuildingName((BuildingKind)e.Amount)}を建てられません：{Messages.Reason(e.Rejection)}"); }
                        break;
                    case GameEventKind.Completed:
                        Stats[e.Side].Built++;
                        if (mine)
                        {
                            Cues.Built++;
                            AddLog($"{Messages.BuildingName((BuildingKind)e.Amount)}が完成しました");
                        }

                        break;
                    case GameEventKind.Deposited:
                        Stats[e.Side].Gathered += e.Amount;
                        break;
                    case GameEventKind.Depleted:
                        if (mine) { AddLog($"{Messages.ResourceName((ResourceKind)e.Other)}のマスが 1 つ尽きました"); }
                        break;
                    case GameEventKind.Attacked:
                        Cues.Attack++;
                        if (!mine && match.Tick - _lastAlert >= _settings.AlertTicks && OwnTarget(match, e.Target))
                        {
                            _lastAlert = match.Tick;
                            Cues.Alert++;
                            AddLog("攻撃を受けています");
                        }

                        break;
                    case GameEventKind.UnitKilled:
                        Cues.Kill++;
                        Stats[e.Side].Lost++;
                        Stats[1 - e.Side].Kills++;
                        break;
                    case GameEventKind.BuildingDestroyed:
                        Cues.Destroyed++;
                        Stats[1 - e.Side].Razed++;
                        // 本拠地は決着の文で知らせる。
                        if ((BuildingKind)e.Amount != BuildingKind.Base) { AddLog(mine ? $"{Messages.BuildingName((BuildingKind)e.Amount)}を壊されました" : $"相手の{Messages.BuildingName((BuildingKind)e.Amount)}を壊しました"); }
                        break;
                    case GameEventKind.GameOver:
                        Cues.End++;
                        FinishTicks = _settings.FinishTicks;
                        AddLog(e.Side == Human ? "相手の本拠地を壊しました！" : e.Side < 0 ? "両方の本拠地が倒れました" : "本拠地を壊されました");
                        break;
                }
            }
        }

        /// <summary>攻撃の相手が人間の物か（倒れて除かれたユニットは出来事の陣営で分からないので、建物とユニットの両方を見る）。</summary>
        private static bool OwnTarget(Match match, int target)
        {
            if (match.UnitById(target) is { } u) { return u.Side == Human; }
            if (match.BuildingById(target) is { } b) { return b.Side == Human; }
            return false;
        }

        private void AddLog(string text)
        {
            _log.Add(text);
            while (_log.Count > _settings.LogLines) { _log.RemoveAt(0); }
            Changes++;
        }

        // ================================================================
        // 画面
        // ================================================================

        private void ConfirmTitle()
        {
            Cues.Choose++;
            switch (MenuCursor)
            {
                case TitleStart:
                    StartMatch();
                    break;
                case TitleHowTo:
                    SetScreen(FlowScreen.HowTo);
                    break;
                default:
                    QuitRequested = true;
                    break;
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
            if (MenuCursor == ResultAgain) { StartMatch(); }
            else { ToTitle(); }
        }

        private void StartMatch()
        {
            MatchSeed = _nextSeed;

            // 再戦は新しいシード（起動時の値から試合ごとに進める、010）。
            _nextSeed = unchecked((_nextSeed * 1103515245) + 12345);
            Match = MatchFactory?.Invoke(MatchSeed) ?? Core.Match.Create(_rules, MatchSeed);
            Cpu = new CpuPlayer(Computer, _cpuSettings, MatchSeed);
            MatchSerial++;
            Outcome = null;
            FinishTicks = _settings.FinishTicks;
            Stats = new[] { new SideStats(), new SideStats() };
            ResetPlayState();
            SetScreen(FlowScreen.Playing);
            AddLog("作業員で資源を集め、兵を作って相手の本拠地を壊そう");
        }

        private void ResetPlayState()
        {
            _log.Clear();
            _selected.Clear();
            SelectedBuilding = -1;
            Inspected = -1;
            SelectionVersion++;
            Mode = PointerMode.Select;
            DragStart = null;
            _lastAlert = int.MinValue / 2;
            _idleCursor = 0;
            LastCommand = null;
            LastRejection = Rejection.None;
        }

        private void ToResult()
        {
            var m = Match!;
            Outcome = m.Winner == Human ? App.Outcome.Win : m.Winner < 0 ? App.Outcome.Draw : App.Outcome.Loss;
            MenuCursor = ResultAgain;
            DragStart = null;
            Mode = PointerMode.Select;
            SetScreen(FlowScreen.Result);
        }

        private void ToTitle()
        {
            Match = null;
            Cpu = null;
            ResetPlayState();
            MenuCursor = TitleStart;
            SetScreen(FlowScreen.Title);
        }

        private void Pause()
        {
            MenuCursor = PauseResume;
            DragStart = null;
            Mode = PointerMode.Select;
            SetScreen(FlowScreen.Paused);
        }

        private void Resume() => SetScreen(FlowScreen.Playing);

        private void SetScreen(FlowScreen screen)
        {
            Screen = screen;
            Version++;
            Changes++;
            _origin = double.IsNaN(_now) ? 0 : _now;
            _ticksDone = 0;
        }
    }
}
