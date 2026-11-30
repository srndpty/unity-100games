using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役どうしの予約表。注文と台（組み立ての作業台・まな板・コンロ）を、判断の中で 1 体だけが持つ（059）。
    /// 1 人 ＋ CPU のときは CPU だけが使う。
    /// </summary>
    public sealed class Brigade
    {
        private readonly Dictionary<int, int> _stations = new();
        private readonly Dictionary<int, int> _orders = new();

        /// <summary>台の持ち主（いなければ -1）。</summary>
        public int StationOwner(int station) => _stations.TryGetValue(station, out var c) ? c : -1;

        public int OrderOwner(int order) => _orders.TryGetValue(order, out var c) ? c : -1;

        public IReadOnlyDictionary<int, int> Stations => _stations;

        public IReadOnlyDictionary<int, int> Orders => _orders;

        internal bool TryReserveStation(int station, int chef)
        {
            var owner = StationOwner(station);
            if (owner >= 0 && owner != chef) { return false; }
            _stations[station] = chef;
            return true;
        }

        internal void ReleaseStation(int station, int chef)
        {
            if (StationOwner(station) == chef) { _stations.Remove(station); }
        }

        internal bool TryReserveOrder(int order, int chef)
        {
            var owner = OrderOwner(order);
            if (owner >= 0 && owner != chef) { return false; }
            _orders[order] = chef;
            return true;
        }

        internal void ReleaseOrder(int order, int chef)
        {
            if (OrderOwner(order) == chef) { _orders.Remove(order); }
        }

        /// <summary>
        /// <paramref name="chef"/> が出した皿が注文 <paramref name="served"/> に当たった。それが別の人の受け持ちなら、
        /// <paramref name="chef"/> の受け持ち <paramref name="mine"/> をその人へ渡す（同じレシピなので作りかけの皿がそのまま合う）。
        /// </summary>
        internal void Transfer(int served, int mine, int chef)
        {
            var owner = OrderOwner(served);
            _orders.Remove(served);
            if (mine < 0 || mine == served) { return; }
            if (owner >= 0 && owner != chef) { _orders[mine] = owner; }
            else { ReleaseOrder(mine, chef); }
        }

        public void Clear()
        {
            _stations.Clear();
            _orders.Clear();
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

    /// <summary>
    /// 料理の操縦役。注文を 1 つ受け持ち、組み立ての作業台に皿を置いて、工程 DAG をたどって部品を作り、皿に集めて出す。
    /// 毎 Tick、手・予約した台・皿の状態から次の行動を決め直す（途中で人に動かされても続けられる）。
    /// 押した後は次の Tick に出来事で事後条件（取った・置いた・盛った・出した・捨てた）を確かめ、外れたら理由を記録する（061）。
    /// CPU の相方・撮影・テストで共用する。
    /// </summary>
    public sealed class ChefBot
    {
        private const int StuckTicks = 40;
        private const int DodgeTicks = 14;

        private readonly Brigade _brigade;
        private readonly List<string> _failures = new();
        private int _order = -1;
        private int _assembly = -1;
        private int _board = -1;
        private int _stove = -1;
        private bool _pressed;
        private int _pressedTick = -1;
        private int _lastX;
        private int _lastY;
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

        /// <summary>受け持っている注文の番号（なければ -1）。</summary>
        public int Order => _order;

        public int Assembly => _assembly;

        public BotTask Task { get; private set; }

        /// <summary>今向かっている台（なければ -1）。</summary>
        public int Target { get; private set; } = -1;

        /// <summary>押した操作が効かなかった記録（Tick・理由）。</summary>
        public IReadOnlyList<string> Failures => _failures;

        /// <summary>押した操作の数（事後条件を確かめた数）。</summary>
        public int Presses { get; private set; }

        /// <summary>試合が変わったら判断の状態を捨てる（023）。</summary>
        public void Reset()
        {
            Release();
            _failures.Clear();
            _pressed = false;
            _pressedTick = -1;
            _still = 0;
            _dodge = 0;
            Presses = 0;
            Task = BotTask.Idle;
            Target = -1;
        }

        /// <summary>次の Tick の入力。<see cref="Shift.Step"/> の前に毎 Tick 呼ぶ。</summary>
        public ChefInput Next(Shift s)
        {
            if (s.IsOver)
            {
                Task = BotTask.Idle;
                Target = -1;
                return ChefInput.None;
            }

            CheckPress(s);
            Refresh(s);
            var (task, station) = Decide(s);
            Task = task;
            Target = station;
            if (station < 0) { return Unstick(s, ChefInput.None); }

            var move = Steering.Toward(s, Chef, station, out var facing);
            if (!facing) { return Unstick(s, move); }
            _still = 0;
            if (task == BotTask.Idle) { return ChefInput.None; }
            if (task == BotTask.Chop) { return new ChefInput(0, 0, false, true); }
            if (s.CheckGrab(Chef) != Refusal.None)
            {
                // 押しても効かない（人に台を使われたなど）。待って決め直す
                return ChefInput.None;
            }

            _pressed = true;
            _pressedTick = s.Tick;
            Presses++;
            return new ChefInput(0, 0, true, false);
        }

        // ---- 事後条件 ----

        private void CheckPress(Shift s)
        {
            if (!_pressed) { return; }
            _pressed = false;
            if (s.Tick != _pressedTick + 1) { return; }
            foreach (var e in s.Events)
            {
                if (e.Chef != Chef) { continue; }
                switch (e.Kind)
                {
                    case ShiftEventKind.Served:
                        // 出した皿は同じレシピの最も古い注文に当たる。相手の受け持ちに当たったら、自分の注文を相手へ付け替える
                        _brigade.Transfer(e.Order, _order, Chef);
                        _order = -1;
                        return;
                    case ShiftEventKind.Took:
                    case ShiftEventKind.Placed:
                    case ShiftEventKind.Plated:
                    case ShiftEventKind.Trashed:
                        return;
                    case ShiftEventKind.Refused:
                        _failures.Add($"Tick {_pressedTick}：{Task} が拒否された（{e.Refusal}）");
                        return;
                    default:
                        break;
                }
            }

            _failures.Add($"Tick {_pressedTick}：{Task} が効かなかった");
        }

        // ---- 予約 ----

        private void Release()
        {
            if (_order >= 0) { _brigade.ReleaseOrder(_order, Chef); }
            if (_assembly >= 0) { _brigade.ReleaseStation(_assembly, Chef); }
            if (_board >= 0) { _brigade.ReleaseStation(_board, Chef); }
            if (_stove >= 0) { _brigade.ReleaseStation(_stove, Chef); }
            _order = -1;
            _assembly = -1;
            _board = -1;
            _stove = -1;
        }

        /// <summary>受け持ちの注文と台を今の状態に合わせる。</summary>
        private void Refresh(Shift s)
        {
            if (_order >= 0 && s.History[_order].Outcome != OrderOutcome.Pending)
            {
                _brigade.ReleaseOrder(_order, Chef);
                _order = -1;
            }

            if (_order < 0)
            {
                // 手や皿の中身が合う注文を先に、なければ最も古い注文
                var plate = CurrentPlate(s);
                foreach (var pass in new[] { true, false })
                {
                    foreach (var o in s.PendingOrders())
                    {
                        if (_order >= 0) { break; }
                        if (pass && !plate.IsSubsetOf(s.Book.RecipeParts(o.Recipe))) { continue; }
                        if (_brigade.TryReserveOrder(o.Id, Chef)) { _order = o.Id; }
                    }
                }
            }

            if (_assembly < 0 || !Usable(s, _assembly))
            {
                if (_assembly >= 0) { _brigade.ReleaseStation(_assembly, Chef); }
                _assembly = Reserve(s, StationKind.Counter, true);
            }

            // まな板・コンロは物を置いている間だけ持つ
            if (_board >= 0 && s.Stations[_board].Item.IsEmpty)
            {
                _brigade.ReleaseStation(_board, Chef);
                _board = -1;
            }

            if (_stove >= 0 && s.Stations[_stove].Item.IsEmpty)
            {
                _brigade.ReleaseStation(_stove, Chef);
                _stove = -1;
            }
        }

        private bool Usable(Shift s, int station) => _brigade.StationOwner(station) == Chef || _brigade.TryReserveStation(station, Chef);

        /// <summary>空いた台を近い順に予約する（作業台は中央の島と提供口に近いものを好む）。</summary>
        private int Reserve(Shift s, StationKind kind, bool emptyOnly)
        {
            var from = s.CellOf(Chef);
            var best = -1;
            var bestD = int.MaxValue;
            foreach (var st in s.Stations)
            {
                if (st.Kind != kind || _brigade.StationOwner(st.Index) >= 0) { continue; }
                if (emptyOnly && !st.Item.IsEmpty) { continue; }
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
            if (_assembly >= 0 && s.Stations[_assembly].Item.IsPlate) { return s.Stations[_assembly].Item.Plate; }
            return PlateItems.Empty;
        }

        /// <summary>注文の部品のうち、皿にもなく作りかけ（手・組み立ての台・まな板・コンロ）からも届かないもの。</summary>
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
            if (_assembly >= 0 && s.Stations[_assembly].Item.IsFood) { yield return s.Stations[_assembly].Item; }
            if (_board >= 0 && s.Stations[_board].Item.IsFood) { yield return s.Stations[_board].Item; }
            if (_stove >= 0 && s.Stations[_stove].Item.IsFood) { yield return s.Stations[_stove].Item; }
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
            var me = s.Chefs[Chef];
            var hand = me.Hand;
            var need = _order >= 0 ? s.Book.RecipeParts(s.History[_order].Recipe) : PlateItems.Empty;
            var missing = Missing(s, need, out var onPlate);
            var assemblyItem = _assembly >= 0 ? s.Stations[_assembly].Item : Held.Nothing;
            var trash = Nearest(s, StationKind.Trash);

            if (hand.IsFood)
            {
                var node = hand.Node;
                if (!Useful(s, node, need, onPlate)) { return (BotTask.Trash, trash); }
                if (s.Book.IsPart(node) && need.Without(onPlate).Contains(node))
                {
                    if (assemblyItem.IsPlate || assemblyItem.IsEmpty) { return (BotTask.AddToPlate, _assembly); }

                    // 組み立ての台に皿でない物がある（人が置いたなど）。手の物は捨てて作り直す
                    return (BotTask.Trash, trash);
                }

                var next = s.Book.Next(node)!.Value;
                if (next.Station == StationKind.Board)
                {
                    if (_board < 0) { _board = Reserve(s, StationKind.Board, true); }
                    return (BotTask.ToBoard, _board);
                }

                if (_stove < 0) { _stove = Reserve(s, StationKind.Stove, true); }
                return (BotTask.ToStove, _stove);
            }

            if (hand.IsPlate)
            {
                if (_order >= 0 && s.Book.Match(hand.Plate) == s.History[_order].Recipe) { return (BotTask.Serve, Nearest(s, StationKind.Serve)); }
                if (_order < 0 || !hand.Plate.IsSubsetOf(need))
                {
                    if (hand.Plate.Count > 0) { return (BotTask.Trash, trash); }
                }

                if (assemblyItem.IsFood && s.Book.IsPart(assemblyItem.Node) && need.Without(hand.Plate).Contains(assemblyItem.Node))
                {
                    return (BotTask.ScoopToPlate, _assembly);
                }

                // 箱から出たまま部品になる物（ごはん）は皿で取る
                for (var i = 0; i < missing.Count; i++)
                {
                    var crate = CrateFor(s, missing[i]);
                    if (crate >= 0 && s.Stations[crate].Spot.CrateNode == missing[i]) { return (BotTask.TakeFood, crate); }
                }

                if (assemblyItem.IsEmpty) { return (BotTask.PlacePlate, _assembly); }

                // 組み立ての台がふさがっている（人が置いたなど）。別の空いた作業台へ移る
                _brigade.ReleaseStation(_assembly, Chef);
                _assembly = Reserve(s, StationKind.Counter, true);
                return _assembly >= 0 ? (BotTask.PlacePlate, _assembly) : (BotTask.Idle, -1);
            }

            // 手が空
            if (assemblyItem.IsPlate && _order >= 0 && s.Book.Match(assemblyItem.Plate) == s.History[_order].Recipe)
            {
                return (BotTask.TakePlateToServe, _assembly);
            }

            if (assemblyItem.IsPlate && !assemblyItem.Plate.IsSubsetOf(need) && _order >= 0) { return (BotTask.Clear, _assembly); }

            if (_stove >= 0 && s.Stations[_stove].Item.IsFood)
            {
                var item = s.Stations[_stove].Item;
                var cooking = s.Book.Next(item.Node)?.Station == StationKind.Stove && !s.Book.IsWaste(s.Book.Next(item.Node)!.Value.To);
                if (!cooking) { return (BotTask.TakeCooked, _stove); }
            }

            if (_board >= 0 && s.Stations[_board].Item.IsFood)
            {
                var item = s.Stations[_board].Item;
                if (s.Book.Next(item.Node)?.Station == StationKind.Board && Useful(s, item.Node, need, onPlate)) { return (BotTask.Chop, _board); }
                return (BotTask.TakeChopped, _board);
            }

            if (assemblyItem.IsFood && !Useful(s, assemblyItem.Node, need, onPlate)) { return (BotTask.Clear, _assembly); }

            if (_order < 0) { return (BotTask.Idle, -1); }

            if (!assemblyItem.IsPlate && !hand.IsPlate) { return (BotTask.TakePlate, Nearest(s, StationKind.PlateRack)); }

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
                if (crate >= 0 && !(s.Book.Next(s.Stations[crate].Spot.CrateNode)?.Station == StationKind.Stove && !CanStove(s)) && !(NeedsBoard(s, s.Stations[crate].Spot.CrateNode) && !CanBoard(s)))
                {
                    // ごはんのように箱から出たまま部品になる物は、皿を持って取りに行く
                    if (s.Stations[crate].Spot.CrateNode == pick && assemblyItem.IsPlate) { return (BotTask.TakePlate, _assembly); }
                    return (BotTask.TakeFood, crate);
                }
            }

            // 焼き上がりを待つ
            if (_stove >= 0) { return (BotTask.Idle, _stove); }
            return (BotTask.Idle, -1);
        }

        private bool CanBoard(Shift s) => _board >= 0 || Available(s, StationKind.Board);

        private bool CanStove(Shift s) => _stove >= 0 || Available(s, StationKind.Stove);

        private bool Available(Shift s, StationKind kind)
        {
            foreach (var st in s.Stations)
            {
                if (st.Kind == kind && st.Item.IsEmpty && _brigade.StationOwner(st.Index) < 0) { return true; }
            }

            return false;
        }

        private static bool NeedsBoard(Shift s, int node) => s.Book.Next(node)?.Station == StationKind.Board;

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
