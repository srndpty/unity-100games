using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    public enum Reject
    {
        None,

        /// <summary>試合が終わっている。</summary>
        Finished,

        /// <summary>地図の外。</summary>
        OutOfMap,

        /// <summary>壁・納品口の上には置けない。</summary>
        Blocked,

        /// <summary>採掘機は鉱床の上にしか置けない。</summary>
        NotOre,

        /// <summary>別の建物がある（撤去してから置く）。</summary>
        Occupied,

        /// <summary>その種類の台数の上限に達している。</summary>
        LimitReached,

        /// <summary>何も変わらない（同じ建物が同じ向きである）。</summary>
        NoChange,

        /// <summary>撤去する建物がない。</summary>
        Empty,

        /// <summary>未知の命令・種類・向き。</summary>
        BadCommand,
    }

    public enum FactoryOutcome
    {
        Playing,
        Won,

        /// <summary>制限時間に達した。</summary>
        TimeUp,
    }

    public enum CommandKind
    {
        /// <summary>マス A に種類・向きの建物を 1 つ置く（同じ種類があれば向きだけ変える）。</summary>
        Place,

        /// <summary>マス A から B へ L 字にコンベヤを並べる（向きは並べる方向。1 マスなら指定の向き）。</summary>
        PlaceBelts,

        /// <summary>マス A と B を角とする矩形の建物を全て撤去する。</summary>
        Remove,
    }

    /// <summary>建設・撤去の命令。全て原子的で、拒否は状態・ハッシュを変えない（045）。</summary>
    public readonly struct FactoryCommand : IEquatable<FactoryCommand>
    {
        private FactoryCommand(CommandKind kind, BuildingKind building, int a, int b, Dir dir, bool horizontalFirst)
        {
            Kind = kind;
            Building = building;
            A = a;
            B = b;
            Dir = dir;
            HorizontalFirst = horizontalFirst;
        }

        public CommandKind Kind { get; }
        public BuildingKind Building { get; }
        public int A { get; }
        public int B { get; }
        public Dir Dir { get; }
        public bool HorizontalFirst { get; }

        public static FactoryCommand Place(BuildingKind kind, int cell, Dir dir) => new(CommandKind.Place, kind, cell, cell, dir, true);

        public static FactoryCommand PlaceBelts(int from, int to, bool horizontalFirst, Dir lone) =>
            new(CommandKind.PlaceBelts, BuildingKind.Belt, from, to, lone, horizontalFirst);

        public static FactoryCommand Remove(int from, int to) => new(CommandKind.Remove, BuildingKind.None, from, to, Dir.Up, true);

        public bool Equals(FactoryCommand other) => Kind == other.Kind && Building == other.Building && A == other.A && B == other.B
            && Dir == other.Dir && HorizontalFirst == other.HorizontalFirst;

        public override bool Equals(object? obj) => obj is FactoryCommand other && Equals(other);

        public override int GetHashCode() => (((((int)Kind * 31) + (int)Building) * 31 + A) * 31 + B) * 8 + ((int)Dir * 2) + (HorizontalFirst ? 1 : 0);

        public override string ToString() => Kind switch
        {
            CommandKind.Place => $"置く {Building} @{A} {Dir}",
            CommandKind.PlaceBelts => $"コンベヤ {A}→{B} {(HorizontalFirst ? "横から" : "縦から")}",
            _ => $"撤去 {A}〜{B}",
        };

        public static bool operator ==(FactoryCommand left, FactoryCommand right) => left.Equals(right);

        public static bool operator !=(FactoryCommand left, FactoryCommand right) => !left.Equals(right);
    }

    public readonly struct Outcome : IEquatable<Outcome>
    {
        private Outcome(bool accepted, Reject reason)
        {
            Accepted = accepted;
            Reason = reason;
        }

        public static Outcome Ok { get; } = new(true, Reject.None);

        public bool Accepted { get; }

        public Reject Reason { get; }

        public static Outcome Fail(Reject reason) => new(false, reason);

        public bool Equals(Outcome other) => Accepted == other.Accepted && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is Outcome other && Equals(other);

        public override int GetHashCode() => ((int)Reason * 2) + (Accepted ? 1 : 0);

        public override string ToString() => Accepted ? "受理" : $"拒否（{Reason}）";

        public static bool operator ==(Outcome left, Outcome right) => left.Equals(right);

        public static bool operator !=(Outcome left, Outcome right) => !left.Equals(right);
    }

    public enum FactoryEventKind
    {
        /// <summary>機械が物を 1 つ作った。</summary>
        Made,

        /// <summary>納品口が物を受け取った。</summary>
        Delivered,

        Placed,
        Removed,
        Won,
        TimeUp,
    }

    public readonly struct FactoryEvent : IEquatable<FactoryEvent>
    {
        public FactoryEvent(FactoryEventKind kind, int cell, ItemKind item)
        {
            Kind = kind;
            Cell = cell;
            Item = item;
        }

        public FactoryEventKind Kind { get; }
        public int Cell { get; }
        public ItemKind Item { get; }

        public bool Equals(FactoryEvent other) => Kind == other.Kind && Cell == other.Cell && Item == other.Item;

        public override bool Equals(object? obj) => obj is FactoryEvent other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 4096) + (Cell * 8) + (int)Item;

        public static bool operator ==(FactoryEvent left, FactoryEvent right) => left.Equals(right);

        public static bool operator !=(FactoryEvent left, FactoryEvent right) => !left.Equals(right);
    }

    /// <summary>
    /// 試合。1 Tick ＝ 機械の段（<see cref="MachineStep"/>）→ 受け渡しの段（<see cref="Handoff"/>）→ 搬送の段（<see cref="BeltStep"/>）→ 勝敗。
    /// 乱数は使わない。建設・撤去は Tick に依らずいつでも受け付ける（試合が終わるまで）。
    /// </summary>
    public sealed class FactoryRun
    {
        private readonly Building?[] _grid;
        private readonly int[] _deliveryTurn;
        private readonly int[] _splitterTargets;
        private readonly int[] _counts = new int[6];
        private readonly List<FactoryEvent> _events = new();
        private readonly ReadOnlyCollection<FactoryEvent> _eventView;
        private int _nextItem;
        private int _nextSerial;

        public FactoryRun(FactoryRules rules)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            var n = rules.Map.CellCount;
            _grid = new Building?[n];
            _deliveryTurn = new int[n];
            for (var i = 0; i < n; i++) { _deliveryTurn[i] = Dirs.Count - 1; }
            _splitterTargets = new int[n];
            _eventView = _events.AsReadOnly();
            Ledger = new Ledger();
            Meter = new Meter(rules.MeterWindow);
        }

        public FactoryRules Rules { get; }

        /// <summary>進めた Tick の数。</summary>
        public long Ticks { get; private set; }

        public FactoryOutcome Result { get; private set; }

        /// <summary>勝った Tick（勝っていなければ −1）。</summary>
        public long WonAt { get; private set; } = -1;

        public Ledger Ledger { get; private set; }

        /// <summary>納品した製品の数。</summary>
        public long Delivered => Ledger.Delivered(ItemKind.Product);

        /// <summary>直近の Tick（と、その後の命令）の出来事。Tick の始めに消える。</summary>
        public IReadOnlyList<FactoryEvent> Events => _eventView;

        /// <summary>建設・撤去を受け付けた回数。</summary>
        public int Edits { get; private set; }

        internal Building?[] Grid => _grid;

        internal int[] DeliveryTurn => _deliveryTurn;

        internal int[] SplitterTargets => _splitterTargets;

        internal List<HandoffTransfer> Transfers { get; } = new();

        internal Meter Meter { get; private set; }

        public Building? BuildingAt(int cell) => Rules.Map.IsCell(cell) ? _grid[cell] : null;

        public int CountOf(BuildingKind kind) => _counts[(int)kind];

        /// <summary>残りの台数（コンベヤ・分岐は無制限）。</summary>
        public int Remaining(BuildingKind kind) => Rules.LimitOf(kind) == int.MaxValue ? int.MaxValue : Rules.LimitOf(kind) - _counts[(int)kind];

        public int Stars => Result == FactoryOutcome.Won ? Rules.StarsFor(WonAt) : 0;

        /// <summary>建物の種類が置けるマスか（地形だけを見る。台数・他の建物は見ない）。</summary>
        public bool TerrainAllows(BuildingKind kind, int cell)
        {
            var t = Rules.Map.TerrainAt(cell);
            if (kind == BuildingKind.Miner) { return t == Terrain.IronOre || t == Terrain.CopperOre; }
            return t == Terrain.Floor || t == Terrain.IronOre || t == Terrain.CopperOre;
        }

        public Outcome Check(FactoryCommand c) => Evaluate(c, false);

        public Outcome Apply(FactoryCommand c) => Evaluate(c, true);

        /// <summary>1 Tick 進める。試合が終わっていれば何もしない（出来事だけ消す）。</summary>
        public bool Step() => Step(false);

        /// <summary>受け渡しの段の受け手を逆の順に処理する版（順序に依らないことのテスト用）。</summary>
        internal bool Step(bool reverseHandoff)
        {
            _events.Clear();
            if (Result != FactoryOutcome.Playing) { return false; }
            var tick = Ticks;
            Meter.Begin(tick);
            MachineStep.Run(this, tick);
            Handoff.Run(this, reverseHandoff);
            BeltStep.Run(this);
            Ticks++;
            if (Delivered >= Rules.Target)
            {
                Result = FactoryOutcome.Won;
                WonAt = Ticks;
                AddEvent(new FactoryEvent(FactoryEventKind.Won, -1, ItemKind.Product));
            }
            else if (Ticks >= Rules.TimeLimit)
            {
                Result = FactoryOutcome.TimeUp;
                AddEvent(new FactoryEvent(FactoryEventKind.TimeUp, -1, ItemKind.Product));
            }

            return true;
        }

        /// <summary>品目ごとの存在する数（コンベヤ・分岐・機械の置き場）。</summary>
        public long[] CountExisting()
        {
            var counts = new long[Items.Count];
            foreach (var b in _grid) { b?.CountItems(counts); }
            return counts;
        }

        /// <summary>
        /// 工程ごとの計測とボトルネック。台数（能力）は今の工程で数え、稼働・原料待ち・出力詰まりは窓の各 Tick をその時点の工程に数える
        /// （鉱石を替えた精錬炉の、替える前の実績を新しい工程に移さない）。
        /// </summary>
        public FactoryReport Report()
        {
            var machines = new int[Meter.Stages];
            var samples = new long[Meter.Stages];
            var status = new long[Meter.Stages * 3];
            foreach (var b in _grid)
            {
                if (b == null || !b.IsMachine) { continue; }
                if (StageOf(b) is { } now) { machines[(int)now]++; }
                for (var i = 0; i < Meter.Stages; i++)
                {
                    samples[i] += b.SamplesOf((Stage)i);
                    for (var k = 0; k < 3; k++) { status[(i * 3) + k] += b.CountOf((Stage)i, (MachineStatus)k); }
                }
            }

            var list = new StageReport[Meter.Stages];
            for (var i = 0; i < Meter.Stages; i++)
            {
                var st = (Stage)i;
                list[i] = new StageReport(st, machines[i], samples[i], status[i * 3], status[(i * 3) + 1], status[(i * 3) + 2],
                    Meter.MadeInWindow(st), Meter.Elapsed, NeedOf(st), DurationOf(st));
            }

            var view = Array.AsReadOnly(list);
            var (bottleneck, reason) = FactoryReport.Judge(view, Meter.Elapsed);
            return new FactoryReport(view, bottleneck, reason);
        }

        /// <summary>製品 1 個に要る工程の物の数。</summary>
        public int NeedOf(Stage s) => s == Stage.MineIron || s == Stage.SmeltIron ? Rules.IronPerProduct
            : s == Stage.Assemble ? 1 : Rules.CopperPerProduct;

        /// <summary>工程の機械が 1 つ作る Tick。</summary>
        public int DurationOf(Stage s) => s switch
        {
            Stage.MineIron or Stage.MineCopper => Rules.MineTicks,
            Stage.SmeltIron or Stage.SmeltCopper => Rules.SmeltTicks,
            _ => Rules.AssembleTicks,
        };

        /// <summary>機械の工程（精錬炉はまだ作り始めていなければ null）。</summary>
        public Stage? StageOf(Building b) => b.Kind switch
        {
            BuildingKind.Miner => Rules.Map.OreAt(b.Cell) == ItemKind.IronOre ? Stage.MineIron : Stage.MineCopper,
            BuildingKind.Smelter => b.Recipe == null ? null : b.Recipe == ItemKind.IronOre ? Stage.SmeltIron : Stage.SmeltCopper,
            BuildingKind.Assembler => Stage.Assemble,
            _ => null,
        };

        internal static Stage StageOf(Building b, ItemKind made) => made switch
        {
            ItemKind.IronOre => Stage.MineIron,
            ItemKind.CopperOre => Stage.MineCopper,
            ItemKind.IronPlate => Stage.SmeltIron,
            ItemKind.CopperPlate => Stage.SmeltCopper,
            _ => Stage.Assemble,
        };

        public FactoryRun Clone()
        {
            var c = new FactoryRun(Rules)
            {
                Ticks = Ticks,
                Result = Result,
                WonAt = WonAt,
                Ledger = Ledger.Clone(),
                Meter = Meter.Clone(),
                Edits = Edits,
                _nextItem = _nextItem,
                _nextSerial = _nextSerial,
            };
            for (var i = 0; i < _grid.Length; i++) { c._grid[i] = _grid[i]?.Clone(); }
            Array.Copy(_deliveryTurn, c._deliveryTurn, _deliveryTurn.Length);
            Array.Copy(_counts, c._counts, _counts.Length);
            c._events.AddRange(_events);
            return c;
        }

        /// <summary>以後の動きを決める状態を全て混ぜたハッシュ（022）。出来事は含めない。</summary>
        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Ticks);
            h.Mix((int)Result);
            h.Mix(WonAt);
            h.Mix(_nextItem);
            h.Mix(_nextSerial);
            h.Mix(Edits);
            Ledger.Mix(ref h);
            Meter.Mix(ref h);
            for (var i = 0; i < _grid.Length; i++)
            {
                h.Mix(_deliveryTurn[i]);
                var b = _grid[i];
                h.Mix(b != null);
                b?.Mix(ref h);
            }

            return h.Value;
        }

        /// <summary>機械の状態だけのハッシュ（段の独立のテスト用）。</summary>
        internal uint MachineHash() => PartHash(b => b.IsMachine);

        /// <summary>コンベヤと分岐の状態だけのハッシュ（段の独立のテスト用）。</summary>
        internal uint ConveyorHash() => PartHash(b => !b.IsMachine);

        internal Item NewItem(ItemKind kind)
        {
            Ledger.Make(kind);
            return new Item(++_nextItem, kind);
        }

        internal void AddEvent(FactoryEvent e) => _events.Add(e);

        private uint PartHash(Func<Building, bool> filter)
        {
            var h = TileMotion.StateHash.Start();
            foreach (var b in _grid)
            {
                if (b != null && filter(b)) { b.Mix(ref h); }
            }

            return h.Value;
        }

        private Outcome Evaluate(FactoryCommand c, bool apply)
        {
            if (Result != FactoryOutcome.Playing) { return Outcome.Fail(Reject.Finished); }
            var map = Rules.Map;
            if (!map.IsCell(c.A) || !map.IsCell(c.B)) { return Outcome.Fail(Reject.OutOfMap); }
            if (!Dirs.IsValid(c.Dir)) { return Outcome.Fail(Reject.BadCommand); }
            return c.Kind switch
            {
                CommandKind.Place => Place(c.Building, c.A, c.Dir, apply),
                CommandKind.PlaceBelts => PlaceBelts(c, apply),
                CommandKind.Remove => Remove(c.A, c.B, apply),
                _ => Outcome.Fail(Reject.BadCommand),
            };
        }

        private Outcome Place(BuildingKind kind, int cell, Dir dir, bool apply)
        {
            if (kind < BuildingKind.Belt || kind > BuildingKind.Assembler) { return Outcome.Fail(Reject.BadCommand); }
            var existing = _grid[cell];
            if (existing != null)
            {
                if (existing.Kind != kind) { return Outcome.Fail(Reject.Occupied); }
                if (existing.Dir == dir) { return Outcome.Fail(Reject.NoChange); }
                if (apply) { Rotate(existing, dir); }
                return Outcome.Ok;
            }

            var why = PlaceReject(kind, cell);
            if (why != Reject.None) { return Outcome.Fail(why); }
            if (_counts[(int)kind] >= Rules.LimitOf(kind)) { return Outcome.Fail(Reject.LimitReached); }
            if (apply) { Build(kind, cell, dir); }
            return Outcome.Ok;
        }

        private Outcome PlaceBelts(FactoryCommand c, bool apply)
        {
            var path = BeltPath.Cells(Rules.Map, c.A, c.B, c.HorizontalFirst, c.Dir);
            var changed = false;
            foreach (var (cell, dir) in path)
            {
                var existing = _grid[cell];
                if (existing == null)
                {
                    var why = PlaceReject(BuildingKind.Belt, cell);
                    if (why != Reject.None) { return Outcome.Fail(why); }
                    changed = true;
                }
                else if (existing.Kind != BuildingKind.Belt) { return Outcome.Fail(Reject.Occupied); }
                else if (existing.Dir != dir) { changed = true; }
            }

            if (!changed) { return Outcome.Fail(Reject.NoChange); }
            if (!apply) { return Outcome.Ok; }
            foreach (var (cell, dir) in path)
            {
                var existing = _grid[cell];
                if (existing == null) { Build(BuildingKind.Belt, cell, dir); }
                else if (existing.Dir != dir) { Rotate(existing, dir); }
            }

            return Outcome.Ok;
        }

        private Outcome Remove(int a, int b, bool apply)
        {
            var map = Rules.Map;
            int x0 = Math.Min(map.XOf(a), map.XOf(b)), x1 = Math.Max(map.XOf(a), map.XOf(b));
            int y0 = Math.Min(map.YOf(a), map.YOf(b)), y1 = Math.Max(map.YOf(a), map.YOf(b));
            var any = false;
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var cell = map.CellOf(x, y);
                    var bld = _grid[cell];
                    if (bld == null) { continue; }
                    any = true;
                    if (!apply) { return Outcome.Ok; }
                    foreach (var item in bld.TakeAll()) { Ledger.Salvage(item.Kind); }
                    if (bld.Kind == BuildingKind.Assembler && bld.Making != null) { Ledger.AssemblyAbandoned++; }
                    _grid[cell] = null;
                    _counts[(int)bld.Kind]--;
                    AddEvent(new FactoryEvent(FactoryEventKind.Removed, cell, ItemKind.Product));
                }
            }

            if (!any) { return Outcome.Fail(Reject.Empty); }
            Edits++;
            return Outcome.Ok;
        }

        private Reject PlaceReject(BuildingKind kind, int cell)
        {
            var t = Rules.Map.TerrainAt(cell);
            if (t == Terrain.Wall || t == Terrain.Delivery) { return Reject.Blocked; }
            return TerrainAllows(kind, cell) ? Reject.None : Reject.NotOre;
        }

        private void Build(BuildingKind kind, int cell, Dir dir)
        {
            _grid[cell] = new Building(kind, cell, dir, Rules.MeterWindow, ++_nextSerial);
            _counts[(int)kind]++;
            Edits++;
            AddEvent(new FactoryEvent(FactoryEventKind.Placed, cell, ItemKind.Product));
        }

        private void Rotate(Building b, Dir dir)
        {
            // 向きを変えても物はそのまま（コンベヤの物は新しい向きの同じ位置）。分岐の番も保つ
            b.Dir = dir;
            Edits++;
            AddEvent(new FactoryEvent(FactoryEventKind.Placed, b.Cell, ItemKind.Product));
        }
    }

    /// <summary>コンベヤを L 字に並べる経路。</summary>
    public static class BeltPath
    {
        /// <summary>
        /// from から to へ、横を先（horizontalFirst）か縦を先に進むマスの列と、各マスの向き（次のマスへの向き。最後のマスは最後の移動の向き、
        /// 1 マスなら single）。
        /// </summary>
        public static IReadOnlyList<(int Cell, Dir Dir)> Cells(FactoryMap map, int from, int to, bool horizontalFirst, Dir lone)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            var cells = new List<int> { from };
            int x = map.XOf(from), y = map.YOf(from);
            int tx = map.XOf(to), ty = map.YOf(to);
            void Walk(bool horizontal)
            {
                if (horizontal)
                {
                    while (x != tx)
                    {
                        x += Math.Sign(tx - x);
                        cells.Add(map.CellOf(x, y));
                    }
                }
                else
                {
                    while (y != ty)
                    {
                        y += Math.Sign(ty - y);
                        cells.Add(map.CellOf(x, y));
                    }
                }
            }

            Walk(horizontalFirst);
            Walk(!horizontalFirst);
            var result = new (int, Dir)[cells.Count];
            var last = lone;
            for (var i = 0; i < cells.Count; i++)
            {
                if (i + 1 < cells.Count) { last = DirBetween(map, cells[i], cells[i + 1]); }
                result[i] = (cells[i], last);
            }

            return Array.AsReadOnly(result);
        }

        private static Dir DirBetween(FactoryMap map, int a, int b)
        {
            var dx = map.XOf(b) - map.XOf(a);
            var dy = map.YOf(b) - map.YOf(a);
            return dx > 0 ? Dir.Right : dx < 0 ? Dir.Left : dy > 0 ? Dir.Up : Dir.Down;
        }
    }
}
