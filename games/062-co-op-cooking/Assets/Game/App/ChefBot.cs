using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役どうしの作業予定表。注文の担当と台（組み立ての作業台・まな板・コンロ）の予約を持つ（059）。
    /// 注文の担当はここだけを正とし、操縦役は毎 Tick ここから自分の担当を読む（1 人 1 注文・1 注文 1 人）。
    /// 予約は操縦役どうしの約束で、人は見ない。台の中身が予定と違えば操縦役が予約を見直す。
    /// 次に入るマスも書いておき、番号の大きい操縦役が譲る（すれ違えずに往復し続けないように）。
    /// </summary>
    public sealed class Brigade
    {
        private readonly Dictionary<int, int> _stations = new();
        private readonly Dictionary<int, int> _orders = new();
        private readonly Vec?[] _next = new Vec?[2];

        /// <summary>台の持ち主（いなければ -1）。</summary>
        public int StationOwner(int station) => _stations.TryGetValue(station, out var c) ? c : -1;

        public int OrderOwner(int order) => _orders.TryGetValue(order, out var c) ? c : -1;

        /// <summary>人物が担当している注文（なければ -1）。</summary>
        public int OrderOf(int chef)
        {
            foreach (var kv in _orders)
            {
                if (kv.Value == chef) { return kv.Key; }
            }

            return -1;
        }

        public IReadOnlyDictionary<int, int> Stations => _stations;

        public IReadOnlyDictionary<int, int> Orders => _orders;

        /// <summary>操縦役が次に入る予定のマス（なければ null）。</summary>
        public Vec? NextCell(int chef) => _next[chef];

        internal void SetNext(int chef, Vec? cell) => _next[chef] = cell;

        public bool TryReserveStation(int station, int chef)
        {
            var owner = StationOwner(station);
            if (owner >= 0 && owner != chef) { return false; }
            _stations[station] = chef;
            return true;
        }

        internal void ReleaseStation(int station, int chef)
        {
            if (station >= 0 && StationOwner(station) == chef) { _stations.Remove(station); }
        }

        /// <summary>注文の担当を取る。前の担当は手放す（1 人 1 注文）。</summary>
        public bool TryTakeOrder(int order, int chef)
        {
            var owner = OrderOwner(order);
            if (owner >= 0 && owner != chef) { return false; }
            ReleaseOrderOf(chef);
            _orders[order] = chef;
            return true;
        }

        internal void ReleaseOrderOf(int chef)
        {
            var mine = OrderOf(chef);
            if (mine >= 0) { _orders.Remove(mine); }
        }

        /// <summary>終わった（提供・期限切れ・未提供の）注文の担当を消す。</summary>
        public void Prune(Shift s)
        {
            List<int>? done = null;
            foreach (var kv in _orders)
            {
                if (s.History[kv.Key].Outcome != OrderOutcome.Pending) { (done ??= new List<int>()).Add(kv.Key); }
            }

            if (done == null) { return; }
            foreach (var id in done) { _orders.Remove(id); }
        }

        /// <summary>
        /// <paramref name="chef"/> が出した皿が注文 <paramref name="served"/> に当たった（同じレシピの最も古い注文）。
        /// それが別の人の担当なら、<paramref name="chef"/> の担当（まだ待っているとき）をその人へ渡す。同じレシピなので相手の作りかけの皿がそのまま合う。
        /// </summary>
        public void Transfer(Shift s, int served, int chef)
        {
            var owner = OrderOwner(served);
            _orders.Remove(served);
            var mine = OrderOf(chef);
            if (mine < 0) { return; }
            _orders.Remove(mine);
            if (owner >= 0 && owner != chef && s.History[mine].Outcome == OrderOutcome.Pending)
            {
                ReleaseOrderOf(owner);
                _orders[mine] = owner;
            }
        }

        /// <summary>予定表の不変条件（1 注文 1 人・1 人 1 注文・待っている注文だけ）を調べ、破れていれば理由を返す。</summary>
        public string? Violation(Shift s)
        {
            var seen = new HashSet<int>();
            foreach (var kv in _orders)
            {
                if (!seen.Add(kv.Value)) { return $"人物 {kv.Value} が複数の注文を担当"; }
                if (s.History[kv.Key].Outcome != OrderOutcome.Pending) { return $"終わった注文 {kv.Key} の担当が残っている"; }
            }

            return null;
        }

        public void Clear()
        {
            _stations.Clear();
            _orders.Clear();
            _next[0] = null;
            _next[1] = null;
        }
    }

    /// <summary>操縦役のしようとしていること（表示とテスト用）。</summary>
    public enum BotTask
    {
        Idle,
        TakeFood,
        TakePlate,
        PlacePlate,
        AddToPlate,
        ScoopToPlate,
        ToBoard,
        Chop,
        TakeChopped,
        ToStove,
        TakeCooked,
        TakePlateToServe,
        Serve,
        Trash,
        Clear,
    }

    /// <summary>押した操作の結果の照合。</summary>
    public enum PressOutcome
    {
        /// <summary>期待した出来事（種類・台・物）が起きた。</summary>
        Matched,

        /// <summary>別の結果になった（人が台の中身を変えたなど）。</summary>
        Changed,

        /// <summary>Core に拒否された。</summary>
        Refused,

        /// <summary>結果を確かめられなかった（押した次の Tick が来なかった）。</summary>
        Missing,
    }

    /// <summary>
    /// 料理の操縦役。注文を 1 つ担当し、組み立ての作業台に皿を置いて、工程 DAG をたどって部品を作り、皿に集めて出す。
    /// 毎 Tick、手・自分が置いた物・皿の状態から次の行動を決め直す（途中で人に動かされても続けられる）。
    /// 押した操作は期待する出来事（種類・台・物）を持っておき、次の Tick の出来事と照合して Matched・Changed・Refused・Missing に分ける。
    /// 人と遊ぶときは Changed・Refused が起きるのは自然で、そのたびに決め直す。
    /// 台から取るのは自分が置いた物だけ（人の置いた物・作りかけの皿には触らない）。予約した台に人の物があれば別の台へ移る。
    /// 作業が進まない時間が続いたら、担当と予約を手放して計画し直す。CPU の相方・撮影・テストで共用する。
    /// </summary>
    public sealed class ChefBot
    {
        /// <summary>歩こうとして動けない Tick がこれだけ続いたら横へよける。</summary>
        public const int StuckTicks = 40;

        public const int DodgeTicks = 14;

        /// <summary>操作が 1 つも期待どおりに進まない Tick がこれだけ続いたら計画し直す。</summary>
        public const int ReplanTicks = 480;

        /// <summary>注文を選ぶときの、工程の Tick に足す歩きと盛り付けの見積もり。</summary>
        public const int OverheadTicks = 480;

        private readonly Brigade _brigade;
        private readonly List<string> _failures = new();
        private readonly HashSet<int> _mine = new();
        private readonly int[] _outcomes = new int[4];
        private int _assembly = -1;
        private int _board = -1;
        private int _stove = -1;
        private Pending? _pending;
        private int _progressTick;
        private int _lastX = int.MinValue;
        private int _lastY = int.MinValue;
        private int _still;
        private int _dodge;
        private int _dodgeDx;
        private int _dodgeDy;

        public ChefBot(int chef, Brigade? brigade = null)
        {
            if (chef is < 0 or > 1) { throw new ArgumentOutOfRangeException(nameof(chef)); }
            Chef = chef;
            _brigade = brigade ?? new Brigade();
        }

        public int Chef { get; }

        public Brigade Brigade => _brigade;

        /// <summary>担当している注文の番号（予定表から読む。なければ -1）。</summary>
        public int Order => _brigade.OrderOf(Chef);

        public int Assembly => _assembly;

        public BotTask Task { get; private set; }

        /// <summary>今向かっている台（なければ -1）。</summary>
        public int Target { get; private set; } = -1;

        /// <summary>期待どおりにならなかった押下の記録（Tick・操作・結果・理由）。</summary>
        public IReadOnlyList<string> Failures => _failures;

        /// <summary>押した操作の数。</summary>
        public int Presses { get; private set; }

        /// <summary>計画をやり直した回数。</summary>
        public int Replans { get; private set; }

        /// <summary>照合の結果ごとの数。</summary>
        public int Count(PressOutcome outcome) => _outcomes[(int)outcome];

        /// <summary>自分が置いた物のある台（人の物と区別する）。</summary>
        public IReadOnlyCollection<int> Mine => _mine;

        /// <summary>試合が変わったら判断の状態を捨てる（023）。</summary>
        public void Reset()
        {
            Release();
            _failures.Clear();
            _mine.Clear();
            Array.Clear(_outcomes, 0, _outcomes.Length);
            _pending = null;
            _progressTick = 0;
            _still = 0;
            _dodge = 0;
            _lastX = int.MinValue;
            _lastY = int.MinValue;
            Presses = 0;
            Replans = 0;
            Task = BotTask.Idle;
            Target = -1;
        }

        /// <summary>次の Tick の入力。<see cref="Shift.Step"/> の前に毎 Tick 呼ぶ（終わった後も 1 度呼ぶと最後の押下を照合する）。</summary>
        public ChefInput Next(Shift s)
        {
            CheckPress(s);
            if (s.IsOver)
            {
                Task = BotTask.Idle;
                Target = -1;
                _brigade.SetNext(Chef, null);
                return ChefInput.None;
            }

            Refresh(s);
            var (task, station) = Decide(s);
            Task = task;
            Target = station;
            if (station < 0)
            {
                _brigade.SetNext(Chef, null);
                return Unstick(s, ChefInput.None);
            }

            // 番号の大きい操縦役は、番号の小さい操縦役が次に入るマスを避ける
            var yieldTo = Chef > 0 ? _brigade.NextCell(0) : null;
            var move = Steering.Toward(s, Chef, station, out var facing, yieldTo);
            if (!facing)
            {
                _brigade.SetNext(Chef, Steering.NextCell(s, Chef, station, yieldTo));
                return Unstick(s, move);
            }

            _brigade.SetNext(Chef, null);
            _still = 0;
            if (task == BotTask.Idle) { return ChefInput.None; }
            if (task == BotTask.Chop)
            {
                if (s.Chefs[Chef].Work == WorkState.Working) { _progressTick = s.Tick; }
                return new ChefInput(0, 0, false, true);
            }

            if (s.CheckGrab(Chef) != Refusal.None)
            {
                // 押しても効かない（人に台を使われたなど）。待つ間に計画のやり直しの時計が進む
                return ChefInput.None;
            }

            _pending = Expect(s, task, station);
            Presses++;
            return new ChefInput(0, 0, true, false);
        }

        // ---- 押した操作の照合 ----

        private readonly struct Pending
        {
            public Pending(int tick, BotTask task, int station, ShiftEventKind kind, long value)
            {
                Tick = tick;
                Task = task;
                Station = station;
                Kind = kind;
                Value = value;
            }

            public int Tick { get; }

            public BotTask Task { get; }

            public int Station { get; }

            public ShiftEventKind Kind { get; }

            /// <summary>期待する物（食材の節点、皿なら -1、提供なら照合しない）。</summary>
            public long Value { get; }
        }

        /// <summary>今の状態から、押したときに起きるはずの出来事を決める。</summary>
        private static Pending Expect(Shift s, int chef, BotTask task, int station)
        {
            var hand = s.Chefs[chef].Hand;
            var item = s.Stations[station].Item;
            var spot = s.Stations[station].Spot;
            switch (task)
            {
                case BotTask.TakeFood:
                    return hand.IsPlate
                        ? new Pending(s.Tick, task, station, ShiftEventKind.Plated, spot.CrateNode)
                        : new Pending(s.Tick, task, station, ShiftEventKind.Took, spot.CrateNode);
                case BotTask.TakePlate:
                case BotTask.TakePlateToServe:
                    return new Pending(s.Tick, task, station, ShiftEventKind.Took, -1);
                case BotTask.PlacePlate:
                    return new Pending(s.Tick, task, station, ShiftEventKind.Placed, -1);
                case BotTask.AddToPlate:
                    return new Pending(s.Tick, task, station, item.IsPlate ? ShiftEventKind.Plated : ShiftEventKind.Placed, hand.Node);
                case BotTask.ScoopToPlate:
                    return new Pending(s.Tick, task, station, ShiftEventKind.Plated, item.Node);
                case BotTask.ToBoard:
                case BotTask.ToStove:
                    return new Pending(s.Tick, task, station, ShiftEventKind.Placed, hand.Node);
                case BotTask.TakeChopped:
                case BotTask.TakeCooked:
                case BotTask.Clear:
                    return new Pending(s.Tick, task, station, ShiftEventKind.Took, item.IsFood ? item.Node : -1);
                case BotTask.Serve:
                    return new Pending(s.Tick, task, station, ShiftEventKind.Served, 0);
                case BotTask.Trash:
                    return new Pending(s.Tick, task, station, ShiftEventKind.Trashed, hand.IsFood ? hand.Node : -1);
                default:
                    throw new InvalidOperationException($"押さない操作 {task}");
            }
        }

        private Pending Expect(Shift s, BotTask task, int station) => Expect(s, Chef, task, station);

        private void CheckPress(Shift s)
        {
            if (_pending == null) { return; }
            var p = _pending.Value;
            _pending = null;
            if (s.Tick != p.Tick + 1)
            {
                Record(s, p, PressOutcome.Missing, $"押した次の Tick に照合できない（Tick {s.Tick}）");
                return;
            }

            foreach (var e in s.Events)
            {
                if (e.Chef != Chef) { continue; }
                switch (e.Kind)
                {
                    case ShiftEventKind.Refused:
                        Record(s, p, PressOutcome.Refused, e.Refusal.ToString());
                        return;
                    case ShiftEventKind.Served:
                        // 出した皿は同じレシピの最も古い注文に当たる。相手の担当に当たったら、自分の担当を相手へ渡す
                        _brigade.Transfer(s, e.Order, Chef);
                        Record(s, p, e.Kind == p.Kind && e.Station == p.Station ? PressOutcome.Matched : PressOutcome.Changed, "");
                        return;
                    case ShiftEventKind.Took:
                    case ShiftEventKind.Placed:
                    case ShiftEventKind.Plated:
                    case ShiftEventKind.Trashed:
                        Remember(s, e.Station);
                        var matched = e.Kind == p.Kind && e.Station == p.Station && e.Value == p.Value;
                        Record(s, p, matched ? PressOutcome.Matched : PressOutcome.Changed, matched ? "" : $"{e.Kind}（台 {e.Station}・物 {e.Value}）");
                        return;
                    default:
                        break;
                }
            }

            Record(s, p, PressOutcome.Missing, "出来事がない");
        }

        private void Record(Shift s, Pending p, PressOutcome outcome, string why)
        {
            _outcomes[(int)outcome]++;
            if (outcome == PressOutcome.Matched)
            {
                _progressTick = s.Tick;
                return;
            }

            _failures.Add($"Tick {p.Tick}：{p.Task}（台 {p.Station}）が {outcome}{(why.Length > 0 ? "：" + why : "")}");
        }

        /// <summary>自分の操作の後、台に物が残っていれば自分の物として覚え、空なら忘れる。</summary>
        private void Remember(Shift s, int station)
        {
            if (station < 0) { return; }
            var k = s.Stations[station].Kind;
            if (k is not (StationKind.Counter or StationKind.Board or StationKind.Stove)) { return; }
            if (s.Stations[station].Item.IsEmpty) { _mine.Remove(station); }
            else { _mine.Add(station); }
        }

        // ---- 予約 ----

        private void Release()
        {
            _brigade.ReleaseOrderOf(Chef);
            _brigade.ReleaseStation(_assembly, Chef);
            _brigade.ReleaseStation(_board, Chef);
            _brigade.ReleaseStation(_stove, Chef);
            _brigade.SetNext(Chef, null);
            _assembly = -1;
            _board = -1;
            _stove = -1;
        }

        private bool IsMine(Shift s, int station) => station >= 0 && _mine.Contains(station) && !s.Stations[station].Item.IsEmpty;

        /// <summary>担当と台を今の状態に合わせる。</summary>
        private void Refresh(Shift s)
        {
            // 自分の物があった台が空になっていたら（人が取った）忘れる
            _mine.RemoveWhere(st => s.Stations[st].Item.IsEmpty);
            _brigade.Prune(s);

            // 作業が進まない時間が続いたら（台の前を人に塞がれたなど）、担当と組み立ての台を手放して計画し直す。
            // 組み立ての台に置いた皿は自分の物として覚えたまま残し、別の空いた作業台で作り直す
            if (Order < 0 && s.Chefs[Chef].Hand.IsEmpty) { _progressTick = s.Tick; }
            if (s.Tick - _progressTick > ReplanTicks)
            {
                Replans++;
                _progressTick = s.Tick;
                _brigade.ReleaseOrderOf(Chef);
                _brigade.ReleaseStation(_assembly, Chef);
                _assembly = -1;
            }

            if (Order < 0) { PickOrder(s); }

            // 予約した台に人の物があれば、その台は使わない（触らずに別の台へ）
            if (_assembly >= 0 && !s.Stations[_assembly].Item.IsEmpty && !IsMine(s, _assembly))
            {
                _brigade.ReleaseStation(_assembly, Chef);
                _assembly = -1;
            }

            if (_assembly < 0 || !_brigade.TryReserveStation(_assembly, Chef)) { _assembly = Reserve(s, StationKind.Counter); }

            // まな板・コンロは自分の物を置いている間だけ持つ
            if (_board >= 0 && !IsMine(s, _board))
            {
                _brigade.ReleaseStation(_board, Chef);
                _board = -1;
            }

            if (_stove >= 0 && !IsMine(s, _stove))
            {
                _brigade.ReleaseStation(_stove, Chef);
                _stove = -1;
            }
        }

        /// <summary>
        /// 注文を選ぶ。手や皿の中身が合う注文を先に。なければ、期限までに間に合いそうな注文のうち余裕の小さいもの、
        /// どれも間に合わなければ最も古いもの（P3-1）。
        /// </summary>
        private void PickOrder(Shift s)
        {
            var plate = CurrentPlate(s);
            var pending = s.PendingOrders();
            if (plate.Count > 0)
            {
                foreach (var o in pending)
                {
                    if (plate.IsSubsetOf(s.Book.RecipeParts(o.Recipe)) && _brigade.TryTakeOrder(o.Id, Chef)) { return; }
                }
            }

            OrderRecord? best = null;
            var bestSlack = long.MaxValue;
            foreach (var o in pending)
            {
                if (_brigade.OrderOwner(o.Id) >= 0) { continue; }
                var slack = (long)o.DeadlineTick - s.Tick - Estimate(s, o.Recipe);
                if (slack >= 0 && slack < bestSlack)
                {
                    bestSlack = slack;
                    best = o;
                }
            }

            if (best == null)
            {
                foreach (var o in pending)
                {
                    if (_brigade.OrderOwner(o.Id) < 0)
                    {
                        best = o;
                        break;
                    }
                }
            }

            if (best != null) { _brigade.TryTakeOrder(best.Id, Chef); }
        }

        /// <summary>レシピを 1 人で作る見積もり（Tick）：工程の Tick の合計と歩き・盛り付け。</summary>
        public static int Estimate(Shift s, int recipe)
        {
            var parts = s.Book.RecipeParts(recipe);
            var n = OverheadTicks;
            for (var i = 0; i < parts.Count; i++) { n += ChainLength(s, parts[i]); }
            return n;
        }

        /// <summary>空いた台を近い順に予約する。</summary>
        private int Reserve(Shift s, StationKind kind)
        {
            var from = s.CellOf(Chef);
            var best = -1;
            var bestD = int.MaxValue;
            foreach (var st in s.Stations)
            {
                if (st.Kind != kind || _brigade.StationOwner(st.Index) >= 0 || !st.Item.IsEmpty) { continue; }
                var d = Steering.Distance(s.Layout, from, st.Index);
                if (d < bestD)
                {
                    bestD = d;
                    best = st.Index;
                }
            }

            if (best >= 0) { _brigade.TryReserveStation(best, Chef); }
            return best;
        }

        // ---- 判断 ----

        private PlateItems CurrentPlate(Shift s)
        {
            var hand = s.Chefs[Chef].Hand;
            if (hand.IsPlate) { return hand.Plate; }
            if (IsMine(s, _assembly) && s.Stations[_assembly].Item.IsPlate) { return s.Stations[_assembly].Item.Plate; }
            return PlateItems.Empty;
        }

        /// <summary>注文の部品のうち、皿にもなく作りかけ（手・自分の置いた物）からも届かないもの。</summary>
        private PlateItems Missing(Shift s, PlateItems need, out PlateItems onPlate)
        {
            onPlate = CurrentPlate(s);
            var rest = need.Without(onPlate);
            foreach (var item in WorkInProgress(s))
            {
                for (var i = 0; i < rest.Count; i++)
                {
                    if (s.Book.Leads(item.Node, rest[i]))
                    {
                        rest = rest.Without(PlateItems.Empty.With(rest[i]));
                        break;
                    }
                }
            }

            return rest;
        }

        private IEnumerable<Held> WorkInProgress(Shift s)
        {
            var hand = s.Chefs[Chef].Hand;
            if (hand.IsFood) { yield return hand; }
            foreach (var st in new[] { _assembly, _board, _stove })
            {
                if (IsMine(s, st) && s.Stations[st].Item.IsFood) { yield return s.Stations[st].Item; }
            }
        }

        /// <summary>食材が、今の注文でまだ皿にない部品へ届くか。</summary>
        private static bool Useful(Shift s, int node, PlateItems need, PlateItems onPlate)
        {
            if (s.Book.IsWaste(node)) { return false; }
            var rest = need.Without(onPlate);
            for (var i = 0; i < rest.Count; i++)
            {
                if (s.Book.Leads(node, rest[i])) { return true; }
            }

            return false;
        }

        private (BotTask Task, int Station) Decide(Shift s)
        {
            var hand = s.Chefs[Chef].Hand;
            var order = Order;
            var need = order >= 0 ? s.Book.RecipeParts(s.History[order].Recipe) : PlateItems.Empty;
            var missing = Missing(s, need, out var onPlate);
            var mineAssembly = IsMine(s, _assembly);
            var assemblyItem = _assembly >= 0 ? s.Stations[_assembly].Item : Held.Nothing;
            var trash = Nearest(s, StationKind.Trash);

            if (hand.IsFood)
            {
                var node = hand.Node;

                // 手の物は自分で取った物。担当の注文に要らなければ捨てる（担当がまだ決まらないときは持って待つ）
                if (!Useful(s, node, need, onPlate)) { return order >= 0 || s.Book.IsWaste(node) ? (BotTask.Trash, trash) : (BotTask.Idle, -1); }
                if (s.Book.IsPart(node) && need.Without(onPlate).Contains(node))
                {
                    if (_assembly >= 0 && (assemblyItem.IsEmpty || (mineAssembly && assemblyItem.IsPlate))) { return (BotTask.AddToPlate, _assembly); }

                    // 置ける作業台がない（全て埋まっている）。空くのを待つ
                    return (BotTask.Idle, -1);
                }

                var next = s.Book.Next(node)!.Value;
                if (next.Station == StationKind.Board)
                {
                    if (_board < 0) { _board = Reserve(s, StationKind.Board); }
                    return _board >= 0 ? (BotTask.ToBoard, _board) : (BotTask.Idle, -1);
                }

                if (_stove < 0) { _stove = Reserve(s, StationKind.Stove); }
                return _stove >= 0 ? (BotTask.ToStove, _stove) : (BotTask.Idle, -1);
            }

            if (hand.IsPlate)
            {
                if (order >= 0 && s.Book.Match(hand.Plate) == s.History[order].Recipe) { return (BotTask.Serve, Nearest(s, StationKind.Serve)); }
                if (order >= 0 && !hand.Plate.IsSubsetOf(need) && hand.Plate.Count > 0) { return (BotTask.Trash, trash); }

                if (mineAssembly && assemblyItem.IsFood && s.Book.IsPart(assemblyItem.Node) && need.Without(hand.Plate).Contains(assemblyItem.Node))
                {
                    return (BotTask.ScoopToPlate, _assembly);
                }

                // 箱から出たまま部品になる物（ごはん）は皿で取る
                for (var i = 0; i < missing.Count; i++)
                {
                    var crate = CrateFor(s, missing[i]);
                    if (crate >= 0 && s.Stations[crate].Spot.CrateNode == missing[i]) { return (BotTask.TakeFood, crate); }
                }

                if (_assembly >= 0 && assemblyItem.IsEmpty) { return (BotTask.PlacePlate, _assembly); }
                return (BotTask.Idle, -1);
            }

            // 手が空
            if (mineAssembly && assemblyItem.IsPlate && order >= 0 && s.Book.Match(assemblyItem.Plate) == s.History[order].Recipe)
            {
                return (BotTask.TakePlateToServe, _assembly);
            }

            if (mineAssembly && order >= 0 && assemblyItem.IsPlate && !assemblyItem.Plate.IsSubsetOf(need)) { return (BotTask.Clear, _assembly); }

            if (IsMine(s, _stove))
            {
                var item = s.Stations[_stove].Item;
                var next = item.IsFood ? s.Book.Next(item.Node) : null;
                var cooking = next != null && next.Value.Station == StationKind.Stove && !s.Book.IsWaste(next.Value.To);
                if (!cooking) { return (BotTask.TakeCooked, _stove); }
            }

            if (IsMine(s, _board))
            {
                var item = s.Stations[_board].Item;
                if (item.IsFood && s.Book.Next(item.Node)?.Station == StationKind.Board && Useful(s, item.Node, need, onPlate)) { return (BotTask.Chop, _board); }
                return (BotTask.TakeChopped, _board);
            }

            if (mineAssembly && assemblyItem.IsFood && order >= 0 && !Useful(s, assemblyItem.Node, need, onPlate)) { return (BotTask.Clear, _assembly); }

            if (order < 0) { return (BotTask.Idle, -1); }

            if (!(mineAssembly && assemblyItem.IsPlate)) { return (BotTask.TakePlate, Nearest(s, StationKind.PlateRack)); }

            if (missing.Count > 0)
            {
                // 工程の長い部品から（焼く物を先にコンロへ）
                var pick = -1;
                var longest = -1;
                for (var i = 0; i < missing.Count; i++)
                {
                    var len = ChainLength(s, missing[i]);
                    if (len > longest)
                    {
                        longest = len;
                        pick = missing[i];
                    }
                }

                var crate = CrateFor(s, pick);
                var raw = crate >= 0 ? s.Stations[crate].Spot.CrateNode : -1;
                if (crate >= 0 && !(NeedsStove(s, raw) && !CanUse(s, StationKind.Stove, _stove)) && !(NeedsBoard(s, raw) && !CanUse(s, StationKind.Board, _board)))
                {
                    // ごはんのように箱から出たまま部品になる物は、皿を持って取りに行く
                    if (raw == pick) { return (BotTask.TakePlate, _assembly); }
                    return (BotTask.TakeFood, crate);
                }
            }

            // 焼き上がりを待つ
            if (IsMine(s, _stove)) { return (BotTask.Idle, _stove); }
            return (BotTask.Idle, -1);
        }

        private bool CanUse(Shift s, StationKind kind, int reserved)
        {
            if (reserved >= 0) { return true; }
            foreach (var st in s.Stations)
            {
                if (st.Kind == kind && st.Item.IsEmpty && _brigade.StationOwner(st.Index) < 0) { return true; }
            }

            return false;
        }

        private static bool NeedsBoard(Shift s, int node) => s.Book.Next(node)?.Station == StationKind.Board;

        private static bool NeedsStove(Shift s, int node) => s.Book.Next(node)?.Station == StationKind.Stove;

        private static int ChainLength(Shift s, int part)
        {
            for (var i = 0; i < s.Stations.Count; i++)
            {
                var spot = s.Stations[i].Spot;
                if (spot.Kind != StationKind.Crate || !s.Book.Leads(spot.CrateNode, part)) { continue; }
                var n = 0;
                var node = spot.CrateNode;
                while (node != part)
                {
                    var p = s.Book.Next(node)!.Value;
                    n += p.Ticks;
                    node = p.To;
                }

                return n;
            }

            return 0;
        }

        private static int CrateFor(Shift s, int part)
        {
            for (var i = 0; i < s.Stations.Count; i++)
            {
                var spot = s.Stations[i].Spot;
                if (spot.Kind == StationKind.Crate && s.Book.Leads(spot.CrateNode, part)) { return i; }
            }

            return -1;
        }

        private int Nearest(Shift s, StationKind kind)
        {
            var from = s.CellOf(Chef);
            var best = -1;
            var bestD = int.MaxValue;
            foreach (var st in s.Stations)
            {
                if (st.Kind != kind) { continue; }
                var d = Steering.Distance(s.Layout, from, st.Index);
                if (d < bestD)
                {
                    bestD = d;
                    best = st.Index;
                }
            }

            return best;
        }

        /// <summary>歩こうとして動けない Tick が続いたら、横へよけてから戻る（相手とすれ違えないとき）。</summary>
        private ChefInput Unstick(Shift s, ChefInput move)
        {
            var body = s.Chefs[Chef].Body;
            if (_dodge > 0)
            {
                _dodge--;
                _lastX = body.X;
                _lastY = body.Y;
                return new ChefInput(_dodgeDx, _dodgeDy, false, false);
            }

            if (move.Dx == 0 && move.Dy == 0)
            {
                _still = 0;
                return move;
            }

            if (body.X == _lastX && body.Y == _lastY) { _still++; }
            else { _still = 0; }
            _lastX = body.X;
            _lastY = body.Y;
            if (_still < StuckTicks) { return move; }

            // 進む向きと直交する向きへ（番号と Tick で左右を決める）
            _still = 0;
            _dodge = DodgeTicks;
            var side = ((s.Tick / StuckTicks) + Chef) % 2 == 0 ? 1 : -1;
            _dodgeDx = move.Dy != 0 ? side : 0;
            _dodgeDy = move.Dx != 0 ? side : 0;
            if (_dodgeDx == 0 && _dodgeDy == 0) { _dodgeDx = side; }
            return new ChefInput(_dodgeDx, _dodgeDy, false, false);
        }
    }
}
