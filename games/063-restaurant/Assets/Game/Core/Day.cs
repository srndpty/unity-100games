using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>席の状態。</summary>
    public enum TableState
    {
        Clean,
        Occupied,

        /// <summary>客が帰った後で、片付けが要る。</summary>
        Dirty,
    }

    public enum DayEventKind
    {
        Arrived,

        /// <summary>行列が満杯で入らずに帰った。</summary>
        TurnedAway,

        /// <summary>案内のために行列から連れ出した。</summary>
        Escorted,
        Seated,

        /// <summary>検討が終わって注文を待ち始めた。</summary>
        ReadyToOrder,
        Ordered,

        /// <summary>料理口に料理が出た。</summary>
        Cooked,
        PickedUp,
        Served,

        /// <summary>食べ終わって会計を待ち始めた。</summary>
        ReadyToPay,
        Paid,
        Cleared,
        Returned,

        /// <summary>待ち時間が猶予を超えて満足度が下がった（下がった Tick ごと）。</summary>
        SatisfactionDropped,
        LeftAngry,
        LeftAtClose,
        TaskReserved,
        TaskCanceled,

        /// <summary>前提が崩れて作業が実行されずに消えた。</summary>
        TaskExpired,
        TaskDone,
        DayClosed,
    }

    public readonly struct DayEvent
    {
        public DayEvent(DayEventKind kind, int party = -1, int table = -1, int task = -1, long value = 0, Refusal refusal = Refusal.None)
        {
            Kind = kind;
            Party = party;
            Table = table;
            Task = task;
            Value = value;
            Refusal = refusal;
        }

        public DayEventKind Kind { get; }

        public int Party { get; }

        public int Table { get; }

        public int Task { get; }

        public long Value { get; }

        public Refusal Refusal { get; }

        public override string ToString() => $"{Kind}(組 {Party}, 席 {Table}, 作業 {Task}, {Value}, {Refusal})";
    }

    /// <summary>
    /// 1 日の営業（1 試合）。客の組は FSM（<see cref="PartyState"/>）で、入口の行列と料理人の注文票の列は FIFO で管理する。
    /// 給仕はプレイヤーが予約した作業の列を先頭から順に、通路を歩いて実行する。
    /// 予約は受付（<see cref="Check"/>）で対象を確保し、取り消し・客の退店で列の後ろが成り立たなくなれば、その作業を失効させて列を常に整合させる。
    /// Tick の順序：来店 → 給仕（移動と作業） → 料理人 → 客（検討・食事の時計、待ち時間と満足度、怒りの退店） → 閉店の判定。
    /// 予約と取り消しは Tick の間に呼ぶ命令で、その場で効く。出来事は次の <see cref="Step"/> の始めに消える。
    /// </summary>
    public sealed class Day
    {
        private readonly DinerConfig _config;
        private readonly ReadOnlyCollection<Arrival> _arrivals;
        private readonly List<Party> _parties;
        private readonly List<int> _queue;
        private readonly TableState[] _tables;
        private readonly int[] _tableParty;
        private readonly List<int> _tickets;
        private readonly int[] _pass;
        private readonly List<WaiterTask> _tasks;
        private readonly List<int> _path;
        private readonly List<DayEvent> _events;

        // 変わらない物（規則・店の配置・来店予定）の指紋。作るときに 1 回だけ求めてハッシュに混ぜる。
        private readonly uint _rulesPrint;
        private readonly uint _layoutPrint;
        private readonly uint _arrivalsPrint;

        private Day(DinerLayout layout, DinerConfig config, int seed, IReadOnlyList<Arrival>? arrivals)
        {
            var errors = config.Validate(layout);
            if (errors.Count > 0) { throw new ArgumentException("設定が不正です：" + string.Join("、", errors)); }
            Layout = layout;
            _config = config.Copy();
            Seed = seed;
            _arrivals = arrivals == null ? ArrivalPlan.Create(_config, seed) : CheckArrivals(arrivals, _config, layout);
            _rulesPrint = _config.Fingerprint();
            _layoutPrint = layout.Fingerprint();
            _arrivalsPrint = ArrivalPlan.Fingerprint(_arrivals);
            _parties = new List<Party>();
            _queue = new List<int>();
            _tables = new TableState[layout.Tables.Count];
            _tableParty = new int[layout.Tables.Count];
            for (var i = 0; i < _tableParty.Length; i++) { _tableParty[i] = -1; }
            _tickets = new List<int>();
            _pass = new int[_config.PassCapacity];
            for (var i = 0; i < _pass.Length; i++) { _pass[i] = -1; }
            _tasks = new List<WaiterTask>();
            _path = new List<int>();
            _events = new List<DayEvent>();
            WaiterNode = DinerLayout.HostNode;
            WaiterPosition = layout.Nodes[WaiterNode];
            Cooking = -1;
            HandParty = -1;
            HandTable = -1;
            NextTaskId = 1;
            Parties = _parties.AsReadOnly();
            Queue = _queue.AsReadOnly();
            Tickets = _tickets.AsReadOnly();
            Tasks = _tasks.AsReadOnly();
            Events = _events.AsReadOnly();
            Path = _path.AsReadOnly();
        }

        private Day(Day o)
        {
            Layout = o.Layout;
            _config = o._config;
            Seed = o.Seed;
            _arrivals = o._arrivals;
            _rulesPrint = o._rulesPrint;
            _layoutPrint = o._layoutPrint;
            _arrivalsPrint = o._arrivalsPrint;
            _parties = o._parties.ConvertAll(p => p.Copy());
            _queue = new List<int>(o._queue);
            _tables = (TableState[])o._tables.Clone();
            _tableParty = (int[])o._tableParty.Clone();
            _tickets = new List<int>(o._tickets);
            _pass = (int[])o._pass.Clone();
            _tasks = o._tasks.ConvertAll(t => t.Copy());
            _path = new List<int>(o._path);
            _events = new List<DayEvent>(o._events);
            Tick = o.Tick;
            IsClosed = o.IsClosed;
            Sales = o.Sales;
            NextArrival = o.NextArrival;
            TurnedAway = o.TurnedAway;
            WaiterNode = o.WaiterNode;
            WaiterPosition = o.WaiterPosition;
            BusyTicks = o.BusyTicks;
            Hand = o.Hand;
            HandParty = o.HandParty;
            HandTable = o.HandTable;
            Cooking = o.Cooking;
            CookLeft = o.CookLeft;
            NextTaskId = o.NextTaskId;
            Parties = _parties.AsReadOnly();
            Queue = _queue.AsReadOnly();
            Tickets = _tickets.AsReadOnly();
            Tasks = _tasks.AsReadOnly();
            Events = _events.AsReadOnly();
            Path = _path.AsReadOnly();
        }

        public DinerLayout Layout { get; }

        public int Seed { get; }

        public int Tick { get; private set; }

        /// <summary>1 日が終わって売上が確定した。以後は何も変わらない。</summary>
        public bool IsClosed { get; private set; }

        /// <summary>営業時間（来店の受付）が終わったか。</summary>
        public bool IsAfterHours => Tick >= _config.OpenTicks;

        public int OpenTicks => _config.OpenTicks;

        public int CloseLimitTicks => _config.OpenTicks + _config.OvertimeTicks;

        /// <summary>帳簿の合計（代金 ＋ チップ）。<see cref="IsClosed"/> になった時点で確定する。</summary>
        public long Sales { get; private set; }

        public int TargetSales => _config.TargetSales;

        public int Stars => Sales >= _config.ThreeStarSales ? 3 : Sales >= _config.TwoStarSales ? 2 : Sales >= _config.TargetSales ? 1 : 0;

        public bool Succeeded => Sales >= _config.TargetSales;

        /// <summary>来店予定のうち、次に来る組の番号。</summary>
        public int NextArrival { get; private set; }

        public ReadOnlyCollection<Arrival> Arrivals => _arrivals;

        /// <summary>行列が満杯で入れなかった組の数。</summary>
        public int TurnedAway { get; private set; }

        /// <summary>店に入った組（番号 = 組の番号）。入れなかった組は含まない。</summary>
        public ReadOnlyCollection<Party> Parties { get; }

        /// <summary>行列の組の番号。0 が先頭。</summary>
        public ReadOnlyCollection<int> Queue { get; }

        /// <summary>料理人の注文票の列（組の番号、作っている物は含まない）。</summary>
        public ReadOnlyCollection<int> Tickets { get; }

        /// <summary>料理人が作っている組（なければ -1）。</summary>
        public int Cooking { get; private set; }

        /// <summary>作っている料理の残り Tick（0 で料理口が空くのを待つ）。</summary>
        public int CookLeft { get; private set; }

        /// <summary>給仕の予約の列。0 が実行中（または次に実行する）作業。</summary>
        public ReadOnlyCollection<WaiterTask> Tasks { get; }

        public int TaskCapacity => _config.TaskCapacity;

        /// <summary>次に受け付ける作業の番号。</summary>
        public int NextTaskId { get; private set; }

        public Vec2i WaiterPosition { get; private set; }

        /// <summary>給仕が最後に着いた節点。</summary>
        public int WaiterNode { get; private set; }

        /// <summary>これから通る節点（0 が次の節点）。</summary>
        public ReadOnlyCollection<int> Path { get; }

        /// <summary>作業の手間の残り Tick。</summary>
        public int BusyTicks { get; private set; }

        public HandKind Hand { get; private set; }

        /// <summary>手の料理の組（料理を持っていなければ -1）。</summary>
        public int HandParty { get; private set; }

        /// <summary>手の食器を下げた席。</summary>
        public int HandTable { get; private set; }

        public ReadOnlyCollection<DayEvent> Events { get; }

        /// <summary>作ったときの設定の写し。</summary>
        public DinerConfig Config => _config.Copy();

        public int PaidCount => Count(PartyState.Paid);

        public int AngryCount => Count(PartyState.Angry);

        public int ClosedOutCount => Count(PartyState.ClosedOut);

        public int InsideCount
        {
            get
            {
                var n = 0;
                foreach (var p in _parties) { if (p.IsInside) { n++; } }
                return n;
            }
        }

        /// <summary>払って帰った組の満足度の平均（切り捨て、いなければ 0）。</summary>
        public int AverageSatisfaction
        {
            get
            {
                long sum = 0;
                var n = 0;
                foreach (var p in _parties)
                {
                    if (p.State != PartyState.Paid) { continue; }
                    sum += p.Satisfaction;
                    n++;
                }

                return n == 0 ? 0 : (int)(sum / n);
            }
        }

        public static Day Create(DinerConfig config, int seed) => new(DinerLayout.Default(), config, seed, null);

        public static Day Create(DinerLayout layout, DinerConfig config, int seed) => new(layout, config, seed, null);

        /// <summary>来店予定を指定して作る（テストと撮影の場面用）。時刻は昇順で営業時間内、人数は 1〜最大の席。</summary>
        public static Day Scripted(DinerConfig config, IReadOnlyList<Arrival> arrivals) => new(DinerLayout.Default(), config, 0, arrivals);

        private static ReadOnlyCollection<Arrival> CheckArrivals(IReadOnlyList<Arrival> arrivals, DinerConfig config, DinerLayout layout)
        {
            var list = new List<Arrival>();
            var last = -1;
            foreach (var a in arrivals)
            {
                if (a.Tick < last || a.Tick < 0 || a.Tick >= config.OpenTicks) { throw new ArgumentException($"来店の時刻 {a.Tick} が不正です（昇順で 0〜{config.OpenTicks - 1}）。"); }
                if (a.Size < 1 || a.Size > layout.MaxSeats) { throw new ArgumentException($"来店の人数 {a.Size} が不正です。"); }
                if ((int)a.Kind < 0 || (int)a.Kind >= DinerConfig.TypeCount) { throw new ArgumentException($"客のタイプ {a.Kind} が不正です。"); }
                last = a.Tick;
                list.Add(a);
            }

            return list.AsReadOnly();
        }

        public Day Clone() => new(this);

        public TableState TableStateOf(int table) => _tables[table];

        /// <summary>席に座っている組（いなければ -1）。</summary>
        public int PartyAt(int table) => _tableParty[table];

        /// <summary>料理口の枠の料理の組（空なら -1）。</summary>
        public int PassAt(int slot) => _pass[slot];

        public int PassCount => _pass.Length;

        public int PassSlotOf(int party) => Array.IndexOf(_pass, party);

        public CustomerTypeConfig TypeOf(CustomerKind kind) => _config.Type(kind).Copy();

        /// <summary>組の今の待ち状態で満足度が下がり始めるまでの残り Tick（待ち状態でなければ 0）。</summary>
        public int GraceLeft(int party)
        {
            var p = _parties[party];
            return p.IsWaiting ? Math.Max(0, _config.Type(p.Kind).GraceTicks - p.WaitedTicks) : 0;
        }

        /// <summary>組が払うなら払う額（代金 ＋ 今の満足度でのチップ）。</summary>
        public long PaymentOf(int party)
        {
            var p = _parties[party];
            var t = _config.Type(p.Kind);
            var bill = (long)t.Price * p.Size;
            return bill + (bill * t.TipPercent * p.Satisfaction / (100L * DinerConfig.MaxSatisfaction));
        }

        // ---- 予約 ----

        /// <summary>席をクリックしたときの作業。座っている組の待ちに応じた作業か、片付けが要る（予約の後で要る）なら片付け。</summary>
        public TaskRequest ForTable(int table)
        {
            if (table < 0 || table >= _tables.Length) { return new TaskRequest(TaskKind.Clear, -1, table); }
            var party = _tableParty[table];
            TaskRequest? own = null;
            if (party >= 0)
            {
                switch (_parties[party].State)
                {
                    case PartyState.WaitingOrder: own = new TaskRequest(TaskKind.TakeOrder, party, table); break;
                    case PartyState.WaitingFood: own = new TaskRequest(TaskKind.Serve, party, table); break;
                    case PartyState.WaitingCheck: own = new TaskRequest(TaskKind.Checkout, party, table); break;
                }
            }

            if (own.HasValue && Check(own.Value) != Refusal.AlreadyReserved) { return own.Value; }
            var clear = new TaskRequest(TaskKind.Clear, -1, table);
            if (Check(clear) == Refusal.None || !own.HasValue) { return clear; }
            return own.Value;
        }

        /// <summary>料理口の枠をクリックしたときの作業（その料理の配膳）。</summary>
        public TaskRequest ForPass(int slot)
        {
            var party = slot >= 0 && slot < _pass.Length ? _pass[slot] : -1;
            return new TaskRequest(TaskKind.Serve, party, party >= 0 ? _parties[party].Table : -1);
        }

        public static TaskRequest Seat(int party, int table) => new(TaskKind.Seat, party, table);

        /// <summary>予約できるか。状態は変えない。</summary>
        public Refusal Check(TaskRequest request)
        {
            if (IsClosed) { return Refusal.Closed; }
            if (_tasks.Count >= _config.TaskCapacity) { return Refusal.QueueFull; }
            return Validate(request, _tasks.Count, ProjectTables(_tasks.Count));
        }

        /// <summary>作業を列の最後に予約する。拒否は状態を変えない。</summary>
        public Reservation Reserve(TaskRequest request)
        {
            var refusal = Check(request);
            if (refusal != Refusal.None) { return new Reservation(refusal, -1); }
            var task = new WaiterTask(NextTaskId++, request);
            _tasks.Add(task);
            _events.Add(new DayEvent(DayEventKind.TaskReserved, request.Party, request.Table, task.Id));
            return new Reservation(Refusal.None, task.Id);
        }

        /// <summary>番号の作業を取り消す。効果を出し始めた作業は取り消せない。後ろの作業が成り立たなくなれば失効させる。</summary>
        public Refusal Cancel(int taskId)
        {
            if (IsClosed) { return Refusal.Closed; }
            var index = _tasks.FindIndex(t => t.Id == taskId);
            if (index < 0) { return Refusal.NoSuchTask; }
            var task = _tasks[index];
            if (task.Started) { return Refusal.TaskLocked; }
            _tasks.RemoveAt(index);
            _events.Add(new DayEvent(DayEventKind.TaskCanceled, task.Party, task.Table, task.Id));
            Revalidate();
            return Refusal.None;
        }

        /// <summary>列の最後の、取り消せる作業の番号（なければ -1）。</summary>
        public int LastCancelableTask()
        {
            for (var i = _tasks.Count - 1; i >= 0; i--)
            {
                if (!_tasks[i].Started) { return _tasks[i].Id; }
            }

            return -1;
        }

        /// <summary>列の前から <paramref name="count"/> 件の作業を終えた後の席の状態（成功したとみなす）。</summary>
        public TableState[] ProjectTables(int count)
        {
            var t = (TableState[])_tables.Clone();
            for (var i = 0; i < count; i++)
            {
                var task = _tasks[i];
                switch (task.Kind)
                {
                    case TaskKind.Seat: t[task.Table] = TableState.Occupied; break;
                    case TaskKind.Checkout: t[task.Table] = TableState.Dirty; break;
                    case TaskKind.Clear: t[task.Table] = TableState.Clean; break;
                }
            }

            return t;
        }

        /// <summary>
        /// 列の <paramref name="position"/> 番目に置くとして成り立つか。前の作業（0〜position−1）との重複と、
        /// 前の作業を終えた後の席の状態 <paramref name="projected"/> で判定する。組の状態は今の状態で見る。
        /// </summary>
        private Refusal Validate(TaskRequest r, int position, TableState[] projected)
        {
            if (r.Table < 0 || r.Table >= _tables.Length)
            {
                return r.Kind == TaskKind.Serve && r.Party < 0 ? Refusal.NothingToDo : Refusal.NoSuchTable;
            }

            if (r.Kind != TaskKind.Clear)
            {
                if (r.Party < 0 || r.Party >= _parties.Count) { return r.Kind == TaskKind.Seat ? Refusal.NoSuchParty : Refusal.NothingToDo; }
                for (var i = 0; i < position; i++)
                {
                    if (_tasks[i].Kind == r.Kind && _tasks[i].Party == r.Party) { return Refusal.AlreadyReserved; }
                }
            }

            var p = r.Party >= 0 && r.Party < _parties.Count ? _parties[r.Party] : null;
            switch (r.Kind)
            {
                case TaskKind.Seat:
                    if (p!.State != PartyState.Queued) { return Refusal.PartyNotQueued; }
                    if (p.Size > Layout.Tables[r.Table].Seats) { return Refusal.TooLarge; }
                    if (projected[r.Table] != TableState.Clean) { return Refusal.TableNotClean; }
                    return Refusal.None;
                case TaskKind.TakeOrder:
                    return p!.State == PartyState.WaitingOrder && p.Table == r.Table ? Refusal.None : Refusal.NotWaitingOrder;
                case TaskKind.Serve:
                    if (p!.State != PartyState.WaitingFood || p.Table != r.Table) { return Refusal.NotWaitingFood; }
                    return p.Dish == DishState.OnPass ? Refusal.None : Refusal.NotReady;
                case TaskKind.Checkout:
                    return p!.State == PartyState.WaitingCheck && p.Table == r.Table ? Refusal.None : Refusal.NotWaitingCheck;
                case TaskKind.Clear:
                    return projected[r.Table] == TableState.Dirty ? Refusal.None : Refusal.NotDirty;
                default:
                    return Refusal.NothingToDo;
            }
        }

        /// <summary>列を前から検査し、成り立たなくなった（効果を出していない）作業を失効させる。</summary>
        private void Revalidate()
        {
            var i = 0;
            while (i < _tasks.Count)
            {
                var task = _tasks[i];
                if (task.Started) { i++; continue; }
                var refusal = Validate(task.Request, i, ProjectTables(i));
                if (refusal == Refusal.None) { i++; continue; }
                _tasks.RemoveAt(i);
                _events.Add(new DayEvent(DayEventKind.TaskExpired, task.Party, task.Table, task.Id, refusal: refusal));
            }
        }

        // ---- Tick ----

        /// <summary>1 Tick 進める。閉店した後は出来事を消すだけ。</summary>
        public void Step()
        {
            _events.Clear();
            if (IsClosed) { return; }
            StepArrivals();
            StepWaiter();
            StepChef();
            StepParties();
            Tick++;
            StepClosing();
        }

        private void StepArrivals()
        {
            while (NextArrival < _arrivals.Count && _arrivals[NextArrival].Tick == Tick)
            {
                var a = _arrivals[NextArrival++];
                if (_queue.Count >= _config.QueueCapacity)
                {
                    TurnedAway++;
                    _events.Add(new DayEvent(DayEventKind.TurnedAway, value: (int)a.Kind));
                    continue;
                }

                var party = new Party(_parties.Count, a);
                _parties.Add(party);
                _queue.Add(party.Id);
                _events.Add(new DayEvent(DayEventKind.Arrived, party.Id));
            }
        }

        private void StepWaiter()
        {
            if (BusyTicks > 0)
            {
                BusyTicks--;
                return;
            }

            var target = -1;
            if (_tasks.Count > 0) { target = StepNode(_tasks[0]); }

            // 目的地へ向かう経路にする。辺の途中なら次の節点までは今の向きのまま進み、節点の上なら今の節点から引き直す。
            if (target >= 0 && (_path.Count == 0 ? WaiterNode != target : _path[_path.Count - 1] != target))
            {
                var keep = _path.Count > 0 && WaiterPosition != Layout.Nodes[WaiterNode] ? _path[0] : -1;
                _path.Clear();
                var from = WaiterNode;
                if (keep >= 0)
                {
                    _path.Add(keep);
                    from = keep;
                }

                _path.AddRange(Layout.Route(from, target));
            }
            else if (target < 0 && _path.Count > 0)
            {
                // 作業が無くなった（取り消し・客の退店）：辺の途中なら次の節点で止まり、節点の上ならその場で止まる。
                var keep = _path[0];
                _path.Clear();
                if (WaiterPosition != Layout.Nodes[WaiterNode]) { _path.Add(keep); }
            }

            var budget = _config.WaiterSpeed;
            while (budget > 0 && _path.Count > 0)
            {
                var goal = Layout.Nodes[_path[0]];
                var d = DinerLayout.Manhattan(WaiterPosition, goal);
                if (d <= budget)
                {
                    WaiterPosition = goal;
                    WaiterNode = _path[0];
                    _path.RemoveAt(0);
                    budget -= d;
                }
                else
                {
                    var dx = Math.Sign(goal.X - WaiterPosition.X) * budget;
                    var dy = Math.Sign(goal.Y - WaiterPosition.Y) * budget;
                    WaiterPosition = new Vec2i(WaiterPosition.X + dx, WaiterPosition.Y + dy);
                    budget = 0;
                }
            }

            if (target >= 0 && _path.Count == 0 && WaiterNode == target) { Perform(_tasks[0]); }
        }

        private int StepNode(WaiterTask task)
        {
            var tableNode = task.Table >= 0 && task.Table < _tables.Length ? Layout.Tables[task.Table].Node : DinerLayout.HostNode;
            switch (task.Kind)
            {
                case TaskKind.Seat: return task.Step == 0 ? DinerLayout.HostNode : tableNode;
                case TaskKind.Serve: return task.Step == 0 ? DinerLayout.PassNode : tableNode;
                case TaskKind.Clear: return task.Step == 0 ? tableNode : DinerLayout.ReturnNode;
                default: return tableNode;
            }
        }

        /// <summary>着いた段の効果を出す。前提が崩れていれば作業は失効する（列の整合で起きないはずの場合も含めて確かめる）。</summary>
        private void Perform(WaiterTask task)
        {
            var refusal = Refusal.None;
            Party? p = task.Party >= 0 ? _parties[task.Party] : null;
            switch (task.Kind)
            {
                case TaskKind.Seat when task.Step == 0:
                    if (p!.State != PartyState.Queued) { refusal = Refusal.PartyNotQueued; break; }
                    if (_tables[task.Table] != TableState.Clean) { refusal = Refusal.TableNotClean; break; }
                    _queue.Remove(p.Id);
                    p.State = PartyState.Escorted;
                    p.WaitedTicks = 0;
                    _events.Add(new DayEvent(DayEventKind.Escorted, p.Id, task.Table, task.Id));
                    break;
                case TaskKind.Seat:
                    if (_tables[task.Table] != TableState.Clean) { throw new InvalidOperationException($"案内中の組 {p!.Id} の席 {task.Table} が空いていません。"); }
                    _tables[task.Table] = TableState.Occupied;
                    _tableParty[task.Table] = p!.Id;
                    p.Table = task.Table;
                    p.State = PartyState.Browsing;
                    p.TimerTicks = _config.Type(p.Kind).BrowseTicks;
                    _events.Add(new DayEvent(DayEventKind.Seated, p.Id, task.Table, task.Id));
                    break;
                case TaskKind.TakeOrder:
                    if (p!.State != PartyState.WaitingOrder || p.Table != task.Table) { refusal = Refusal.NotWaitingOrder; break; }
                    p.State = PartyState.WaitingFood;
                    p.WaitedTicks = 0;
                    p.Dish = DishState.Ticketed;
                    _tickets.Add(p.Id);
                    _events.Add(new DayEvent(DayEventKind.Ordered, p.Id, task.Table, task.Id));
                    break;
                case TaskKind.Serve when task.Step == 0:
                    if (p!.State != PartyState.WaitingFood || p.Table != task.Table) { refusal = Refusal.NotWaitingFood; break; }
                    if (p.Dish != DishState.OnPass) { refusal = Refusal.NotReady; break; }
                    if (Hand != HandKind.None) { throw new InvalidOperationException("手が塞がったまま料理を受け取ろうとしました。"); }
                    _pass[Array.IndexOf(_pass, p.Id)] = -1;
                    p.Dish = DishState.Carried;
                    Hand = HandKind.Dish;
                    HandParty = p.Id;
                    _events.Add(new DayEvent(DayEventKind.PickedUp, p.Id, task.Table, task.Id));
                    break;
                case TaskKind.Serve:
                    if (p!.State != PartyState.WaitingFood || p.Dish != DishState.Carried || HandParty != p.Id) { refusal = Refusal.NotWaitingFood; break; }
                    Hand = HandKind.None;
                    HandParty = -1;
                    p.Dish = DishState.Served;
                    p.State = PartyState.Eating;
                    p.WaitedTicks = 0;
                    p.TimerTicks = _config.Type(p.Kind).EatTicks;
                    _events.Add(new DayEvent(DayEventKind.Served, p.Id, task.Table, task.Id));
                    break;
                case TaskKind.Checkout:
                    if (p!.State != PartyState.WaitingCheck || p.Table != task.Table) { refusal = Refusal.NotWaitingCheck; break; }
                    var pay = PaymentOf(p.Id);
                    p.Payment = pay;
                    Sales += pay;
                    p.State = PartyState.Paid;
                    p.WaitedTicks = 0;
                    _tables[task.Table] = TableState.Dirty;
                    _tableParty[task.Table] = -1;
                    _events.Add(new DayEvent(DayEventKind.Paid, p.Id, task.Table, task.Id, pay));
                    break;
                case TaskKind.Clear when task.Step == 0:
                    if (_tables[task.Table] != TableState.Dirty) { refusal = Refusal.NotDirty; break; }
                    if (Hand != HandKind.None) { throw new InvalidOperationException("手が塞がったまま片付けようとしました。"); }
                    _tables[task.Table] = TableState.Clean;
                    Hand = HandKind.Dishes;
                    HandTable = task.Table;
                    _events.Add(new DayEvent(DayEventKind.Cleared, table: task.Table, task: task.Id));
                    break;
                case TaskKind.Clear:
                    Hand = HandKind.None;
                    HandTable = -1;
                    _events.Add(new DayEvent(DayEventKind.Returned, table: task.Table, task: task.Id));
                    break;
            }

            _tasks.RemoveAt(0);
            if (refusal != Refusal.None)
            {
                _events.Add(new DayEvent(DayEventKind.TaskExpired, task.Party, task.Table, task.Id, refusal: refusal));
                Revalidate();
                return;
            }

            task.Step++;
            BusyTicks = _config.ActionTicks;
            if (task.Step < task.StepCount)
            {
                _tasks.Insert(0, task);
                return;
            }

            _events.Add(new DayEvent(DayEventKind.TaskDone, task.Party, task.Table, task.Id));
        }

        private void StepChef()
        {
            if (Cooking >= 0)
            {
                if (CookLeft > 0) { CookLeft--; }
                if (CookLeft == 0)
                {
                    var slot = Array.IndexOf(_pass, -1);
                    if (slot >= 0)
                    {
                        _pass[slot] = Cooking;
                        _parties[Cooking].Dish = DishState.OnPass;
                        _events.Add(new DayEvent(DayEventKind.Cooked, Cooking, _parties[Cooking].Table, value: slot));
                        Cooking = -1;
                    }
                }
            }

            if (Cooking < 0 && _tickets.Count > 0)
            {
                Cooking = _tickets[0];
                _tickets.RemoveAt(0);
                _parties[Cooking].Dish = DishState.Cooking;
                CookLeft = _config.Type(_parties[Cooking].Kind).CookTicks;
            }
        }

        private void StepParties()
        {
            // 退店で並びが変わらないよう、番号の順に全ての組を 1 度ずつ見る。
            for (var i = 0; i < _parties.Count; i++)
            {
                var p = _parties[i];
                var type = _config.Type(p.Kind);
                switch (p.State)
                {
                    case PartyState.Browsing:
                        if (--p.TimerTicks <= 0)
                        {
                            p.State = PartyState.WaitingOrder;
                            p.WaitedTicks = 0;
                            _events.Add(new DayEvent(DayEventKind.ReadyToOrder, p.Id, p.Table));
                        }

                        break;
                    case PartyState.Eating:
                        if (--p.TimerTicks <= 0)
                        {
                            p.State = PartyState.WaitingCheck;
                            p.WaitedTicks = 0;
                            _events.Add(new DayEvent(DayEventKind.ReadyToPay, p.Id, p.Table));
                        }

                        break;
                    default:
                        if (!p.IsWaiting) { break; }
                        p.WaitedTicks++;
                        var over = p.WaitedTicks - type.GraceTicks;
                        if (over > 0 && (over - 1) % type.DrainIntervalTicks == 0)
                        {
                            p.Satisfaction--;
                            _events.Add(new DayEvent(DayEventKind.SatisfactionDropped, p.Id, p.Table, value: p.Satisfaction));
                            if (p.Satisfaction <= 0) { Leave(p, PartyState.Angry); }
                        }

                        break;
                }
            }
        }

        /// <summary>
        /// 組を払わずに帰らせ、組に結び付いた物を同じ Tick に全て消す（未精算の消去）：
        /// 行列の位置、注文票・作っている料理・料理口の料理・手の料理、予約の列でその組を指す作業。席は片付けが要る状態にする。
        /// </summary>
        private void Leave(Party p, PartyState state)
        {
            _queue.Remove(p.Id);
            if (p.Table >= 0 && _tableParty[p.Table] == p.Id)
            {
                _tables[p.Table] = TableState.Dirty;
                _tableParty[p.Table] = -1;
            }

            _tickets.Remove(p.Id);
            if (Cooking == p.Id)
            {
                Cooking = -1;
                CookLeft = 0;
            }

            var slot = Array.IndexOf(_pass, p.Id);
            if (slot >= 0) { _pass[slot] = -1; }
            if (Hand == HandKind.Dish && HandParty == p.Id)
            {
                Hand = HandKind.None;
                HandParty = -1;
            }

            if (p.Dish != DishState.None && p.Dish != DishState.Served) { p.Dish = DishState.Discarded; }
            p.State = state;
            p.WaitedTicks = 0;
            p.TimerTicks = 0;
            for (var i = 0; i < _tasks.Count;)
            {
                var task = _tasks[i];
                if (task.Party != p.Id)
                {
                    i++;
                    continue;
                }

                _tasks.RemoveAt(i);
                _events.Add(new DayEvent(DayEventKind.TaskExpired, task.Party, task.Table, task.Id, refusal: Refusal.PartyLeft));
            }

            _events.Add(new DayEvent(state == PartyState.Angry ? DayEventKind.LeftAngry : DayEventKind.LeftAtClose, p.Id, p.Table));
            Revalidate();
        }

        private void StepClosing()
        {
            if (Tick < _config.OpenTicks) { return; }
            if (Tick >= CloseLimitTicks)
            {
                foreach (var p in _parties)
                {
                    if (p.IsInside) { Leave(p, PartyState.ClosedOut); }
                }
            }

            if (InsideCount > 0) { return; }
            IsClosed = true;
            foreach (var task in _tasks) { _events.Add(new DayEvent(DayEventKind.TaskExpired, task.Party, task.Table, task.Id, refusal: Refusal.Closed)); }
            _tasks.Clear();
            _path.Clear();
            BusyTicks = 0;
            Hand = HandKind.None;
            HandParty = -1;
            HandTable = -1;
            _events.Add(new DayEvent(DayEventKind.DayClosed, value: Sales));
        }

        private int Count(PartyState state)
        {
            var n = 0;
            foreach (var p in _parties) { if (p.State == state) { n++; } }
            return n;
        }

        /// <summary>
        /// 以後の動きを決める状態のハッシュ。シードと、規則・店の配置・来店予定の指紋も混ぜる。
        /// 出来事の列（<see cref="Events"/>：音と表示の元）は以後の動きを決めないので含めない。観測できる出来事の一致は別に確かめる。
        /// </summary>
        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Seed);
            h.Mix(Tick);
            h.Mix(IsClosed);
            h.Mix(Sales);
            h.Mix(NextArrival);
            h.Mix(TurnedAway);
            h.Mix(_rulesPrint);
            h.Mix(_layoutPrint);
            h.Mix(_arrivalsPrint);
            h.Mix(_parties.Count);
            foreach (var p in _parties)
            {
                h.Mix((int)p.Kind);
                h.Mix(p.Size);
                h.Mix(p.ArrivedTick);
                h.Mix((int)p.State);
                h.Mix(p.Satisfaction);
                h.Mix(p.WaitedTicks);
                h.Mix(p.TimerTicks);
                h.Mix(p.Table);
                h.Mix((int)p.Dish);
                h.Mix(p.Payment);
            }

            h.Mix(_queue.Count);
            foreach (var q in _queue) { h.Mix(q); }
            for (var i = 0; i < _tables.Length; i++)
            {
                h.Mix((int)_tables[i]);
                h.Mix(_tableParty[i]);
            }

            h.Mix(_tickets.Count);
            foreach (var t in _tickets) { h.Mix(t); }
            h.Mix(Cooking);
            h.Mix(CookLeft);
            foreach (var s in _pass) { h.Mix(s); }
            h.Mix(WaiterPosition.X);
            h.Mix(WaiterPosition.Y);
            h.Mix(WaiterNode);
            h.Mix(_path.Count);
            foreach (var n in _path) { h.Mix(n); }
            h.Mix(BusyTicks);
            h.Mix((int)Hand);
            h.Mix(HandParty);
            h.Mix(HandTable);
            h.Mix(NextTaskId);
            h.Mix(_tasks.Count);
            foreach (var t in _tasks)
            {
                h.Mix(t.Id);
                h.Mix((int)t.Kind);
                h.Mix(t.Party);
                h.Mix(t.Table);
                h.Mix(t.Step);
            }

            return h.Value;
        }
    }
}
