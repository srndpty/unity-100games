using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 試合。命令（<see cref="Apply"/>）はいつでも受け付け（試合が終わるまで）、1 Tick（<see cref="Step"/>）は
    /// 移動 → 採集 → 環境（火・たいまつ・再生）→ 体（空腹・闇・回復）→ 勝敗 の順に進める。
    /// 乱数は試合のシードから用途ごとに派生した系列（実の茂みの実る数）だけ。
    /// </summary>
    public sealed partial class SurvivalRun : ISolidGrid
    {
        private const int Tile = Units.Tile;

        private readonly NodeKind[] _node;
        private readonly bool[] _ready;
        private readonly bool[] _stump;
        private readonly long[] _regrowAt;
        private readonly int[] _amount;
        private readonly FireKind[] _fire;
        private readonly int[] _fuel;
        private readonly List<int> _fireCells;
        private readonly ReadOnlyCollection<int> _fireCellsView;
        private readonly List<SurvivalEvent> _events = new();
        private readonly ReadOnlyCollection<SurvivalEvent> _eventsView;
        private readonly RandomSeries _berryRng;
        private Box _player;
        private int _moveX;
        private int _moveY;
        private int _gatherCell = -1;
        private int _gatherProgress;
        private int _starveTicks;
        private int _regenTicks;

        public SurvivalRun(SurvivalRules rules, int seed)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Seed = seed;
            var map = rules.Map;
            var n = map.CellCount;
            _node = new NodeKind[n];
            _ready = new bool[n];
            _stump = new bool[n];
            _regrowAt = new long[n];
            _amount = new int[n];
            _fire = new FireKind[n];
            _fuel = new int[n];
            _fireCells = new List<int>();
            _fireCellsView = _fireCells.AsReadOnly();
            _eventsView = _events.AsReadOnly();
            _berryRng = RandomSeries.Derive(seed, 0, 1);
            for (var c = 0; c < n; c++)
            {
                _node[c] = map.InitialNode(c);
                _ready[c] = _node[c] != NodeKind.None;
                _regrowAt[c] = -1;
                if (_node[c] == NodeKind.BerryBush) { _amount[c] = NextBerries(); }
            }

            var size = rules.PlayerSize;
            _player = new Box((map.X(map.Start) * Tile) + ((Tile - size) / 2), (map.Y(map.Start) * Tile) + ((Tile - size) / 2), size, size);
            Facing = Facing.Down;
            Inventory = new Inventory(rules.Slots);
            Health = rules.HealthMax;
            Hunger = rules.HungerMax;
            Ledger = new Ledger();
        }

        private SurvivalRun(SurvivalRun o)
        {
            Rules = o.Rules;
            Seed = o.Seed;
            Tick = o.Tick;
            Result = o.Result;
            Cause = o.Cause;
            _node = (NodeKind[])o._node.Clone();
            _ready = (bool[])o._ready.Clone();
            _stump = (bool[])o._stump.Clone();
            _regrowAt = (long[])o._regrowAt.Clone();
            _amount = (int[])o._amount.Clone();
            _fire = (FireKind[])o._fire.Clone();
            _fuel = (int[])o._fuel.Clone();
            _fireCells = new List<int>(o._fireCells);
            _fireCellsView = _fireCells.AsReadOnly();
            _events.AddRange(o._events);
            _eventsView = _events.AsReadOnly();
            _berryRng = o._berryRng.Clone();
            _player = o._player;
            _moveX = o._moveX;
            _moveY = o._moveY;
            _gatherCell = o._gatherCell;
            _gatherProgress = o._gatherProgress;
            _starveTicks = o._starveTicks;
            _regenTicks = o._regenTicks;
            Facing = o.Facing;
            Inventory = o.Inventory.Clone();
            Health = o.Health;
            Hunger = o.Hunger;
            DarkTicks = o.DarkTicks;
            TorchFuel = o.TorchFuel;
            LightingVersion = o.LightingVersion;
            HasBackpack = o.HasBackpack;
            Ledger = o.Ledger.Clone();
        }

        public SurvivalRules Rules { get; }
        public int Seed { get; }

        /// <summary>次に進める Tick（0 から）。</summary>
        public long Tick { get; private set; }

        public RunResult Result { get; private set; }
        public LossCause Cause { get; private set; }
        public bool Finished => Result != RunResult.Playing;

        /// <summary>星（負け・途中は 0）：勝って 1、闇の被害なしで ＋1、体力が <see cref="SurvivalRules.ThreeStarHealth"/> 以上で ＋1。</summary>
        public int Stars => Result != RunResult.Won ? 0 : 1 + (Ledger.DarkDamage == 0 ? 1 : 0) + (Health >= Rules.ThreeStarHealth ? 1 : 0);

        public DayPhase Phase => Rules.PhaseAt(Math.Min(Tick, Rules.TotalTicks - 1));
        public int Day => Rules.DayAt(Math.Min(Tick, Rules.TotalTicks - 1));
        public int TimeOfDay => Rules.TimeOfDay(Math.Min(Tick, Rules.TotalTicks - 1));

        public Box Player => _player;
        public Vec2i PlayerCenter => new(_player.X + (_player.Width / 2), _player.Y + (_player.Height / 2));
        public Facing Facing { get; private set; }
        public int MoveX => _moveX;
        public int MoveY => _moveY;

        public Inventory Inventory { get; }
        public int Health { get; private set; }
        public int Hunger { get; private set; }

        /// <summary>夜に明かりの外にいる Tick の連続（明かりに入るか夜でなければ 0）。</summary>
        public int DarkTicks { get; private set; }

        /// <summary>手に持ったたいまつの残りの Tick（持っていなければ 0）。</summary>
        public int TorchFuel { get; private set; }

        /// <summary>
        /// 命令で明かりが変わった回数（火を置く・くべる・たいまつを灯す）。Tick の間に明かりを変える命令があるので、闇の描画は Tick とこの版の両方で塗り直しを決める。
        /// Tick の中の変化（燃料が減る・尽きる・プレイヤーが動く）は Tick で分かるので数えない。以後の動きを決めないのでハッシュには混ぜない。
        /// </summary>
        public int LightingVersion { get; private set; }

        public bool HasBackpack { get; private set; }
        public Ledger Ledger { get; }

        /// <summary>この Tick（と直前の命令）で起きた出来事。次の <see cref="Step"/> の始めに消える。</summary>
        public IReadOnlyList<SurvivalEvent> Events => _eventsView;

        /// <summary>採っている採集物のマス（採っていなければ -1）。</summary>
        public int GatherCell => _gatherCell;

        public int GatherProgress => _gatherProgress;

        /// <summary>採っている物の採集の Tick（採っていなければ 0）。</summary>
        public int GatherTotal => _gatherCell < 0 ? 0 : Rules.GatherTicks(_node[_gatherCell]);

        /// <summary>置いた火のマス（置いた順）。</summary>
        public IReadOnlyList<int> FireCells => _fireCellsView;

        public SurvivalRun Clone() => new(this);

        // ---- 地図の問い合わせ ----

        /// <summary>今ある採集物（切った木・割った大岩・拾った小石は None）。</summary>
        public NodeKind NodeAt(int cell) => _node[cell];

        /// <summary>今採れるか（再生を待つ茂みは false）。</summary>
        public bool NodeReady(int cell) => _node[cell] != NodeKind.None && _ready[cell];

        /// <summary>切り株（描画用）。</summary>
        public bool Stump(int cell) => _stump[cell];

        /// <summary>再生を待つ物が戻る Tick（待っていなければ -1）。</summary>
        public long RegrowAt(int cell) => _regrowAt[cell];

        /// <summary>実の茂みに実っている数。</summary>
        public int BerriesAt(int cell) => _node[cell] == NodeKind.BerryBush && _ready[cell] ? _amount[cell] : 0;

        public FireKind FireAt(int cell) => _fire[cell];

        public int FuelAt(int cell) => _fuel[cell];

        public static Vec2i CellCenter(SurvivalMap map, int cell) => new((map.X(cell) * Tile) + (Tile / 2), (map.Y(cell) * Tile) + (Tile / 2));

        /// <summary>地形の固体：地図の外・水・木・大岩・火。</summary>
        public bool IsSolid(int column, int row)
        {
            var map = Rules.Map;
            if (!map.InMap(column, row)) { return true; }
            var c = map.Cell(column, row);
            return map.Water(c) || Kinds.IsSolidNode(_node[c]) || _fire[c] != FireKind.None;
        }

        /// <summary>前のマス：中心から向きへ（箱の半分 ＋ 手の届く距離）進んだ点を含むマス。地図の外なら -1。</summary>
        public int FrontCell
        {
            get
            {
                var c = PlayerCenter;
                var d = (Rules.PlayerSize / 2) + Rules.C.Reach;
                var (fx, fy) = Facing switch
                {
                    Facing.Up => (0, d),
                    Facing.Down => (0, -d),
                    Facing.Left => (-d, 0),
                    _ => (d, 0),
                };
                return CellOf(c.X + fx, c.Y + fy);
            }
        }

        /// <summary>足元のマス（中心を含むマス）。</summary>
        public int OwnCell => CellOf(PlayerCenter.X, PlayerCenter.Y);

        private int CellOf(int x, int y)
        {
            var cx = Units.FloorDiv(x, Tile);
            var cy = Units.FloorDiv(y, Tile);
            return Rules.Map.InMap(cx, cy) ? Rules.Map.Cell(cx, cy) : -1;
        }

        /// <summary>E で採る対象：前のマスに採れる物があればそれ、なければ足元（-1 なら何もない）。</summary>
        public int GatherTarget
        {
            get
            {
                var front = FrontCell;
                if (front >= 0 && NodeReady(front)) { return front; }
                var own = OwnCell;
                return own >= 0 && NodeReady(own) ? own : -1;
            }
        }

        /// <summary>点が明るいか：燃えている火の半径の中か、手に持ったたいまつの半径の中（距離の 2 乗で比べる）。</summary>
        public bool IsLit(Vec2i point)
        {
            foreach (var c in _fireCells)
            {
                var r = (long)Rules.FireRadius(_fire[c], _fuel[c]);
                if (r > 0 && Vec2i.DistanceSquared(point, CellCenter(Rules.Map, c)) <= r * r) { return true; }
            }

            if (TorchFuel > 0)
            {
                var r = (long)Rules.TorchRadius;
                if (Vec2i.DistanceSquared(point, PlayerCenter) <= r * r) { return true; }
            }

            return false;
        }

        /// <summary>手の届く火（<see cref="SurvivalConfig.FireReach"/> 以内）のうち一番近いもの。同じ距離なら置いた順。燃えている火だけなら <paramref name="burningOnly"/>。なければ -1。</summary>
        public int NearestFire(bool burningOnly)
        {
            var best = -1;
            var bestD = long.MaxValue;
            var reach = (long)Rules.FireReach;
            var center = PlayerCenter;
            foreach (var c in _fireCells)
            {
                if (burningOnly && _fuel[c] <= 0) { continue; }
                var d = Vec2i.DistanceSquared(center, CellCenter(Rules.Map, c));
                if (d <= reach * reach && d < bestD)
                {
                    best = c;
                    bestD = d;
                }
            }

            return best;
        }

        /// <summary>くべる先：手の届く火のうち燃料が上限でない一番近いもの（消えた火を含む。同じ距離なら置いた順）。なければ -1。</summary>
        public int FeedTarget()
        {
            var best = -1;
            var bestD = long.MaxValue;
            var reach = (long)Rules.FireReach;
            var center = PlayerCenter;
            foreach (var c in _fireCells)
            {
                if (_fuel[c] >= Rules.FireMaxFuel(_fire[c])) { continue; }
                var d = Vec2i.DistanceSquared(center, CellCenter(Rules.Map, c));
                if (d <= reach * reach && d < bestD)
                {
                    best = c;
                    bestD = d;
                }
            }

            return best;
        }

        /// <summary>前のマスに火を置けるか（地図の中・水でない・採集物も切り株以外の物もない・火がない・自分の体と重ならない）。</summary>
        public bool CanPlaceFront
        {
            get
            {
                var c = FrontCell;
                if (c < 0) { return false; }
                var map = Rules.Map;
                if (map.Water(c) || _node[c] != NodeKind.None || _fire[c] != FireKind.None) { return false; }
                var box = new Box(map.X(c) * Tile, map.Y(c) * Tile, Tile, Tile);
                return !box.Overlaps(_player);
            }
        }

        /// <summary>品目ごとの保存則と不変条件の破れ（空なら正しい）。</summary>
        public IReadOnlyList<string> Violations()
        {
            var e = new List<string>();
            Inventory.Violations(Rules, e);
            for (var i = 1; i < Kinds.ItemSlots; i++)
            {
                var item = (ItemKind)i;
                var held = Inventory.Total(item);
                if (Ledger.Produced(item) != Ledger.Consumed(item) + held)
                {
                    e.Add($"{item}：生まれた {Ledger.Produced(item)} ≠ 消費 {Ledger.Consumed(item)} ＋ 所持 {held}");
                }
            }

            if (Health < 0 || Health > Rules.HealthMax) { e.Add($"体力 {Health} が範囲外"); }
            if (Hunger < 0 || Hunger > Rules.HungerMax) { e.Add($"空腹 {Hunger} が範囲外"); }
            if (TorchFuel < 0 || TorchFuel > Rules.TorchTicks) { e.Add($"たいまつ {TorchFuel} が範囲外"); }
            if (Inventory.SlotCount != Rules.Slots + (HasBackpack ? Rules.BackpackSlots : 0)) { e.Add("枠の数が背負い袋と合わない"); }
            foreach (var c in _fireCells)
            {
                if (!Kinds.IsFire(_fire[c]) || _fuel[c] < 0 || _fuel[c] > Rules.FireMaxFuel(_fire[c])) { e.Add($"火 {c} の燃料 {_fuel[c]} が範囲外"); }
            }

            if (SolidQuery.Overlaps(this, _player)) { e.Add("プレイヤーが固体に重なっている"); }
            if (_gatherCell >= 0 && !NodeReady(_gatherCell)) { e.Add($"採っているマス {_gatherCell} に採れる物がない"); }
            return e;
        }

        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Seed);
            h.Mix(Tick);
            h.Mix((int)Result);
            h.Mix((int)Cause);
            h.Mix(_berryRng.State);
            h.Mix(_player.X);
            h.Mix(_player.Y);
            h.Mix((int)Facing);
            h.Mix(_moveX);
            h.Mix(_moveY);
            h.Mix(_gatherCell);
            h.Mix(_gatherProgress);
            h.Mix(_starveTicks);
            h.Mix(_regenTicks);
            h.Mix(Health);
            h.Mix(Hunger);
            h.Mix(DarkTicks);
            h.Mix(TorchFuel);
            h.Mix(HasBackpack);
            Inventory.Mix(ref h);
            for (var c = 0; c < _node.Length; c++)
            {
                h.Mix((int)_node[c]);
                h.Mix(_ready[c]);
                h.Mix(_stump[c]);
                h.Mix(_regrowAt[c]);
                h.Mix(_amount[c]);
                h.Mix((int)_fire[c]);
                h.Mix(_fuel[c]);
            }

            h.Mix(_fireCells.Count);
            foreach (var c in _fireCells) { h.Mix(c); }
            Ledger.Mix(ref h);
            return h.Value;
        }

        // ---- 命令 ----

        /// <summary>歩く向きを決める（-1・0・1）。<see cref="Step"/> で効く。試合が終わっていれば false。</summary>
        public bool SetMove(int dx, int dy)
        {
            if (Finished || dx < -1 || dx > 1 || dy < -1 || dy > 1) { return false; }
            _moveX = dx;
            _moveY = dy;
            return true;
        }

        /// <summary>命令を受け付けるかだけを返す（状態は変えない）。</summary>
        public Outcome Check(SurvivalCommand command)
        {
            if (Finished) { return Outcome.Fail(Reject.Finished); }
            switch (command.Kind)
            {
                case CommandKind.Gather:
                    return CheckGather(out _, out _);
                case CommandKind.Craft:
                    return CheckCraft(command.Index, out _);
                case CommandKind.Use:
                    return CheckUse(command, out _);
                case CommandKind.Discard:
                    {
                        var slotCheck = CheckSlot(command);
                        return slotCheck != Reject.None ? Outcome.Fail(slotCheck) : Outcome.Ok;
                    }

                default:
                    return Outcome.Fail(Reject.BadCommand);
            }
        }

        /// <summary>命令を当てる。拒否なら何も変えない。</summary>
        public Outcome Apply(SurvivalCommand command)
        {
            var check = Check(command);
            if (!check.Accepted) { return check; }
            switch (command.Kind)
            {
                case CommandKind.Gather:
                    {
                        CheckGather(out var cell, out _);
                        StopGather();
                        _gatherCell = cell;
                        _gatherProgress = 0;
                        Emit(SurvivalEventKind.GatherStarted, cell, Kinds.YieldOf(_node[cell]), 0);
                        break;
                    }

                case CommandKind.Craft:
                    StopGather();
                    ApplyCraft(Rules.Recipes[command.Index]);
                    break;
                case CommandKind.Use:
                    StopGather();
                    ApplyUse(command);
                    break;
                case CommandKind.Discard:
                    {
                        StopGather();
                        var item = Inventory.ItemAt(command.Index);
                        Commit(new Transaction().Remove(item, 1, command.Index));
                        Ledger.Consume(item, 1);
                        Emit(SurvivalEventKind.Discarded, -1, item, 1);
                        break;
                    }
            }

            return Outcome.Ok;
        }

        private Outcome CheckGather(out int cell, out Transaction yield)
        {
            cell = GatherTarget;
            yield = new Transaction();
            if (cell < 0) { return Outcome.Fail(Reject.NothingHere); }
            var node = _node[cell];
            var tool = Kinds.ToolFor(node);
            if (tool != ItemKind.None && Inventory.Total(tool) == 0) { return Outcome.Fail(Reject.NeedsTool); }
            if (cell == _gatherCell) { return Outcome.Fail(Reject.AlreadyGathering); }
            yield = YieldOf(cell);
            var r = Inventory.Check(yield, Rules);
            return r == Reject.None ? Outcome.Ok : Outcome.Fail(r);
        }

        private Transaction YieldOf(int cell)
        {
            var node = _node[cell];
            var count = node == NodeKind.BerryBush ? _amount[cell] : Rules.GatherYield(node);
            return new Transaction().Add(Kinds.YieldOf(node), count);
        }

        /// <summary>
        /// レシピの検証。理由の順：未知 → もう持っている → 材料不足 → 火の近くでない → 前に置けない → 入らない。
        /// 「入らない」は材料を取り除いた後の所持品に完成品を加えて判定する（背負い袋は枠を増やした後）。
        /// </summary>
        private Outcome CheckCraft(int index, out Transaction transaction)
        {
            transaction = new Transaction();
            if (index < 0 || index >= Rules.Recipes.Count) { return Outcome.Fail(Reject.UnknownRecipe); }
            var recipe = Rules.Recipes[index];
            if (recipe.Output == RecipeOutput.Backpack && HasBackpack) { return Outcome.Fail(Reject.AlreadyOwned); }
            foreach (var (item, count) in recipe.Inputs)
            {
                if (Inventory.Total(item) < count) { return Outcome.Fail(Reject.MissingInput); }
                transaction.Remove(item, count);
            }

            if (recipe.NeedsFire && NearestFire(true) < 0) { return Outcome.Fail(Reject.NeedsFire); }
            if (recipe.Output == RecipeOutput.Fire && !CanPlaceFront) { return Outcome.Fail(Reject.FrontBlocked); }
            if (recipe.Output == RecipeOutput.Item) { transaction.Add(recipe.Item, recipe.Count); }
            if (recipe.Output == RecipeOutput.Backpack) { transaction.GrowSlots(Rules.BackpackSlots); }
            var r = Inventory.Check(transaction, Rules);
            return r == Reject.None ? Outcome.Ok : Outcome.Fail(r);
        }

        private void ApplyCraft(Recipe recipe)
        {
            CheckCraft(recipe.Index, out var t);
            Commit(t);
            foreach (var (item, count) in recipe.Inputs) { Ledger.Consume(item, count); }
            Ledger.CountCraft(recipe.Index);
            switch (recipe.Output)
            {
                case RecipeOutput.Item:
                    Ledger.Produce(recipe.Item, recipe.Count);
                    break;
                case RecipeOutput.Fire:
                    {
                        var c = FrontCell;
                        _fire[c] = recipe.Fire;
                        _fuel[c] = Rules.FireStartFuel(recipe.Fire);
                        _fireCells.Add(c);
                        LightingVersion++;
                        Ledger.FiresPlaced++;
                        Emit(SurvivalEventKind.FirePlaced, c, ItemKind.None, (int)recipe.Fire);
                        break;
                    }

                case RecipeOutput.Backpack:
                    HasBackpack = true;
                    break;
            }

            Emit(SurvivalEventKind.Crafted, -1, recipe.Item, recipe.Index);
        }

        private Reject CheckSlot(SurvivalCommand command)
        {
            if (command.Index < 0 || command.Index >= Inventory.SlotCount) { return Reject.BadCommand; }
            var item = Inventory.ItemAt(command.Index);
            if (item == ItemKind.None) { return Reject.EmptySlot; }
            return command.Item != ItemKind.None && command.Item != item ? Reject.SlotChanged : Reject.None;
        }

        /// <summary>使う：食べ物なら食べる → たいまつなら灯す → 燃料なら手の届く上限でない一番近い火にくべる（上限の火しかなければ FireFull）→ それ以外は使えない。</summary>
        private Outcome CheckUse(SurvivalCommand command, out int fire)
        {
            fire = -1;
            var slot = CheckSlot(command);
            if (slot != Reject.None) { return Outcome.Fail(slot); }
            var item = Inventory.ItemAt(command.Index);
            if (Rules.FoodValue(item) > 0) { return Hunger >= Rules.HungerMax ? Outcome.Fail(Reject.NotHungry) : Outcome.Ok; }
            if (item == ItemKind.Torch) { return TorchFuel > 0 ? Outcome.Fail(Reject.TorchLit) : Outcome.Ok; }
            if (Rules.FuelValue(item) > 0)
            {
                fire = FeedTarget();
                if (fire >= 0) { return Outcome.Ok; }
                return NearestFire(false) < 0 ? Outcome.Fail(Reject.NoFireNearby) : Outcome.Fail(Reject.FireFull);
            }

            return Outcome.Fail(Reject.NotUsable);
        }

        private void ApplyUse(SurvivalCommand command)
        {
            CheckUse(command, out var fire);
            var item = Inventory.ItemAt(command.Index);
            Commit(new Transaction().Remove(item, 1, command.Index));
            Ledger.Consume(item, 1);
            var food = Rules.FoodValue(item);
            if (food > 0)
            {
                var before = Hunger;
                Hunger = Math.Min(Rules.HungerMax, Hunger + food);
                Ledger.Meals++;
                Emit(SurvivalEventKind.Ate, -1, item, Hunger - before);
            }
            else if (item == ItemKind.Torch)
            {
                TorchFuel = Rules.TorchTicks;
                LightingVersion++;
                Emit(SurvivalEventKind.TorchLit, -1, item, TorchFuel);
            }
            else
            {
                var max = Rules.FireMaxFuel(_fire[fire]);
                _fuel[fire] = (int)Math.Min(max, (long)_fuel[fire] + Rules.FuelValue(item));
                LightingVersion++;
                Ledger.Feeds++;
                Emit(SurvivalEventKind.Fed, fire, item, _fuel[fire]);
            }
        }

        private void Commit(Transaction t)
        {
            var r = Inventory.TryApply(t, Rules);
            if (r != Reject.None) { throw new InvalidOperationException($"検証を通った取引が失敗した：{r}"); }
        }

        private void StopGather()
        {
            if (_gatherCell < 0) { return; }
            Emit(SurvivalEventKind.GatherStopped, _gatherCell, ItemKind.None, _gatherProgress);
            _gatherCell = -1;
            _gatherProgress = 0;
        }

        private void Emit(SurvivalEventKind kind, int cell, ItemKind item, int value) => _events.Add(new SurvivalEvent(kind, cell, item, value));

        private int NextBerries() => _berryRng.Range(Rules.C.BerryMin, Rules.C.BerryMax);
    }
}
