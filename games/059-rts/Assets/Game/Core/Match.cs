using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>試合の始めの配置（テストの場面づくり用。既定は遊ぶ面の本拠地と作業員）。</summary>
    public sealed class MatchSetup
    {
        public MapData Map = MapData.Default;

        /// <summary>地図の本拠地の周りに作業員（<see cref="GameRules.StartWorkers"/> 人）を置くか。</summary>
        public bool StartingWorkers = true;

        /// <summary>陣営ごとの最初の資源（null なら規則の値）。</summary>
        public int[]? Ore;

        public int[]? Wood;

        public List<(int Side, UnitKind Kind, Vec2i Position)> Units = new();

        public List<(int Side, BuildingKind Kind, int X, int Y, bool Complete)> Buildings = new();
    }

    /// <summary>
    /// 対戦の状態。20 Tick/秒の固定刻みで、整数だけで進む（Mono と .NET で同じ結果）。
    /// 1 Tick の順：生産 → 各ユニットの判断（指示から実行状態を進める）→ 移動と押し合い → 攻撃 → 建設 → 倒れた物の除去 → 勝敗。
    /// 指示（<see cref="Issue"/>）は Tick の間に受け付け、受け付けたユニットの実行状態を捨てて作り直す。
    /// </summary>
    public sealed class Match
    {
        public const int Sides = 2;
        public const int TicksPerSecond = 20;

        private readonly List<Unit> _units = new();
        private readonly Dictionary<int, Unit> _unitById = new();
        private readonly List<Building> _buildings = new();
        private readonly Dictionary<int, Building> _buildingById = new();
        private readonly List<ResourceNode> _nodes = new();
        private readonly Dictionary<int, ResourceNode> _nodeById = new();
        private readonly Treasury[] _treasury = new Treasury[Sides];
        private readonly List<GameEvent> _events = new();
        private readonly PathFinder _finder = new();
        private readonly List<int> _cells = new();
        private readonly SpatialGrid _spatial;
        private Vec2i[] _positions = new Vec2i[64];
        private Vec2i[] _push = new Vec2i[64];
        private readonly int _maxRadius;
        private int _nextId = 1;
        private int _nextEntry = 1;
        private long _nextJob;

        private Match(GameRules rules, int seed, MatchSetup setup)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            if (setup == null) { throw new ArgumentNullException(nameof(setup)); }
            Seed = seed;
            Map = setup.Map ?? throw new ArgumentException("地図がない", nameof(setup));
            Grid = new NavGrid(Map);
            _spatial = new SpatialGrid(Map.Width, Map.Height);
            foreach (UnitKind k in Enum.GetValues(typeof(UnitKind))) { _maxRadius = Math.Max(_maxRadius, rules.Radius(k)); }
            Units = new ReadOnlyCollection<Unit>(_units);
            Buildings = new ReadOnlyCollection<Building>(_buildings);
            Nodes = new ReadOnlyCollection<ResourceNode>(_nodes);
            Events = new ReadOnlyCollection<GameEvent>(_events);
            for (var s = 0; s < Sides; s++)
            {
                _treasury[s] = new Treasury(setup.Ore?[s] ?? rules.StartOre, setup.Wood?[s] ?? rules.StartWood);
            }

            foreach (var r in Map.Resources)
            {
                var node = new ResourceNode(_nextId++, r.Kind, r.X, r.Y, rules.NodeAmount(r.Kind));
                _nodes.Add(node);
                _nodeById.Add(node.Id, node);
                Grid.Occupy(node.Rect, node.Id);
            }

            for (var s = 0; s < Sides; s++)
            {
                if (Map.BaseOf(s) is { } b) { AddBuilding(s, BuildingKind.Base, b.X, b.Y, true); }
            }

            foreach (var b in setup.Buildings) { AddBuilding(b.Side, b.Kind, b.X, b.Y, b.Complete); }
            if (setup.StartingWorkers)
            {
                foreach (var b in _buildings.ToArray())
                {
                    if (b.Kind != BuildingKind.Base) { continue; }
                    for (var i = 0; i < rules.StartWorkers; i++)
                    {
                        if (SpawnPoint(b, 0) is { } p) { AddUnit(b.Side, UnitKind.Worker, p); }
                    }
                }
            }

            foreach (var u in setup.Units) { AddUnit(u.Side, u.Kind, u.Position); }
        }

        /// <summary>遊ぶ面で試合を作る。</summary>
        public static Match Create(GameRules rules, int seed) => new(rules, seed, new MatchSetup());

        /// <summary>場面を指定して試合を作る（テスト用）。</summary>
        public static Match Custom(GameRules rules, MatchSetup setup, int seed = 1) => new(rules, seed, setup);

        public GameRules Rules { get; }

        /// <summary>試合のシード（CPU の揺らぎの系列の元。Core の規則は乱数を使わない）。</summary>
        public int Seed { get; }

        public MapData Map { get; }

        public NavGrid Grid { get; }

        public int Tick { get; private set; }

        public bool IsOver { get; private set; }

        /// <summary>勝った陣営（引き分けか決着前なら -1）。</summary>
        public int Winner { get; private set; } = -1;

        public IReadOnlyList<Unit> Units { get; }

        public IReadOnlyList<Building> Buildings { get; }

        public IReadOnlyList<ResourceNode> Nodes { get; }

        /// <summary>直前の <see cref="Step"/> とその後の <see cref="Issue"/> で起きた出来事。</summary>
        public IReadOnlyList<GameEvent> Events { get; }

        /// <summary>直前の Step で経路を引いた回数と、探索で閉じたマスの合計（計測用）。</summary>
        public int PathSearches { get; private set; }

        public int PathExpanded { get; private set; }

        public Treasury TreasuryOf(int side) => _treasury[side];

        /// <summary>倒れた作業員と一緒に失われた資源（世界全体の資源の保存の照合用）。</summary>
        public long LostOre { get; private set; }

        public long LostWood { get; private set; }

        public Unit? UnitById(int id) => _unitById.TryGetValue(id, out var u) ? u : null;

        public Building? BuildingById(int id) => _buildingById.TryGetValue(id, out var b) ? b : null;

        public ResourceNode? NodeById(int id) => _nodeById.TryGetValue(id, out var n) ? n : null;

        /// <summary>陣営が使っている人口。</summary>
        public int SupplyUsed(int side)
        {
            var n = 0;
            foreach (var u in _units)
            {
                if (u.Side == side) { n += Rules.Pop(u.Kind); }
            }

            return n;
        }

        /// <summary>陣営の人口の上限（完成した建物の合計、最大 <see cref="GameRules.MaxSupply"/>）。</summary>
        public int SupplyCap(int side)
        {
            var n = 0;
            foreach (var b in _buildings)
            {
                if (b.Side == side && b.Complete) { n += Rules.Supply(b.Kind); }
            }

            return Math.Min(n, Rules.MaxSupply);
        }

        /// <summary>その場所に建物を置けるか（建設の指示の受付と同じ判定。自分の同じ基礎の上なら続きを建てられる）。</summary>
        public Rejection CheckSite(int side, BuildingKind kind, int x, int y)
        {
            if (!Enum.IsDefined(typeof(BuildingKind), kind)) { return Rejection.InvalidValue; }
            if (!GameRules.CanBuild(kind)) { return Rejection.CannotBuild; }
            var size = Rules.Size(kind);
            var rect = new CellRect(x, y, size, size);
            if (x < 0 || y < 0 || rect.Right > Grid.Width || rect.Top > Grid.Height) { return Rejection.OutOfMap; }
            if (SameFoundation(side, kind, rect) != null) { return Rejection.None; }
            if (!Grid.IsFree(rect)) { return Rejection.BadSite; }
            if (EnemyOn(side, rect)) { return Rejection.Occupied; }
            if (BuildingCount(side) >= Rules.MaxBuildings) { return Rejection.BuildingLimit; }
            return _treasury[side].CanAfford(Rules.CostOf(kind)) ? Rejection.None : Rejection.NotEnoughResources;
        }

        /// <summary>陣営の建物の数（基礎を含む）。</summary>
        public int BuildingCount(int side)
        {
            var n = 0;
            foreach (var b in _buildings)
            {
                if (b.Side == side) { n++; }
            }

            return n;
        }

        /// <summary>敵のユニットが矩形に掛かっているか（敵がいる場所に基礎を置いて押し出さない）。</summary>
        private bool EnemyOn(int side, CellRect rect)
        {
            foreach (var u in _units)
            {
                if (u.Side == side) { continue; }
                long r = Rules.Radius(u.Kind);
                if (rect.DistanceSquared(u.Position) < r * r) { return true; }
            }

            return false;
        }

        private Building? SameFoundation(int side, BuildingKind kind, CellRect rect)
        {
            foreach (var b in _buildings)
            {
                if (b.Side == side && b.Kind == kind && !b.Complete && b.Rect == rect) { return b; }
            }

            return null;
        }

        // ================================================================
        // 指示の受付
        // ================================================================

        /// <summary>指示を受け付ける。拒否したら理由を返し、状態を変えない。</summary>
        public Rejection Issue(int side, Command command)
        {
            if (command == null) { throw new ArgumentNullException(nameof(command)); }
            var r = Check(side, command);
            if (r != Rejection.None) { return r; }
            Apply(side, command);
            return Rejection.None;
        }

        private Rejection Check(int side, Command c)
        {
            if (IsOver) { return Rejection.GameOver; }
            if (side < 0 || side >= Sides || !Enum.IsDefined(typeof(CommandKind), c.Kind)) { return Rejection.InvalidValue; }
            switch (c.Kind)
            {
                case CommandKind.Train: return CheckTrain(side, c);
                case CommandKind.CancelTrain:
                    {
                        var b = BuildingById(c.Target);
                        if (b == null) { return Rejection.NoSuchBuilding; }
                        if (b.Side != side) { return Rejection.NotYours; }
                        return b.Queue.IndexOf(c.Slot) >= 0 ? Rejection.None : Rejection.NoSuchEntry;
                    }

                case CommandKind.CancelFoundation:
                    {
                        var b = BuildingById(c.Target);
                        if (b == null) { return Rejection.NoSuchBuilding; }
                        if (b.Side != side) { return Rejection.NotYours; }
                        return b.Complete ? Rejection.AlreadyComplete : Rejection.None;
                    }
            }

            var units = CheckUnits(side, c.Units);
            if (units != Rejection.None) { return units; }
            switch (c.Kind)
            {
                case CommandKind.Move:
                case CommandKind.AttackMove:
                    return InsideMap(c.Point) ? Rejection.None : Rejection.OutOfMap;
                case CommandKind.Attack:
                    {
                        if (UnitById(c.Target) is { } t) { return t.Side == side ? Rejection.InvalidTarget : Rejection.None; }
                        if (BuildingById(c.Target) is { } b) { return b.Side == side ? Rejection.InvalidTarget : Rejection.None; }
                        return NodeById(c.Target) != null ? Rejection.InvalidTarget : Rejection.NoSuchTarget;
                    }

                case CommandKind.Gather:
                    if (!AllWorkers(c.Units)) { return Rejection.NotWorker; }
                    if (NodeById(c.Target) != null) { return Rejection.None; }
                    return UnitById(c.Target) != null || BuildingById(c.Target) != null ? Rejection.InvalidTarget : Rejection.NoSuchTarget;
                case CommandKind.Build:
                    if (c.Units.Count != 1) { return Rejection.TooManyUnits; }
                    if (!AllWorkers(c.Units)) { return Rejection.NotWorker; }
                    return CheckSite(side, c.Building, c.CellX, c.CellY);
                case CommandKind.Resume:
                    {
                        if (!AllWorkers(c.Units)) { return Rejection.NotWorker; }
                        var b = BuildingById(c.Target);
                        if (b == null) { return Rejection.NoSuchBuilding; }
                        if (b.Side != side) { return Rejection.NotYours; }
                        return b.Complete ? Rejection.AlreadyComplete : Rejection.None;
                    }

                case CommandKind.Stop:
                    return Rejection.None;
                default:
                    return Rejection.InvalidValue;
            }
        }

        private Rejection CheckTrain(int side, Command c)
        {
            var b = BuildingById(c.Target);
            if (b == null) { return Rejection.NoSuchBuilding; }
            if (b.Side != side) { return Rejection.NotYours; }
            if (!Enum.IsDefined(typeof(UnitKind), c.Unit)) { return Rejection.InvalidValue; }
            if (!b.Complete) { return Rejection.NotComplete; }
            if (!GameRules.CanTrain(b.Kind, c.Unit)) { return Rejection.CannotTrain; }
            if (b.Queue.Count >= Rules.QueueLimit) { return Rejection.QueueFull; }
            return _treasury[side].CanAfford(Rules.CostOf(c.Unit)) ? Rejection.None : Rejection.NotEnoughResources;
        }

        private Rejection CheckUnits(int side, IReadOnlyList<int> ids)
        {
            if (ids.Count == 0) { return Rejection.NoUnits; }
            if (ids.Count > Command.MaxUnits) { return Rejection.TooManyUnits; }
            for (var i = 0; i < ids.Count; i++)
            {
                var u = UnitById(ids[i]);
                if (u == null) { return Rejection.NoSuchUnit; }
                if (u.Side != side) { return Rejection.NotYours; }
                for (var j = 0; j < i; j++)
                {
                    if (ids[j] == ids[i]) { return Rejection.DuplicateUnit; }
                }
            }

            return Rejection.None;
        }

        private bool AllWorkers(IReadOnlyList<int> ids)
        {
            foreach (var id in ids)
            {
                if (UnitById(id)!.Kind != UnitKind.Worker) { return false; }
            }

            return true;
        }

        private bool InsideMap(Vec2i p) => p.X >= 0 && p.Y >= 0 && p.X < Grid.Width * Space.Cell && p.Y < Grid.Height * Space.Cell;

        private void Apply(int side, Command c)
        {
            switch (c.Kind)
            {
                case CommandKind.Move:
                case CommandKind.AttackMove:
                    {
                        var goals = Formation.Assign(this, c.Units, c.Point);
                        var kind = c.Kind == CommandKind.Move ? OrderKind.Move : OrderKind.AttackMove;
                        for (var i = 0; i < c.Units.Count; i++) { SetOrder(UnitById(c.Units[i])!, new Order(kind, goals[i])); }
                        break;
                    }

                case CommandKind.Attack:
                    foreach (var id in c.Units) { SetOrder(UnitById(id)!, new Order(OrderKind.Attack, target: c.Target)); }
                    break;
                case CommandKind.Gather:
                    foreach (var id in c.Units) { SetOrder(UnitById(id)!, new Order(OrderKind.Gather, target: c.Target)); }
                    break;
                case CommandKind.Build:
                    {
                        var u = UnitById(c.Units[0])!;
                        var size = Rules.Size(c.Building);
                        var same = SameFoundation(side, c.Building, new CellRect(c.CellX, c.CellY, size, size));

                        // 自分の同じ基礎がすでにあれば、続きを建てる指示にする（建設費は 1 回だけ）。
                        SetOrder(u, same != null ? new Order(OrderKind.Resume, target: same.Id) : new Order(OrderKind.Build, building: c.Building, cellX: c.CellX, cellY: c.CellY));
                        break;
                    }

                case CommandKind.Resume:
                    foreach (var id in c.Units) { SetOrder(UnitById(id)!, new Order(OrderKind.Resume, target: c.Target)); }
                    break;
                case CommandKind.Stop:
                    foreach (var id in c.Units) { SetOrder(UnitById(id)!, Order.Idle); }
                    break;
                case CommandKind.Train:
                    {
                        var b = BuildingById(c.Target)!;
                        var cost = Rules.CostOf(c.Unit);
                        if (!_treasury[side].TrySpend(cost)) { throw new InvalidOperationException("受付で確かめた支払いができない"); }
                        b.Queue.Add(_nextEntry++, c.Unit);
                        _events.Add(new GameEvent(GameEventKind.Queued, side, target: b.Id, amount: cost.Ore, other: cost.Wood));
                        break;
                    }

                case CommandKind.CancelTrain:
                    {
                        var b = BuildingById(c.Target)!;
                        var kind = b.Queue.RemoveAt(b.Queue.IndexOf(c.Slot));
                        var cost = Rules.CostOf(kind);
                        _treasury[side].Refund(cost);
                        _events.Add(new GameEvent(GameEventKind.QueueCanceled, side, target: b.Id, amount: cost.Ore, other: cost.Wood));
                        break;
                    }

                case CommandKind.CancelFoundation:
                    {
                        var b = BuildingById(c.Target)!;
                        var cost = Rules.CostOf(b.Kind);
                        _treasury[side].Refund(cost);
                        RemoveBuilding(b);
                        _events.Add(new GameEvent(GameEventKind.FoundationCanceled, side, target: b.Id, amount: cost.Ore, other: cost.Wood));
                        break;
                    }
            }
        }

        /// <summary>指示を与え、古い実行状態を捨てて新しく作る（運んでいる資源だけは残す）。</summary>
        private void SetOrder(Unit u, Order order)
        {
            u.Order = order;
            u.JobId = ++_nextJob;
            u.TargetId = order.Kind == OrderKind.Attack ? order.Target : -1;
            u.NodeId = -1;
            u.SiteId = order.Kind == OrderKind.Resume ? order.Target : -1;
            u.Timer = 0;
            u.ClearPath();
            u.BestDistance = int.MaxValue;
            u.StuckTicks = 0;
            u.Repaths = 0;
            u.Phase = order.Kind switch
            {
                OrderKind.Move => JobPhase.Moving,
                OrderKind.AttackMove => JobPhase.Moving,
                OrderKind.Attack => JobPhase.Chasing,
                OrderKind.Gather => u.CarryAmount > 0 ? JobPhase.ToDrop : JobPhase.ToNode,
                OrderKind.Build => JobPhase.ToSite,
                OrderKind.Resume => JobPhase.ToSite,
                _ => JobPhase.Idle,
            };
            if (order.Kind == OrderKind.Gather && NodeById(order.Target) is { } n)
            {
                u.NodeId = n.Id;
                u.GatherKind = n.Kind;
                u.GatherCell = n.Rect.CenterUnits;
            }
        }

        // ================================================================
        // 1 Tick
        // ================================================================

        public void Step()
        {
            _events.Clear();
            PathSearches = 0;
            PathExpanded = 0;
            if (IsOver) { return; }
            foreach (var u in _units) { u.PreviousPosition = u.Position; }
            Produce();
            foreach (var b in _buildings) { b.Builders = 0; }
            BuildSpatial();
            for (var i = 0; i < _units.Count; i++) { Think(_units[i]); }
            Move();
            Combat();
            Construct();
            RemoveDead();
            Judge();
            Tick++;
        }

        // ---- 生産 ----

        private void Produce()
        {
            for (var i = 0; i < _buildings.Count; i++)
            {
                var b = _buildings[i];
                if (!b.Complete || b.Queue.Count == 0) { continue; }
                var q = b.Queue;
                var kind = q[0];
                if (q.Progress < Rules.TrainTicks(kind)) { q.Progress++; }
                if (q.Progress < Rules.TrainTicks(kind)) { continue; }

                // 先頭が完成した：人口が足りないか出る所が無ければ、進みを貯めずに先頭で待つ。
                var block = SupplyUsed(b.Side) + Rules.Pop(kind) > SupplyCap(b.Side) ? QueueBlock.Supply : QueueBlock.None;
                Vec2i p = default;
                if (block == QueueBlock.None)
                {
                    if (SpawnPoint(b, 0) is { } at) { p = at; }
                    else { block = QueueBlock.NoSpace; }
                }

                if (block != QueueBlock.None)
                {
                    if (q.Blocked != block)
                    {
                        q.Blocked = block;
                        _events.Add(new GameEvent(GameEventKind.QueueBlocked, b.Side, target: b.Id, amount: (int)kind, other: (int)block));
                    }

                    continue;
                }

                q.RemoveAt(0);
                var u = AddUnit(b.Side, kind, p);
                _events.Add(new GameEvent(GameEventKind.Trained, b.Side, unit: u.Id, target: b.Id, amount: (int)kind));
            }
        }

        /// <summary>
        /// 建物の周りの通れるマスを相手の本拠地の方（陣営 0 は右下、陣営 1 は左上の角に近い順。同じ距離は陣営から見たマスの順）に並べ、
        /// <paramref name="skip"/> 番目から、中心にユニットが重なっていない最初のマスの中心（全て重なっていれば <paramref name="skip"/> 番目、通れるマスが無ければ null）。
        /// </summary>
        private Vec2i? SpawnPoint(Building b, int skip)
        {
            var r = b.Rect;
            var toward = new Vec2i(b.Side == 0 ? Grid.Width * Space.Cell : 0, b.Side == 0 ? 0 : Grid.Height * Space.Cell);
            var ring = new List<(long D, int R, int X, int Y)>();
            for (var y = r.Y - 1; y <= r.Top; y++)
            {
                for (var x = r.X - 1; x <= r.Right; x++)
                {
                    if (r.Contains(x, y) || !Grid.Passable(x, y)) { continue; }
                    ring.Add((Vec2i.DistanceSquared(Space.Center(x, y), toward), Relative(b.Side, x, y), x, y));
                }
            }

            if (ring.Count <= skip) { return null; }
            ring.Sort((a, c) => a.D != c.D ? a.D.CompareTo(c.D) : a.R.CompareTo(c.R));
            for (var i = skip; i < ring.Count; i++)
            {
                var p = Space.Center(ring[i].X, ring[i].Y);
                if (!Occupied(p)) { return p; }
            }

            return Space.Center(ring[skip].X, ring[skip].Y);
        }

        private bool Occupied(Vec2i p)
        {
            foreach (var u in _units)
            {
                long reach = Rules.Radius(u.Kind) + Space.Half;
                if (Vec2i.DistanceSquared(u.Position, p) < reach * reach) { return true; }
            }

            return false;
        }

        private Unit AddUnit(int side, UnitKind kind, Vec2i p)
        {
            var u = new Unit(_nextId++, side, kind, p, Rules.MaxHp(kind)) { JobId = ++_nextJob };
            if (side == 1) { u.Facing = new Vec2i(-1, 0); }
            _units.Add(u);
            _unitById.Add(u.Id, u);
            return u;
        }

        private Building AddBuilding(int side, BuildingKind kind, int x, int y, bool complete)
        {
            var size = Rules.Size(kind);
            var rect = new CellRect(x, y, size, size);
            if (!Grid.IsFree(rect)) { throw new ArgumentException($"建物 {kind} を ({x}, {y}) に置けない"); }
            var max = Rules.MaxHp(kind);
            var b = new Building(_nextId++, side, kind, rect, complete ? max : FoundationHp(kind), complete);
            if (complete) { b.Progress = Rules.BuildTicks(kind); }
            _buildings.Add(b);
            _buildingById.Add(b.Id, b);
            Grid.Occupy(rect, b.Id);
            return b;
        }

        private int FoundationHp(BuildingKind kind) => Math.Max(1, Rules.MaxHp(kind) * Rules.FoundationHpPercent / 100);

        private void RemoveBuilding(Building b)
        {
            _buildings.Remove(b);
            _buildingById.Remove(b.Id);
            Grid.Release(b.Rect, b.Id);
        }

        // ---- 判断 ----

        private void Think(Unit u)
        {
            u.Moving = false;
            switch (u.Order.Kind)
            {
                case OrderKind.Idle:
                    if (u.Kind == UnitKind.Worker || !Engage(u, true))
                    {
                        u.Phase = JobPhase.Idle;
                        u.TargetId = -1;
                        u.ClearPath();
                    }

                    break;
                case OrderKind.Move:
                    WalkTo(u);
                    break;
                case OrderKind.AttackMove:
                    if (u.Kind == UnitKind.Worker || !Engage(u, true)) { WalkTo(u); }
                    break;
                case OrderKind.Attack:
                    if (!Engage(u, false)) { Finish(u); }
                    break;
                case OrderKind.Gather:
                    ThinkGather(u);
                    break;
                case OrderKind.Build:
                    ThinkBuild(u);
                    break;
                case OrderKind.Resume:
                    ThinkResume(u);
                    break;
            }
        }

        /// <summary>指示を終えて待機に戻る（新しい実行状態にする）。</summary>
        private void Finish(Unit u) => SetOrder(u, Order.Idle);

        /// <summary>移動・攻撃移動：目標の点へ歩き、経路を歩き終えたら着く。</summary>
        private void WalkTo(Unit u)
        {
            u.Phase = JobPhase.Moving;
            u.TargetId = -1;
            if (u.PathVersion >= 0 && u.PathIndex >= u.PathPoints.Count)
            {
                Arrive(u);
                return;
            }

            Follow(u, u.Order.Point, null);
        }

        /// <summary>
        /// 移動の指示を終える。理由は実際の位置で決める：目標の点から体の半径以内なら着いた、経路が目標に届いていなければ行ける所で止まった、
        /// それ以外（経路は届くのにほかのユニットに阻まれた・押し出された）は阻まれた。
        /// </summary>
        private void Arrive(Unit u)
        {
            long r = Rules.Radius(u.Kind);
            var reason = Vec2i.DistanceSquared(u.Position, u.Order.Point) <= r * r ? ArrivalReason.Reached
                : !u.PathReached ? ArrivalReason.NearestReachable
                : ArrivalReason.Blocked;
            _events.Add(new GameEvent(GameEventKind.Arrived, u.Side, unit: u.Id, other: (int)reason, job: u.JobId));
            Finish(u);
        }

        /// <summary>採掘・建設の続きが目標へ行けずに終わる（基礎は残す）。</summary>
        private void Fail(Unit u)
        {
            _events.Add(new GameEvent(GameEventKind.JobFailed, u.Side, unit: u.Id, amount: (int)u.Order.Kind, rejection: Rejection.Unreachable, job: u.JobId));
            Finish(u);
        }

        /// <summary>行けないと分かった：経路が目標の隣に届かない、または詰まって引き直した回数が上限を超えた。</summary>
        private bool Unreachable(Unit u) => (u.PathVersion >= 0 && !u.PathReached) || u.Repaths > Rules.StuckRepaths;

        /// <summary>
        /// 相手と戦う。<paramref name="seek"/> なら今の相手が狙う距離の外へ出たら捨て、近くの敵を自分から探す。
        /// 戦う相手がいなければ false（攻撃の指示なら、相手が倒れた）。
        /// </summary>
        private bool Engage(Unit u, bool seek)
        {
            var target = TargetOf(u.TargetId, u.Side);
            if (seek && target is { } t && !WithinAcquire(u, t)) { target = null; }
            if (target == null && seek) { target = Acquire(u); }
            if (target is not { } e)
            {
                u.TargetId = -1;
                return false;
            }

            u.TargetId = e.Id;
            if (InRange(u, e))
            {
                u.Phase = JobPhase.Attacking;
                u.ClearPath();
                return true;
            }

            u.Phase = JobPhase.Chasing;

            // 経路を歩き終えても射程の外なら、相手が 1 マスより少ししか動いていなくても今の位置へ引き直す（古い終点で止まり続けない）。
            if (u.PathVersion >= 0 && u.PathIndex >= u.PathPoints.Count) { u.PathVersion = -1; }
            if (e.Unit is { } eu) { Follow(u, eu.Position, null); }
            else { Follow(u, e.Building!.Rect.CenterUnits, e.Building.Rect); }
            return true;
        }

        /// <summary>攻撃の相手（敵のユニットか建物）。</summary>
        private readonly struct Foe
        {
            public Foe(Unit? unit, Building? building)
            {
                Unit = unit;
                Building = building;
            }

            public Unit? Unit { get; }

            public Building? Building { get; }

            public int Id => Unit?.Id ?? Building!.Id;
        }

        private Foe? TargetOf(int id, int side)
        {
            if (id < 0) { return null; }
            if (UnitById(id) is { } u && u.Side != side && u.Alive) { return new Foe(u, null); }
            if (BuildingById(id) is { } b && b.Side != side && b.Alive) { return new Foe(null, b); }
            return null;
        }

        private bool WithinAcquire(Unit u, Foe f)
        {
            if (f.Unit is { } t)
            {
                long reach = Rules.AcquireRange + Rules.Radius(t.Kind);
                return Vec2i.DistanceSquared(u.Position, t.Position) <= reach * reach;
            }

            return f.Building!.Rect.DistanceSquared(u.Position) <= (long)Rules.AcquireRange * Rules.AcquireRange;
        }

        /// <summary>
        /// 狙う距離の中の最も近い敵（同じ距離は ID の小さい方）。攻城はまず建物を、ほかの兵はまずユニットを狙う。
        /// </summary>
        private Foe? Acquire(Unit u)
        {
            var unit = NearestEnemyUnit(u);
            var building = NearestEnemyBuilding(u);
            if (u.Kind == UnitKind.Siege) { return building ?? unit; }
            return unit ?? building;
        }

        private Foe? NearestEnemyUnit(Unit u)
        {
            Unit? best = null;
            long bestD = long.MaxValue;
            _spatial.Range(u.Position, Rules.AcquireRange + _maxRadius, out var x0, out var x1, out var y0, out var y1);
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    for (var i = _spatial.First(x, y); i >= 0; i = _spatial.Next(i))
                    {
                        var t = _units[i];
                        if (t.Side == u.Side || !t.Alive) { continue; }
                        var d = Vec2i.DistanceSquared(u.Position, t.Position);
                        long reach = Rules.AcquireRange + Rules.Radius(t.Kind);
                        if (d > reach * reach) { continue; }
                        if (d < bestD || (d == bestD && t.Id < best!.Id))
                        {
                            best = t;
                            bestD = d;
                        }
                    }
                }
            }

            return best == null ? null : new Foe(best, null);
        }

        private Foe? NearestEnemyBuilding(Unit u)
        {
            Building? best = null;
            long bestD = long.MaxValue;
            foreach (var b in _buildings)
            {
                if (b.Side == u.Side || !b.Alive) { continue; }
                var d = b.Rect.DistanceSquared(u.Position);
                if (d > (long)Rules.AcquireRange * Rules.AcquireRange) { continue; }
                if (d < bestD || (d == bestD && b.Id < best!.Id))
                {
                    best = b;
                    bestD = d;
                }
            }

            return best == null ? null : new Foe(null, best);
        }

        /// <summary>射程の中か（体の縁から相手の縁まで）。</summary>
        private bool InRange(Unit u, Foe f)
        {
            long reach = Rules.Radius(u.Kind) + Rules.Range(u.Kind);
            if (f.Unit is { } t)
            {
                reach += Rules.Radius(t.Kind);
                return Vec2i.DistanceSquared(u.Position, t.Position) <= reach * reach;
            }

            return f.Building!.Rect.DistanceSquared(u.Position) <= reach * reach;
        }

        /// <summary>矩形（資源・建物）に手が届くか（体の縁から矩形まで <see cref="GameRules.Reach"/> 以内）。</summary>
        private bool InReach(Unit u, CellRect rect)
        {
            long reach = Rules.Radius(u.Kind) + Rules.Reach;
            return rect.DistanceSquared(u.Position) <= reach * reach;
        }

        private void ThinkGather(Unit u)
        {
            if (u.Phase is JobPhase.ToDrop or JobPhase.WaitingDrop)
            {
                var drop = NearestDrop(u);
                if (drop == null)
                {
                    u.Phase = JobPhase.WaitingDrop;
                    u.ClearPath();
                    return;
                }

                if (InReach(u, drop.Rect))
                {
                    _treasury[u.Side].Earn(u.CarryKind, u.CarryAmount);
                    _events.Add(new GameEvent(GameEventKind.Deposited, u.Side, unit: u.Id, target: drop.Id, amount: u.CarryAmount, other: (int)u.CarryKind, job: u.JobId));
                    u.CarryAmount = 0;
                    u.Phase = JobPhase.ToNode;
                    u.ClearPath();
                    ResetProgress(u);
                    return;
                }

                u.Phase = JobPhase.ToDrop;
                Follow(u, drop.Rect.CenterUnits, drop.Rect);
                return;
            }

            var node = NodeById(u.NodeId);
            if (node == null)
            {
                // 資源が尽きた：近くの行ける同じ種類の資源へ替える。無ければ、運んでいれば納めてから待機。
                node = ReachableNode(u, u.GatherKind, u.GatherCell, -1);
                if (node == null)
                {
                    if (u.CarryAmount > 0) { u.Phase = JobPhase.ToDrop; }
                    else { Finish(u); }
                    return;
                }

                u.NodeId = node.Id;
                u.GatherCell = node.Rect.CenterUnits;
                u.Phase = JobPhase.ToNode;
                u.ClearPath();
                ResetProgress(u);
            }

            if (u.Phase == JobPhase.Mining)
            {
                if (!InReach(u, node.Rect))
                {
                    u.Phase = JobPhase.ToNode;
                    return;
                }

                u.Timer--;
                if (u.Timer > 0) { return; }
                var take = Math.Min(Rules.CarryAmount, node.Amount);
                node.Amount -= take;
                u.CarryKind = node.Kind;
                u.CarryAmount = take;
                _events.Add(new GameEvent(GameEventKind.Mined, u.Side, unit: u.Id, target: node.Id, amount: take, other: (int)node.Kind, job: u.JobId));
                if (node.Amount == 0)
                {
                    _nodes.Remove(node);
                    _nodeById.Remove(node.Id);
                    Grid.Release(node.Rect, node.Id);
                    _events.Add(new GameEvent(GameEventKind.Depleted, u.Side, unit: u.Id, target: node.Id, other: (int)node.Kind));
                }

                u.Phase = JobPhase.ToDrop;
                u.ClearPath();
                ResetProgress(u);
                return;
            }

            if (InReach(u, node.Rect))
            {
                u.Phase = JobPhase.Mining;
                u.Timer = Rules.GatherTicks;
                u.ClearPath();
                return;
            }

            u.Phase = JobPhase.ToNode;
            Follow(u, node.Rect.CenterUnits, node.Rect);
            if (!Unreachable(u)) { return; }

            // 行けない資源：行ける別の同じ種類の資源へ替える。無ければ、運んでいれば納めに行き、運んでいなければ失敗で終える。
            var other = ReachableNode(u, node.Kind, node.Rect.CenterUnits, node.Id);
            if (other != null)
            {
                u.NodeId = other.Id;
                u.GatherCell = other.Rect.CenterUnits;
                u.ClearPath();
                ResetProgress(u);
                u.Repaths = 0;
                return;
            }

            if (u.CarryAmount > 0)
            {
                u.Phase = JobPhase.ToDrop;
                u.ClearPath();
                u.Repaths = 0;
                return;
            }

            Fail(u);
        }

        /// <summary>陣営から見たマスの番号（陣営 1 は 180 度回した番号。点対称の面で同点の決め方を陣営に依らせない、058）。</summary>
        public int Relative(int side, int x, int y) => side == 0 ? (y * Grid.Width) + x : ((Grid.Height - 1 - y) * Grid.Width) + (Grid.Width - 1 - x);

        private Building? NearestDrop(Unit u)
        {
            Building? best = null;
            long bestD = long.MaxValue;
            foreach (var b in _buildings)
            {
                if (b.Side != u.Side || b.Kind != BuildingKind.Base || !b.Complete || !b.Alive) { continue; }
                var d = b.Rect.DistanceSquared(u.Position);
                if (d < bestD)
                {
                    best = b;
                    bestD = d;
                }
            }

            return best;
        }

        /// <summary>
        /// <paramref name="from"/> から探す距離の中の同じ種類の資源を近い順（同じ距離は陣営から見たマスの順）にたどり、
        /// ユニットのマスから隣まで行ける最初の資源（<paramref name="exclude"/> を除く）。経路の探索は近い順に 6 つまで。
        /// </summary>
        private ResourceNode? ReachableNode(Unit u, ResourceKind kind, Vec2i from, int exclude)
        {
            var limit = (long)Rules.GatherSearchRange * Rules.GatherSearchRange;
            var candidates = new List<(long D, int R, ResourceNode N)>();
            foreach (var n in _nodes)
            {
                if (n.Kind != kind || n.Id == exclude) { continue; }
                var d = Vec2i.DistanceSquared(from, n.Rect.CenterUnits);
                if (d <= limit) { candidates.Add((d, Relative(u.Side, n.X, n.Y), n)); }
            }

            candidates.Sort((a, c) => a.D != c.D ? a.D.CompareTo(c.D) : a.R.CompareTo(c.R));
            var sx = IntMath.Clamp(Space.CellOf(u.Position.X), 0, Grid.Width - 1);
            var sy = IntMath.Clamp(Space.CellOf(u.Position.Y), 0, Grid.Height - 1);
            for (var i = 0; i < candidates.Count && i < 6; i++)
            {
                var n = candidates[i].N;
                PathSearches++;
                var ok = _finder.Find(Grid, sx, sy, PathGoal.Beside(n.Rect), _cells, out _, u.Side == 1);
                PathExpanded += _finder.Expanded;
                if (ok) { return n; }
            }

            return null;
        }

        private void ThinkBuild(Unit u)
        {
            if (u.SiteId >= 0)
            {
                ThinkResume(u);
                return;
            }

            var kind = u.Order.Building;
            var size = Rules.Size(kind);
            var rect = new CellRect(u.Order.CellX, u.Order.CellY, size, size);
            if (!InReach(u, rect))
            {
                u.Phase = JobPhase.ToSite;
                Follow(u, rect.CenterUnits, rect);
                if (Unreachable(u))
                {
                    // 行けない建設場所：払う前なので返す物もない。失敗を知らせて待機へ。
                    _events.Add(new GameEvent(GameEventKind.BuildFailed, u.Side, unit: u.Id, amount: (int)kind, rejection: Rejection.Unreachable, job: u.JobId));
                    Finish(u);
                }

                return;
            }

            // 着いた：同じ基礎がすでにあれば続きを建てる（2 回目は払わない）。
            if (SameFoundation(u.Side, kind, rect) is { } same)
            {
                u.SiteId = same.Id;
                ThinkResume(u);
                return;
            }

            var blocked = !Grid.IsFree(rect) ? Rejection.BadSite
                : EnemyOn(u.Side, rect) ? Rejection.Occupied
                : BuildingCount(u.Side) >= Rules.MaxBuildings ? Rejection.BuildingLimit
                : Rejection.None;
            if (blocked != Rejection.None)
            {
                _events.Add(new GameEvent(GameEventKind.BuildFailed, u.Side, unit: u.Id, amount: (int)kind, rejection: blocked, job: u.JobId));
                Finish(u);
                return;
            }

            var cost = Rules.CostOf(kind);
            if (!_treasury[u.Side].TrySpend(cost))
            {
                _events.Add(new GameEvent(GameEventKind.BuildFailed, u.Side, unit: u.Id, amount: (int)kind, rejection: Rejection.NotEnoughResources, job: u.JobId));
                Finish(u);
                return;
            }

            var b = AddBuilding(u.Side, kind, rect.X, rect.Y, false);
            Eject(rect);
            _events.Add(new GameEvent(GameEventKind.FoundationPlaced, u.Side, unit: u.Id, target: b.Id, amount: cost.Ore, other: cost.Wood, job: u.JobId));
            u.SiteId = b.Id;
            ThinkResume(u);
        }

        private void ThinkResume(Unit u)
        {
            var site = BuildingById(u.SiteId);
            if (site == null || site.Complete || site.Side != u.Side)
            {
                Finish(u);
                return;
            }

            if (!InReach(u, site.Rect))
            {
                u.Phase = JobPhase.ToSite;
                Follow(u, site.Rect.CenterUnits, site.Rect);

                // 行けない基礎：基礎は残し、作業員を待機へ（ほかの作業員に回せる）。
                if (Unreachable(u)) { Fail(u); }
                return;
            }

            u.Phase = JobPhase.Constructing;
            u.ClearPath();
            site.Builders++;
        }

        /// <summary>基礎を置いた矩形に重なるユニットを外へ出す。</summary>
        /// <summary>
        /// 基礎を置いた矩形に重なる（自分の陣営の）ユニットを外へ出す。最も近い辺の外へ押し、壁で解決しても通れないマスに中心が入る
        /// （建物と岩に挟まれた狭い所）なら、矩形の周りの最も近い通れるマスの中心へ移す。
        /// </summary>
        private void Eject(CellRect rect)
        {
            foreach (var u in _units)
            {
                var r = Rules.Radius(u.Kind);
                if (rect.DistanceSquared(u.Position) >= (long)r * r) { continue; }
                var p = Steering.ResolveWalls(Grid, Steering.PushOut(u.Position, r, rect), r);
                if (!Grid.Passable(Space.CellOf(p.X), Space.CellOf(p.Y)) || rect.DistanceSquared(p) < (long)r * r) { p = NearestOpenCell(rect, u.Position) ?? p; }
                u.Position = p;
                u.PreviousPosition = p;
            }
        }

        /// <summary>矩形の周り（1〜4 マス外）の通れるマスのうち、点に最も近いマスの中心。</summary>
        private Vec2i? NearestOpenCell(CellRect rect, Vec2i from)
        {
            Vec2i? best = null;
            long bestD = long.MaxValue;
            for (var ring = 1; ring <= 4 && best == null; ring++)
            {
                for (var y = rect.Y - ring; y < rect.Top + ring; y++)
                {
                    for (var x = rect.X - ring; x < rect.Right + ring; x++)
                    {
                        if (rect.Chebyshev(x, y) != ring || !Grid.Passable(x, y)) { continue; }
                        var c = Space.Center(x, y);
                        var d = Vec2i.DistanceSquared(c, from);
                        if (d < bestD)
                        {
                            best = c;
                            bestD = d;
                        }
                    }
                }
            }

            return best;
        }

        private static void ResetProgress(Unit u)
        {
            u.BestDistance = int.MaxValue;
            u.StuckTicks = 0;
        }

        // ---- 経路 ----

        /// <summary>目標（点、または矩形の隣）への経路に沿って動く。格子の版・目標が変わっていれば引き直す。</summary>
        private void Follow(Unit u, Vec2i goal, CellRect? rect)
        {
            var isRect = rect.HasValue;
            var stale = u.PathVersion != Grid.Version || u.PathToRect != isRect
                || (isRect ? u.PathRect != rect!.Value : Vec2i.DistanceSquared(u.PathGoal, goal) > (long)Space.Cell * Space.Cell);
            if (stale) { Repath(u, goal, rect); }
            u.Moving = true;
        }

        private void Repath(Unit u, Vec2i goal, CellRect? rect)
        {
            var sx = IntMath.Clamp(Space.CellOf(u.Position.X), 0, Grid.Width - 1);
            var sy = IntMath.Clamp(Space.CellOf(u.Position.Y), 0, Grid.Height - 1);
            var gx = IntMath.Clamp(Space.CellOf(goal.X), 0, Grid.Width - 1);
            var gy = IntMath.Clamp(Space.CellOf(goal.Y), 0, Grid.Height - 1);
            var g = rect is { } rr ? PathGoal.Beside(rr) : PathGoal.Cell(gx, gy);
            var reached = _finder.Find(Grid, sx, sy, g, _cells, out _, u.Side == 1);
            PathSearches++;
            PathExpanded += _finder.Expanded;
            var lastIndex = _cells.Count > 0 ? _cells[_cells.Count - 1] : Grid.Index(sx, sy);
            var lx = lastIndex % Grid.Width;
            var ly = lastIndex / Grid.Width;
            Vec2i final;
            if (rect is { } r)
            {
                final = Approach(lx, ly, r, Rules.Radius(u.Kind));
            }
            else if (reached)
            {
                final = goal;
            }
            else
            {
                final = _cells.Count > 0 ? Space.Center(lx, ly) : u.Position;
            }

            PathSmoother.Build(Grid, u.Position, _cells, final, Rules.Radius(u.Kind), u.PathPoints);
            u.PathIndex = 0;
            u.PathVersion = Grid.Version;
            u.PathReached = reached;
            u.PathGoal = goal;
            u.PathToRect = rect.HasValue;
            u.PathRect = rect ?? default;
        }

        /// <summary>矩形の隣のマスの中で、矩形の側へ寄せた点（体が隣のマスに収まる範囲）。</summary>
        private static Vec2i Approach(int x, int y, CellRect rect, int radius)
        {
            var c = Space.Center(x, y);
            var shift = Space.Half - radius - 8;
            var dx = x < rect.X ? shift : x >= rect.Right ? -shift : 0;
            var dy = y < rect.Y ? shift : y >= rect.Top ? -shift : 0;
            return new Vec2i(c.X + dx, c.Y + dy);
        }

        // ---- 移動と押し合い ----

        private void BuildSpatial()
        {
            if (_positions.Length < _units.Count)
            {
                _positions = new Vec2i[_units.Count * 2];
                _push = new Vec2i[_units.Count * 2];
            }

            for (var i = 0; i < _units.Count; i++) { _positions[i] = _units[i].Position; }
            _spatial.Build(_positions, _units.Count);
        }

        private void Move()
        {
            // 1. 経路に沿って進む。
            foreach (var u in _units)
            {
                if (!u.Moving) { continue; }
                var start = u.Position;
                var p = start;
                var index = u.PathIndex;
                var remaining = Rules.Speed(u.Kind);
                while (remaining > 0 && u.PathIndex < u.PathPoints.Count)
                {
                    var wp = u.PathPoints[u.PathIndex];
                    var d = Space.Distance(p, wp);
                    if (d <= remaining)
                    {
                        p = wp;
                        remaining -= d;
                        u.PathIndex++;
                    }
                    else
                    {
                        p = Steering.Toward(p, wp, remaining);
                        remaining = 0;
                    }
                }

                // 止まっているユニットへ踏み込む一歩なら、脇へそらす（押して運ばない）。そらした Tick は経路の点に着いていない。
                if (Deflect(u, start, p) is { } turned)
                {
                    p = turned;
                    u.PathIndex = index;
                }

                u.Position = Steering.ResolveWalls(Grid, p, Rules.Radius(u.Kind));
                if (u.Position != start) { u.Facing = u.Position - start; }
            }

            // 2. 重なりを押し離す（全ての組の押しを集めてから一度に当てる。順序に依らない）。
            BuildSpatial();
            for (var i = 0; i < _units.Count; i++) { _push[i] = Vec2i.Zero; }
            var range = _maxRadius * 2;
            for (var i = 0; i < _units.Count; i++)
            {
                var a = _units[i];
                var ra = Rules.Radius(a.Kind);
                var wa = a.Moving ? 1 : 3;
                _spatial.Range(a.Position, range, out var x0, out var x1, out var y0, out var y1);
                for (var y = y0; y <= y1; y++)
                {
                    for (var x = x0; x <= x1; x++)
                    {
                        for (var j = _spatial.First(x, y); j >= 0; j = _spatial.Next(j))
                        {
                            if (j <= i) { continue; }
                            var b = _units[j];
                            var sum = ra + Rules.Radius(b.Kind);
                            var d = b.Position - a.Position;
                            var d2 = d.LengthSquared;
                            if (d2 >= (long)sum * sum) { continue; }
                            var dist = (int)IntMath.Sqrt(d2);
                            var overlap = sum - dist;
                            if (d.IsZero) { d = new Vec2i(a.Side == 0 ? 1 : -1, 0); }
                            var wb = b.Moving ? 1 : 3;
                            var total = Math.Max(1, overlap / 2);
                            var pa = (int)((long)total * wb / (wa + wb));
                            var pb = total - pa;
                            _push[i] -= IntMath.Scale(d, pa);
                            _push[j] += IntMath.Scale(d, pb);
                        }
                    }
                }
            }

            for (var i = 0; i < _units.Count; i++)
            {
                if (_push[i].IsZero) { continue; }
                var u = _units[i];
                var r = Rules.Radius(u.Kind);
                u.Position = Steering.ResolveWalls(Grid, u.Position + Steering.Limit(_push[i], r / 2), r);
            }

            // 3. 詰まり：目標へ近づけない Tick が続いたら経路を引き直す（移動の指示は、近いか回数を超えたらその場で着く）。
            foreach (var u in _units)
            {
                if (!u.Moving || u.Phase == JobPhase.Chasing) { continue; }
                var d = u.PathToRect ? (int)IntMath.Sqrt(u.PathRect.DistanceSquared(u.Position)) : Space.Distance(u.Position, u.PathGoal);
                if (d + (Rules.Speed(u.Kind) / 4) < u.BestDistance || u.BestDistance == int.MaxValue)
                {
                    u.BestDistance = d;
                    u.StuckTicks = 0;
                    continue;
                }

                u.StuckTicks++;
                if (u.StuckTicks < Rules.StuckTicks) { continue; }
                u.StuckTicks = 0;
                u.BestDistance = d;
                u.Repaths++;
                var walking = u.Order.Kind is OrderKind.Move or OrderKind.AttackMove;
                if (walking && (d <= 2 * Space.Cell || u.Repaths > Rules.StuckRepaths))
                {
                    // 次の判断で着く。
                    u.PathIndex = u.PathPoints.Count;
                    u.PathVersion = Grid.Version;
                    continue;
                }

                u.PathVersion = -1;
            }
        }

        /// <summary>
        /// 一歩（<paramref name="from"/> → <paramref name="to"/>）が止まっているユニットに近づいて重なるなら、45 度・90 度ずつ回した一歩のうち重ならない最初の一歩を返す。
        /// 相手が進む向きの左にいれば右へ、右にいれば左へ先に回す（向きの判定は回転に依らないので、点対称の場面で両陣営が同じに動く）。
        /// どれも重なれば null（押し合いに任せる）。
        /// </summary>
        private Vec2i? Deflect(Unit u, Vec2i from, Vec2i to)
        {
            var step = to - from;
            if (step.IsZero) { return null; }
            var blocker = Blocking(u, from, to);
            if (blocker == null) { return null; }
            var rel = blocker.Position - from;
            var cross = ((long)step.X * rel.Y) - ((long)step.Y * rel.X);
            var right = cross > 0 || (cross == 0 && u.Id % 2 == 0);
            var len = Space.Distance(from, to);
            Vec2i R45(Vec2i v, bool cw) => cw ? new Vec2i(v.X + v.Y, v.Y - v.X) : new Vec2i(v.X - v.Y, v.X + v.Y);
            Vec2i R90(Vec2i v, bool cw) => cw ? new Vec2i(v.Y, -v.X) : new Vec2i(-v.Y, v.X);
            var candidates = new[] { R45(step, right), R45(step, !right), R90(step, right), R90(step, !right) };
            foreach (var c in candidates)
            {
                var next = from + IntMath.Scale(c, len);
                if (!Grid.Passable(Space.CellOf(next.X), Space.CellOf(next.Y))) { continue; }
                if (Blocking(u, from, next) == null) { return next; }
            }

            return null;
        }

        /// <summary>一歩の先で、近づきながら重なる止まっているユニット（最も近い者）。</summary>
        private Unit? Blocking(Unit u, Vec2i from, Vec2i to)
        {
            var r = Rules.Radius(u.Kind);
            Unit? best = null;
            long bestD = long.MaxValue;
            _spatial.Range(to, r + _maxRadius, out var x0, out var x1, out var y0, out var y1);
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    for (var i = _spatial.First(x, y); i >= 0; i = _spatial.Next(i))
                    {
                        var o = _units[i];
                        if (o == u || o.Moving) { continue; }
                        long sum = r + Rules.Radius(o.Kind);
                        var after = Vec2i.DistanceSquared(to, o.Position);
                        if (after >= sum * sum || after >= Vec2i.DistanceSquared(from, o.Position)) { continue; }
                        if (after < bestD || (after == bestD && o.Id < best!.Id))
                        {
                            best = o;
                            bestD = after;
                        }
                    }
                }
            }

            return best;
        }

        // ---- 攻撃 ----

        private void Combat()
        {
            foreach (var u in _units)
            {
                if (u.Cooldown > 0) { u.Cooldown--; }
            }

            // この段の始めに生きていた全員が攻撃する（同じ Tick の相討ちが、処理の順序に依らない）。
            foreach (var u in _units)
            {
                if (u.Phase != JobPhase.Attacking || u.Cooldown > 0) { continue; }
                Foe? target = null;
                if (UnitById(u.TargetId) is { } t && t.Side != u.Side) { target = new Foe(t, null); }
                else if (BuildingById(u.TargetId) is { } b && b.Side != u.Side) { target = new Foe(null, b); }
                if (target is not { } f || !InRange(u, f)) { continue; }
                var damage = f.Unit != null ? Rules.Damage(u.Kind) : Rules.BuildingDamage(u.Kind);
                if (f.Unit != null) { f.Unit.Hp -= damage; }
                else { f.Building!.Hp -= damage; }
                u.Cooldown = Rules.Cooldown(u.Kind);
                _events.Add(new GameEvent(GameEventKind.Attacked, u.Side, unit: u.Id, target: f.Id, amount: damage, job: u.JobId));
            }
        }

        // ---- 建設 ----

        private void Construct()
        {
            foreach (var b in _buildings)
            {
                if (b.Complete || b.Builders == 0 || !b.Alive) { continue; }
                var total = Rules.BuildTicks(b.Kind);
                var start = FoundationHp(b.Kind);
                var gain = Rules.MaxHp(b.Kind) - start;
                var before = (long)gain * b.Progress / total;
                b.Progress++;
                var after = (long)gain * b.Progress / total;
                b.Hp = (int)Math.Min(Rules.MaxHp(b.Kind), b.Hp + (after - before));
                if (b.Progress >= total)
                {
                    b.Complete = true;
                    _events.Add(new GameEvent(GameEventKind.Completed, b.Side, target: b.Id, amount: (int)b.Kind));
                }
            }
        }

        // ---- 除去と勝敗 ----

        private void RemoveDead()
        {
            for (var i = 0; i < _units.Count; i++)
            {
                var u = _units[i];
                if (u.Alive) { continue; }
                if (u.CarryAmount > 0)
                {
                    if (u.CarryKind == ResourceKind.Ore) { LostOre += u.CarryAmount; }
                    else { LostWood += u.CarryAmount; }
                }

                _events.Add(new GameEvent(GameEventKind.UnitKilled, u.Side, unit: u.Id, amount: (int)u.Kind));
                _unitById.Remove(u.Id);
            }

            _units.RemoveAll(u => !u.Alive);
            for (var i = _buildings.Count - 1; i >= 0; i--)
            {
                var b = _buildings[i];
                if (b.Alive) { continue; }
                _events.Add(new GameEvent(GameEventKind.BuildingDestroyed, b.Side, target: b.Id, amount: (int)b.Kind));
                RemoveBuilding(b);
            }
        }

        private void Judge()
        {
            var alive = new bool[Sides];
            foreach (var b in _buildings)
            {
                if (b.Kind == BuildingKind.Base && b.Alive) { alive[b.Side] = true; }
            }

            if (alive[0] && alive[1]) { return; }
            IsOver = true;
            Winner = alive[0] ? 0 : alive[1] ? 1 : -1;
            _events.Add(new GameEvent(GameEventKind.GameOver, Winner));
        }

        // ================================================================
        // 照合
        // ================================================================

        /// <summary>以後の動きを決める全ての状態のハッシュ。</summary>
        public uint Hash()
        {
            var h = StateHash.Start();
            Rules.MixInto(ref h);
            h.Mix(Seed);
            h.Mix(Tick);
            h.Mix(IsOver);
            h.Mix(Winner);
            h.Mix(_nextId);
            h.Mix(_nextJob);
            h.Mix(_nextEntry);
            h.Mix(LostOre);
            h.Mix(LostWood);
            Grid.MixInto(ref h);
            foreach (var t in _treasury) { t.MixInto(ref h); }
            h.Mix(_units.Count);
            foreach (var u in _units) { u.MixInto(ref h); }
            h.Mix(_buildings.Count);
            foreach (var b in _buildings) { b.MixInto(ref h); }
            h.Mix(_nodes.Count);
            foreach (var n in _nodes) { n.MixInto(ref h); }
            return h.Value;
        }
    }
}
