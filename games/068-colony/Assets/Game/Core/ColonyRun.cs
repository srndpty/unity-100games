using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;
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

        /// <summary>岩・水・木の上には置けない。</summary>
        Blocked,

        /// <summary>畑は肥沃な土の上にだけ作れる。</summary>
        NotSoil,

        /// <summary>別の設備・設計図がある。</summary>
        Occupied,

        /// <summary>物の山がある（設備の設計図は物の上に置けない）。</summary>
        PileThere,

        /// <summary>何も変わらない（範囲に対象がない・同じ値）。</summary>
        NoChange,

        /// <summary>未知の命令・種類・住民・値。</summary>
        BadCommand,
    }

    public enum ColonyOutcome
    {
        Playing,

        /// <summary>7 日目の終わりまで 1 人以上が生き残った。</summary>
        Won,

        /// <summary>全員が倒れた。</summary>
        Lost,
    }

    public enum CommandKind
    {
        /// <summary>マス A と B を角とする矩形に設備の設計図（区画はそのまま完成）を置く。1 マスでも置けなければ全体を拒否。</summary>
        Place,

        /// <summary>矩形の中の木に伐採の印を付ける。</summary>
        Chop,

        /// <summary>矩形の中の設計図・区画・伐採の印を取り消す（完成した設備は取り消せない）。</summary>
        Cancel,

        /// <summary>住民の仕事の優先度を変える（0 はしない、1〜4）。今の行動は続け、次の選び直しから効く。</summary>
        Priority,
    }

    /// <summary>プレイヤーの命令（間接指示）。全て原子的で、拒否は状態・ハッシュを変えない（045）。</summary>
    public readonly struct ColonyCommand : IEquatable<ColonyCommand>
    {
        private ColonyCommand(CommandKind kind, StructureKind structure, int a, int b, int colonist, JobKind job, int value)
        {
            Kind = kind;
            Structure = structure;
            A = a;
            B = b;
            Colonist = colonist;
            Job = job;
            Value = value;
        }

        public CommandKind Kind { get; }
        public StructureKind Structure { get; }
        public int A { get; }
        public int B { get; }
        public int Colonist { get; }
        public JobKind Job { get; }
        public int Value { get; }

        public static ColonyCommand Place(StructureKind kind, int a, int b) => new(CommandKind.Place, kind, a, b, -1, JobKind.Build, 0);

        public static ColonyCommand Chop(int a, int b) => new(CommandKind.Chop, StructureKind.None, a, b, -1, JobKind.Build, 0);

        public static ColonyCommand Cancel(int a, int b) => new(CommandKind.Cancel, StructureKind.None, a, b, -1, JobKind.Build, 0);

        public static ColonyCommand Priority(int colonist, JobKind job, int value) =>
            new(CommandKind.Priority, StructureKind.None, -1, -1, colonist, job, value);

        public bool Equals(ColonyCommand other) => Kind == other.Kind && Structure == other.Structure && A == other.A && B == other.B
            && Colonist == other.Colonist && Job == other.Job && Value == other.Value;

        public override bool Equals(object? obj) => obj is ColonyCommand other && Equals(other);

        public override int GetHashCode() => unchecked((((((int)Kind * 31) + (int)Structure) * 31 + A) * 31 + B) * 31 + (Colonist * 97) + ((int)Job * 7) + Value);

        public override string ToString() => Kind switch
        {
            CommandKind.Place => $"置く {Structure} {A}〜{B}",
            CommandKind.Chop => $"伐採 {A}〜{B}",
            CommandKind.Cancel => $"取消 {A}〜{B}",
            _ => $"優先度 住民{Colonist} {Job}={Value}",
        };

        public static bool operator ==(ColonyCommand left, ColonyCommand right) => left.Equals(right);

        public static bool operator !=(ColonyCommand left, ColonyCommand right) => !left.Equals(right);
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

    public enum ColonyEventKind
    {
        /// <summary>設計図を置いた・区画を作った（命令）。</summary>
        Placed,

        /// <summary>取り消した（命令）。</summary>
        Cancelled,

        Built,
        Chopped,
        Planted,
        Harvested,
        Cooked,
        Ate,
        FellAsleep,
        WokeUp,

        /// <summary>行動を中断した（飢餓・休息 0・取消・対象の消失・経路）。</summary>
        Interrupted,

        Collapsed,
        DayBegan,
        Won,
        Lost,
    }

    public readonly struct ColonyEvent : IEquatable<ColonyEvent>
    {
        public ColonyEvent(ColonyEventKind kind, int colonist, int cell, int value)
        {
            Kind = kind;
            Colonist = colonist;
            Cell = cell;
            Value = value;
        }

        public ColonyEventKind Kind { get; }

        /// <summary>住民（住民に関わらない出来事は −1）。</summary>
        public int Colonist { get; }

        public int Cell { get; }

        /// <summary>種類ごとの値（設備の種類・品目・理由・日）。</summary>
        public int Value { get; }

        public bool Equals(ColonyEvent other) => Kind == other.Kind && Colonist == other.Colonist && Cell == other.Cell && Value == other.Value;

        public override bool Equals(object? obj) => obj is ColonyEvent other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 65536) + (Cell * 8) + Colonist + (Value * 131);

        public override string ToString() => $"{Kind} 住民{Colonist} @{Cell} {Value}";

        public static bool operator ==(ColonyEvent left, ColonyEvent right) => left.Equals(right);

        public static bool operator !=(ColonyEvent left, ColonyEvent right) => !left.Equals(right);
    }

    /// <summary>品目ごとの累計。保存則：生まれた数 ＝ 消費した数 ＋ 存在する数（地面・運搬中・設計図に納入済み）。</summary>
    public sealed class Ledger
    {
        private readonly long[] _produced = new long[Kinds.ItemCount];
        private readonly long[] _consumed = new long[Kinds.ItemCount];

        /// <summary>生まれた数（初期の山・伐採・収穫・調理）。</summary>
        public long Produced(ItemKind item) => _produced[(int)item];

        /// <summary>消費した数（建設・調理・食事）。</summary>
        public long Consumed(ItemKind item) => _consumed[(int)item];

        public int Built { get; internal set; }
        public int MealsCooked { get; internal set; }
        public int MealsEaten { get; internal set; }
        public int CropsEaten { get; internal set; }
        public int TreesChopped { get; internal set; }
        public int Harvests { get; internal set; }

        internal void Produce(ItemKind item, int count) => _produced[(int)item] += count;

        internal void Consume(ItemKind item, int count) => _consumed[(int)item] += count;

        internal Ledger Clone()
        {
            var l = new Ledger
            {
                Built = Built,
                MealsCooked = MealsCooked,
                MealsEaten = MealsEaten,
                CropsEaten = CropsEaten,
                TreesChopped = TreesChopped,
                Harvests = Harvests,
            };
            Array.Copy(_produced, l._produced, _produced.Length);
            Array.Copy(_consumed, l._consumed, _consumed.Length);
            return l;
        }

        internal void Mix(ref StateHash h)
        {
            foreach (var v in _produced) { h.Mix(v); }
            foreach (var v in _consumed) { h.Mix(v); }
            h.Mix(Built);
            h.Mix(MealsCooked);
            h.Mix(MealsEaten);
            h.Mix(CropsEaten);
            h.Mix(TreesChopped);
            h.Mix(Harvests);
        }
    }

    /// <summary>
    /// 試合。1 Tick ＝ 欲求（<see cref="NeedsPhase"/>）→ 選び直し（<see cref="DecidePhase"/>）→ 手順（<see cref="ToilPhase"/>）→ 勝敗。作物の育ちは育ちきる Tick で持つので毎 Tick の更新はない。
    /// 段の中の住民の順は Tick ごとに回す（番号の小さい住民がいつも先に予約を取らない）。
    /// 乱数は試合のシードから用途ごとに派生した系列（作物の育ち・住民の初期値）。命令は Tick に依らずいつでも受け付ける（試合が終わるまで）。
    /// </summary>
    public sealed partial class ColonyRun : IPileSource, IWalkGrid
    {
        private const int GrowPurpose = 1;
        private const int NeedsPurpose = 2;

        private readonly bool[] _tree;
        private readonly bool[] _chopMark;
        private readonly int[] _work;
        private readonly StructureKind[] _structure;
        private readonly bool[] _built;
        private readonly int[] _delivered;
        private readonly long[] _readyAt;
        private readonly ItemKind[] _pileItem;
        private readonly int[] _pileCount;
        private readonly bool[] _lit;
        private readonly Colonist[] _colonists;
        private readonly RandomSeries _growRng;
        private readonly List<ColonyEvent> _events = new();
        private readonly ReadOnlyCollection<ColonyEvent> _eventView;
        private readonly PathField _field;
        private readonly PathField _field2;
        private readonly List<HeldPile> _held = new();

        public ColonyRun(ColonyRules rules, int seed)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Seed = seed;
            var map = rules.Map;
            var n = map.CellCount;
            _tree = new bool[n];
            _chopMark = new bool[n];
            _work = new int[n];
            _structure = new StructureKind[n];
            _built = new bool[n];
            _delivered = new int[n];
            _readyAt = new long[n];
            _pileItem = new ItemKind[n];
            _pileCount = new int[n];
            _lit = new bool[n];
            _field = new PathField(n);
            _field2 = new PathField(n);
            _eventView = _events.AsReadOnly();
            Ledger = new Ledger();
            Reservations = new Reservations();
            _growRng = RandomSeries.Derive(seed, 0, GrowPurpose);
            for (var i = 0; i < n; i++)
            {
                _tree[i] = map.TreeAt(i);
                _readyAt[i] = -1;
                var item = map.InitialPileAt(i);
                if (item == ItemKind.None) { continue; }
                var count = item == ItemKind.Wood ? rules.InitialWood : rules.InitialMeals;
                if (count == 0) { continue; }
                _pileItem[i] = item;
                _pileCount[i] = count;
                Ledger.Produce(item, count);
            }

            var needs = RandomSeries.Derive(seed, 0, NeedsPurpose);
            _colonists = new Colonist[ColonyConfig.ColonistCount];
            for (var i = 0; i < _colonists.Length; i++)
            {
                var hunger = rules.NeedMax - needs.Range(0, rules.InitialNeedJitter);
                var rest = rules.NeedMax - needs.Range(0, rules.InitialNeedJitter);
                var c = new Colonist(i, rules.NameOf(i), map.Starts[i], hunger, rest);
                for (var j = 0; j < Kinds.JobCount; j++) { c.SetPriority((JobKind)j, rules.InitialPriority(i, (JobKind)j)); }
                _colonists[i] = c;
            }
        }

        private ColonyRun(ColonyRun o)
        {
            Rules = o.Rules;
            Seed = o.Seed;
            _tree = (bool[])o._tree.Clone();
            _chopMark = (bool[])o._chopMark.Clone();
            _work = (int[])o._work.Clone();
            _structure = (StructureKind[])o._structure.Clone();
            _built = (bool[])o._built.Clone();
            _delivered = (int[])o._delivered.Clone();
            _readyAt = (long[])o._readyAt.Clone();
            _pileItem = (ItemKind[])o._pileItem.Clone();
            _pileCount = (int[])o._pileCount.Clone();
            _lit = (bool[])o._lit.Clone();
            _colonists = new Colonist[o._colonists.Length];
            for (var i = 0; i < _colonists.Length; i++) { _colonists[i] = o._colonists[i].Clone(); }
            _growRng = o._growRng.Clone();
            _eventView = _events.AsReadOnly();
            _events.AddRange(o._events);
            _field = new PathField(_tree.Length);
            _field2 = new PathField(_tree.Length);
            Ledger = o.Ledger.Clone();
            Reservations = o.Reservations.Clone();
            _held.AddRange(o._held);
            Tick = o.Tick;
            Result = o.Result;
        }

        public ColonyRules Rules { get; }
        public int Seed { get; }
        public long Tick { get; private set; }
        public ColonyOutcome Result { get; private set; }
        public bool Finished => Result != ColonyOutcome.Playing;
        public Ledger Ledger { get; }
        public Reservations Reservations { get; }

        /// <summary>今の日（1 から、最後の Tick でも <see cref="ColonyRules.Days"/> を超えない）。</summary>
        public int Day => (int)Math.Min(Rules.Days, (Tick / Rules.DayTicks) + 1);

        /// <summary>1 日の中の Tick。</summary>
        public int TimeOfDay => (int)(Tick % Rules.DayTicks);

        public bool IsNight => TimeOfDay >= Rules.NightStart;

        public int CellCount => _tree.Length;

        public IReadOnlyList<ColonyEvent> Events => _eventView;

        public int ColonistCount => _colonists.Length;

        public Colonist ColonistAt(int id) => _colonists[id];

        public int AliveCount
        {
            get
            {
                var n = 0;
                foreach (var c in _colonists)
                {
                    if (c.Alive) { n++; }
                }

                return n;
            }
        }

        public ColonyRun Clone() => new(this);

        // ---- マスの読み取り ----

        public bool TreeAt(int cell) => _tree[cell];

        public bool ChopMarked(int cell) => _chopMark[cell];

        public StructureKind StructureAt(int cell) => _structure[cell];

        public bool IsBuilt(int cell) => _built[cell];

        /// <summary>設計図に納めた木材。</summary>
        public int DeliveredAt(int cell) => _delivered[cell];

        /// <summary>対象のマスの作業の進み（点）。</summary>
        public int WorkAt(int cell) => _work[cell];

        /// <summary>畑のマスに作物が植わっている。</summary>
        public bool Planted(int cell) => _readyAt[cell] >= 0;

        /// <summary>作物が育ちきった。</summary>
        public bool Ripe(int cell) => _readyAt[cell] >= 0 && Tick >= _readyAt[cell];

        /// <summary>作物が育ちきる Tick（植わっていなければ −1）。</summary>
        public long ReadyAt(int cell) => _readyAt[cell];

        public (ItemKind Item, int Count) PileAt(int cell) => (_pileItem[cell], _pileCount[cell]);

        /// <summary>たいまつの明かりが届く。</summary>
        public bool LitByTorch(int cell) => _lit[cell];

        /// <summary>そのマスで作業が明るい（昼、または明かりの中）。</summary>
        public bool IsLit(int cell) => !IsNight || _lit[cell];

        /// <summary>物の山を置ける上限（置けないマスなら 0）。設計図・壁・扉・家具の上には置けない。</summary>
        public int CapacityAt(int cell)
        {
            if (!Rules.Map.IsOpenGround(cell) || _tree[cell]) { return 0; }
            var s = _structure[cell];
            if (s == StructureKind.None || s == StructureKind.Stockpile || s == StructureKind.Field) { return Rules.PileCap; }
            if (!_built[cell]) { return 0; }
            return s switch
            {
                StructureKind.Shelf => Rules.ShelfCap,
                StructureKind.Floor => Rules.PileCap,
                _ => 0,
            };
        }

        /// <summary>運び先（資材置き場・完成した食料棚）。</summary>
        public bool IsStorage(int cell) =>
            _structure[cell] == StructureKind.Stockpile || (_structure[cell] == StructureKind.Shelf && _built[cell]);

        public bool Walkable(int cell) =>
            Rules.Map.IsOpenGround(cell) && !_tree[cell] && !(_structure[cell] == StructureKind.Wall && _built[cell]);

        public int EnterCost(int cell)
        {
            var built = _built[cell];
            var cost = built && _structure[cell] == StructureKind.Floor ? Rules.FloorMoveTicks : Rules.MoveTicks;
            if (built && _structure[cell] == StructureKind.Door) { cost += Rules.DoorExtraTicks; }
            return cost;
        }

        public int Neighbor(int cell, int d) => Rules.Map.Neighbor(cell, d);

        /// <summary>地面・運搬中・設計図に納入済み・置き切れずに持っている数の合計。</summary>
        public long Existing(ItemKind item)
        {
            long n = 0;
            for (var i = 0; i < _pileCount.Length; i++)
            {
                if (_pileItem[i] == item) { n += _pileCount[i]; }
                if (item == ItemKind.Wood) { n += _delivered[i]; }
            }

            foreach (var c in _colonists)
            {
                if (c.CarryItem == item) { n += c.CarryCount; }
            }

            return n + Held(item);
        }

        /// <summary>地図のどこにも置き切れずに持っている数（置ける所ができたら次の Tick の始めに置く）。</summary>
        public long Held(ItemKind item)
        {
            long n = 0;
            foreach (var h in _held)
            {
                if (h.Item == item) { n += h.Count; }
            }

            return n;
        }

        /// <summary>地面の山の合計（食料棚・置き場を含む）。</summary>
        public long Stock(ItemKind item)
        {
            long n = 0;
            for (var i = 0; i < _pileCount.Length; i++)
            {
                if (_pileItem[i] == item) { n += _pileCount[i]; }
            }

            return n;
        }

        /// <summary>不変条件（保存則・予約・住民）を確かめ、破れていれば理由を返す（空なら正しい）。テストで毎 Tick 呼ぶ。</summary>
        public IReadOnlyList<string> Violations()
        {
            var e = Reservations.Violations(this);
            for (var k = 1; k < Kinds.ItemCount; k++)
            {
                var item = (ItemKind)k;
                var produced = Ledger.Produced(item);
                var rhs = Ledger.Consumed(item) + Existing(item);
                if (produced != rhs) { e.Add($"{item} の保存則：生まれた {produced} ≠ 消費 {Ledger.Consumed(item)} ＋ 存在 {Existing(item)}"); }
            }

            for (var i = 0; i < _pileCount.Length; i++)
            {
                if (_pileCount[i] < 0) { e.Add($"マス {i} の山が負"); }
                if ((_pileCount[i] == 0) != (_pileItem[i] == ItemKind.None)) { e.Add($"マス {i} の山の品目と数が食い違う"); }
                if (_pileCount[i] > CapacityAt(i)) { e.Add($"マス {i} の山 {_pileCount[i]} が上限 {CapacityAt(i)} を超えた"); }
            }

            for (var r = 0; r < Reservations.Count; r++)
            {
                var res = Reservations[r];
                var owner = _colonists[res.Owner];
                if (!owner.Alive) { e.Add($"倒れた住民 {res.Owner} の予約が残った {res}"); }
                if (owner.Activity == null) { e.Add($"行動のない住民 {res.Owner} の予約が残った {res}"); }
            }

            foreach (var c in _colonists)
            {
                if (c.CarryCount < 0 || c.CarryCount > Rules.CarryCap) { e.Add($"住民 {c.Id} の運ぶ数 {c.CarryCount}"); }
                if ((c.CarryCount == 0) != (c.CarryItem == ItemKind.None)) { e.Add($"住民 {c.Id} の運ぶ品目と数が食い違う"); }
                if (!c.Alive && (c.Activity != null || c.CarryCount != 0)) { e.Add($"倒れた住民 {c.Id} が行動・物を持っている"); }
                if (c.Hunger < 0 || c.Hunger > Rules.NeedMax || c.Rest < 0 || c.Rest > Rules.NeedMax) { e.Add($"住民 {c.Id} の欲求が範囲外"); }
                if (c.Alive && !Walkable(c.Cell)) { e.Add($"住民 {c.Id} が歩けないマス {c.Cell} にいる"); }
                if (c.Alive && c.Moving && !Walkable(c.Next)) { e.Add($"住民 {c.Id} が歩けないマス {c.Next} へ歩いている"); }
            }

            foreach (var h in _held)
            {
                if (h.Count <= 0 || h.Item == ItemKind.None) { e.Add($"置き切れない物の記録が不正 {h.Item}×{h.Count}"); }
            }

            return e;
        }

        public uint StateHash()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Rules.Fingerprint);
            h.Mix(Seed);
            h.Mix(Tick);
            h.Mix((int)Result);
            h.Mix(_growRng.State);
            for (var i = 0; i < _tree.Length; i++)
            {
                h.Mix(_tree[i]);
                h.Mix(_chopMark[i]);
                h.Mix(_work[i]);
                h.Mix((int)_structure[i]);
                h.Mix(_built[i]);
                h.Mix(_delivered[i]);
                h.Mix(_readyAt[i]);
                h.Mix((int)_pileItem[i]);
                h.Mix(_pileCount[i]);
            }

            foreach (var c in _colonists) { c.Mix(ref h); }
            h.Mix(_held.Count);
            foreach (var held in _held)
            {
                h.Mix(held.Cell);
                h.Mix((int)held.Item);
                h.Mix(held.Count);
            }

            Reservations.Mix(ref h);
            Ledger.Mix(ref h);
            return h.Value;
        }

        // ---- 命令 ----

        /// <summary>命令を受け付けるかだけを返す（状態は変えない）。</summary>
        public Outcome Check(ColonyCommand command)
        {
            if (Finished) { return Outcome.Fail(Reject.Finished); }
            switch (command.Kind)
            {
                case CommandKind.Place:
                    {
                        if (!Kinds.IsValidStructure(command.Structure)) { return Outcome.Fail(Reject.BadCommand); }
                        if (!TryRect(command.A, command.B, out var x0, out var y0, out var x1, out var y1)) { return Outcome.Fail(Reject.OutOfMap); }
                        for (var y = y0; y <= y1; y++)
                        {
                            for (var x = x0; x <= x1; x++)
                            {
                                var r = PlaceReject(command.Structure, Rules.Map.CellOf(x, y));
                                if (r != Reject.None) { return Outcome.Fail(r); }
                            }
                        }

                        return Outcome.Ok;
                    }

                case CommandKind.Chop:
                case CommandKind.Cancel:
                    {
                        if (!TryRect(command.A, command.B, out var x0, out var y0, out var x1, out var y1)) { return Outcome.Fail(Reject.OutOfMap); }
                        for (var y = y0; y <= y1; y++)
                        {
                            for (var x = x0; x <= x1; x++)
                            {
                                var cell = Rules.Map.CellOf(x, y);
                                if (command.Kind == CommandKind.Chop ? _tree[cell] && !_chopMark[cell] : Cancellable(cell)) { return Outcome.Ok; }
                            }
                        }

                        return Outcome.Fail(Reject.NoChange);
                    }

                case CommandKind.Priority:
                    if (command.Colonist < 0 || command.Colonist >= _colonists.Length || !Kinds.IsValidJob(command.Job)
                        || command.Value < 0 || command.Value > 4)
                    {
                        return Outcome.Fail(Reject.BadCommand);
                    }

                    return _colonists[command.Colonist].PriorityOf(command.Job) == command.Value ? Outcome.Fail(Reject.NoChange) : Outcome.Ok;

                default:
                    return Outcome.Fail(Reject.BadCommand);
            }
        }

        /// <summary>命令を当てる。拒否なら何も変えない。</summary>
        public Outcome Apply(ColonyCommand command)
        {
            var check = Check(command);
            if (!check.Accepted) { return check; }
            switch (command.Kind)
            {
                case CommandKind.Place:
                    ForRect(command, cell =>
                    {
                        _structure[cell] = command.Structure;
                        _built[cell] = Kinds.IsZone(command.Structure);
                        _work[cell] = 0;
                        _delivered[cell] = 0;
                        _events.Add(new ColonyEvent(ColonyEventKind.Placed, -1, cell, (int)command.Structure));
                    });
                    break;

                case CommandKind.Chop:
                    ForRect(command, cell =>
                    {
                        if (_tree[cell]) { _chopMark[cell] = true; }
                    });
                    break;

                case CommandKind.Cancel:
                    ForRect(command, cell =>
                    {
                        if (Cancellable(cell)) { CancelAt(cell); }
                    });
                    break;

                case CommandKind.Priority:
                    _colonists[command.Colonist].SetPriority(command.Job, command.Value);
                    break;
            }

            return check;
        }

        private Reject PlaceReject(StructureKind kind, int cell)
        {
            if (!Rules.Map.IsOpenGround(cell) || _tree[cell]) { return Reject.Blocked; }
            if (_structure[cell] != StructureKind.None) { return Reject.Occupied; }
            if (kind == StructureKind.Field && Rules.Map.GroundAt(cell) != Ground.Soil) { return Reject.NotSoil; }
            if (!Kinds.IsZone(kind) && _pileCount[cell] > 0) { return Reject.PileThere; }
            return Reject.None;
        }

        /// <summary>取り消せる：設計図（未完成）・区画・伐採の印。完成した設備は取り消せない。</summary>
        private bool Cancellable(int cell) =>
            _chopMark[cell] || (_structure[cell] != StructureKind.None && (!_built[cell] || Kinds.IsZone(_structure[cell])));

        /// <summary>
        /// 取り消し：そのマスを使う住民の行動を「取消」で終え（予約を全て解放し、運んでいた物は置く）、
        /// 設計図に納めた木材は地面に戻す（消さない）。畑の作物は失う（収穫前なので生まれていない）。
        /// </summary>
        private void CancelAt(int cell)
        {
            foreach (var owner in Reservations.UsersOf(cell)) { EndActivity(_colonists[owner], ReasonKind.CancelledByPlayer); }

            _chopMark[cell] = false;
            if (_structure[cell] != StructureKind.None && (!_built[cell] || Kinds.IsZone(_structure[cell])))
            {
                var kind = _structure[cell];
                var refund = _delivered[cell];
                _structure[cell] = StructureKind.None;
                _built[cell] = false;
                _delivered[cell] = 0;
                _work[cell] = 0;
                if (kind == StructureKind.Field) { _readyAt[cell] = -1; }

                if (refund > 0) { DropNear(cell, ItemKind.Wood, refund); }
                _events.Add(new ColonyEvent(ColonyEventKind.Cancelled, -1, cell, (int)kind));
            }
            else
            {
                _events.Add(new ColonyEvent(ColonyEventKind.Cancelled, -1, cell, 0));
            }
        }

        private bool TryRect(int a, int b, out int x0, out int y0, out int x1, out int y1)
        {
            x0 = y0 = x1 = y1 = 0;
            var map = Rules.Map;
            if (!map.IsCell(a) || !map.IsCell(b)) { return false; }
            x0 = Math.Min(map.XOf(a), map.XOf(b));
            x1 = Math.Max(map.XOf(a), map.XOf(b));
            y0 = Math.Min(map.YOf(a), map.YOf(b));
            y1 = Math.Max(map.YOf(a), map.YOf(b));
            return true;
        }

        private void ForRect(ColonyCommand command, Action<int> action)
        {
            TryRect(command.A, command.B, out var x0, out var y0, out var x1, out var y1);
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++) { action(Rules.Map.CellOf(x, y)); }
            }
        }

        // ---- テストの場面を作る口（内部） ----

        /// <summary>山を置く（初期の山と同じく「生まれた」に数える）。</summary>
        internal void PutPile(int cell, ItemKind item, int count)
        {
            if (_pileItem[cell] != ItemKind.None && _pileItem[cell] != item) { throw new InvalidOperationException("違う品目の山がある"); }
            _pileItem[cell] = item;
            _pileCount[cell] += count;
            Ledger.Produce(item, count);
        }

        /// <summary>設備を完成した状態で置く（費用は払わない）。</summary>
        internal void BuildNow(int cell, StructureKind kind)
        {
            _structure[cell] = kind;
            _built[cell] = true;
            if (kind == StructureKind.Torch) { RecomputeLight(); }
        }

        /// <summary>作物を育ちきる Tick を決めて植える。</summary>
        internal void PlantNow(int cell, long readyAt) => _readyAt[cell] = readyAt;

        /// <summary>設計図に材料を全て納めた状態にする（納めた木材は「生まれた」に数える）。</summary>
        internal void DeliverNow(int cell)
        {
            var need = Rules.CostOf(_structure[cell]) - _delivered[cell];
            _delivered[cell] += need;
            Ledger.Produce(ItemKind.Wood, need);
        }

        /// <summary>設計図に材料を納めて完成させる（建設の最後の作業と同じ処理）。完成できなければ false。</summary>
        internal bool FinishNow(int cell)
        {
            DeliverNow(cell);
            if (!CanComplete(cell)) { return false; }
            CompleteStructure(cell);
            return true;
        }

        // ---- 物の出し入れ ----

        /// <summary>置き切れずに持っている物の山（置こうとしたマスと品目と数）。</summary>
        private readonly struct HeldPile
        {
            public HeldPile(int cell, ItemKind item, int count)
            {
                Cell = cell;
                Item = item;
                Count = count;
            }

            public int Cell { get; }
            public ItemKind Item { get; }
            public int Count { get; }
        }

        /// <summary>
        /// 物を cell の近くに置く。置く場所と数を全て決めてから置くので、途中で状態を変えない。
        /// <list type="number">
        /// <item>cell から歩けるマスを幅優先でたどり、その品目を置ける空き（予約された空きは除く）へ近い順に分けて置く。</item>
        /// <item>足りなければ、壁や岩の向こうも含めて地図の近い順に置く（歩いて取りに行けない所でも物は消さない）。</item>
        /// <item>それでも地図に置き切れない分は持っておき（<see cref="Held"/>）、空きができたら次の Tick の始めに置く。</item>
        /// </list>
        /// 置けないのは通常の遊びでも起きうる容量の不足なので、例外にしない（不変条件の破れと区別する）。
        /// </summary>
        internal void DropNear(int cell, ItemKind item, int count)
        {
            if (count <= 0) { return; }
            var plan = new List<(int Cell, int Count)>();
            var left = Allot(cell, item, count, walkingOnly: true, plan);
            if (left > 0) { left = Allot(cell, item, left, walkingOnly: false, plan); }
            foreach (var (c, n) in plan)
            {
                _pileItem[c] = item;
                _pileCount[c] += n;
            }

            if (left > 0) { _held.Add(new HeldPile(cell, item, left)); }
        }

        /// <summary>cell から幅優先でたどった順に、置ける数を plan に足す（plan に入れた数は空きから引く）。置き切れなかった数を返す。</summary>
        private int Allot(int cell, ItemKind item, int count, bool walkingOnly, List<(int Cell, int Count)> plan)
        {
            var seen = new bool[_tree.Length];
            var queue = new Queue<int>();
            seen[cell] = true;
            queue.Enqueue(cell);
            while (queue.Count > 0 && count > 0)
            {
                var c = queue.Dequeue();
                var free = Reservations.FreeSpaceAt(this, c, item) - Planned(plan, c);
                if (free > 0)
                {
                    var n = Math.Min(free, count);
                    plan.Add((c, n));
                    count -= n;
                }

                for (var d = 0; d < 4; d++)
                {
                    var n = Rules.Map.Neighbor(c, d);
                    if (n < 0 || seen[n] || (walkingOnly && !Walkable(n))) { continue; }
                    seen[n] = true;
                    queue.Enqueue(n);
                }
            }

            return count;
        }

        private static int Planned(List<(int Cell, int Count)> plan, int cell)
        {
            var n = 0;
            foreach (var (c, count) in plan)
            {
                if (c == cell) { n += count; }
            }

            return n;
        }

        /// <summary>置き切れずに持っている物を、空きができていれば置く（Tick の始め）。</summary>
        private void PlaceHeld()
        {
            if (_held.Count == 0) { return; }
            var held = _held.ToArray();
            _held.Clear();
            foreach (var h in held) { DropNear(h.Cell, h.Item, h.Count); }
        }

        /// <summary>山から取る（予約から減らす）。</summary>
        private void TakeFromPile(Colonist c, int cell, int count)
        {
            Reservations.Consume(c.Id, cell, count);
            if (_pileCount[cell] < count) { throw new InvalidOperationException($"マス {cell} の山 {_pileCount[cell]} から {count} は取れない"); }
            var item = _pileItem[cell];
            _pileCount[cell] -= count;
            if (_pileCount[cell] == 0) { _pileItem[cell] = ItemKind.None; }
            c.CarryItem = item;
            c.CarryCount += count;
        }

        private void RecomputeLight()
        {
            Array.Fill(_lit, false);
            var map = Rules.Map;
            var r = Rules.TorchRadius;
            for (var i = 0; i < _lit.Length; i++)
            {
                if (_structure[i] != StructureKind.Torch || !_built[i]) { continue; }
                var tx = map.XOf(i);
                var ty = map.YOf(i);
                for (var y = ty - r; y <= ty + r; y++)
                {
                    for (var x = tx - r; x <= tx + r; x++)
                    {
                        if (map.Contains(x, y)) { _lit[map.CellOf(x, y)] = true; }
                    }
                }
            }
        }
    }
}
