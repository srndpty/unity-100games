using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>物 1 つ。番号は作られた順の通し番号で、搬送の順序と消失を確かめるのに使う。</summary>
    public readonly struct Item : IEquatable<Item>
    {
        public Item(int id, ItemKind kind)
        {
            Id = id;
            Kind = kind;
        }

        public int Id { get; }

        public ItemKind Kind { get; }

        public bool Equals(Item other) => Id == other.Id && Kind == other.Kind;

        public override bool Equals(object? obj) => obj is Item other && Equals(other);

        public override int GetHashCode() => (Id * 8) + (int)Kind;

        public override string ToString() => $"#{Id}:{Kind}";

        public static bool operator ==(Item left, Item right) => left.Equals(right);

        public static bool operator !=(Item left, Item right) => !left.Equals(right);
    }

    /// <summary>コンベヤの上の物。位置はマスの入口からの距離（0〜<see cref="FactoryConfig.CellLength"/> − 1）。</summary>
    public readonly struct BeltItem : IEquatable<BeltItem>
    {
        public BeltItem(Item item, int position)
        {
            Item = item;
            Position = position;
        }

        public Item Item { get; }

        public int Position { get; }

        internal BeltItem At(int position) => new(Item, position);

        public bool Equals(BeltItem other) => Item == other.Item && Position == other.Position;

        public override bool Equals(object? obj) => obj is BeltItem other && Equals(other);

        public override int GetHashCode() => (Item.GetHashCode() * 397) + Position;

        public override string ToString() => $"{Item}@{Position}";

        public static bool operator ==(BeltItem left, BeltItem right) => left.Equals(right);

        public static bool operator !=(BeltItem left, BeltItem right) => !left.Equals(right);
    }

    /// <summary>機械の 1 Tick の状態。計測で数える。</summary>
    public enum MachineStatus
    {
        /// <summary>生産が進んだ。</summary>
        Working = 0,

        /// <summary>材料が足りず作り始められない。</summary>
        Starved = 1,

        /// <summary>出力の置き場が満杯で完成品を出せない。</summary>
        Blocked = 2,
    }

    /// <summary>
    /// 置いた建物（1 マス）。状態の変更は Core の段（<see cref="MachineStep"/>・<see cref="Handoff"/>・<see cref="BeltStep"/>）と命令だけが行う。
    /// 読み取りの窓口は書き換えられない型で公開する（012・032）。
    /// </summary>
    public sealed class Building
    {
        public const int StallScale = 4096;

        private readonly List<BeltItem> _belt = new();
        private readonly List<Item> _inA = new();
        private readonly List<Item> _inB = new();
        private readonly List<Item> _out = new();
        private readonly ReadOnlyCollection<BeltItem> _beltView;
        private readonly ReadOnlyCollection<Item> _inAView;
        private readonly ReadOnlyCollection<Item> _inBView;
        private readonly ReadOnlyCollection<Item> _outView;
        private readonly byte[] _ring;
        private readonly int[] _statusCounts = new int[3];

        // 窓の各 Tick の（工程, 状態）の組の数。番号は（工程 + 1）× 3 ＋ 状態で、工程のない Tick（まだ作っていない精錬炉）は 0〜2
        private readonly int[] _stageCounts = new int[(Meter.Stages + 1) * 3];

        internal Building(BuildingKind kind, int cell, Dir dir, int window, int serial)
        {
            Kind = kind;
            Cell = cell;
            Dir = dir;
            Serial = serial;
            _beltView = _belt.AsReadOnly();
            _inAView = _inA.AsReadOnly();
            _inBView = _inB.AsReadOnly();
            _outView = _out.AsReadOnly();
            _ring = IsMachine ? new byte[window] : Array.Empty<byte>();
            Turn = Dirs.Count - 1;
        }

        public BuildingKind Kind { get; }

        public int Cell { get; }

        public Dir Dir { get; internal set; }

        /// <summary>置いた順の通し番号（撤去して置き直すと新しい番号）。</summary>
        public int Serial { get; }

        public bool IsMachine => Kind == BuildingKind.Miner || Kind == BuildingKind.Smelter || Kind == BuildingKind.Assembler;

        /// <summary>コンベヤの物（先頭 ＝ 一番進んだ物から順）。</summary>
        public IReadOnlyList<BeltItem> BeltItems => _beltView;

        /// <summary>コンベヤの先頭が止まっていた割合の指数移動平均（0〜<see cref="StallScale"/>、<see cref="StallToward"/>）。滞留の表示に使う。</summary>
        public int Stall { get; internal set; }

        /// <summary>分岐が持っている物。</summary>
        public Item? Held { get; internal set; }

        /// <summary>分岐が次に試す側（0 ＝ 左、1 ＝ 右）。出せたときだけ反対側へ進む。</summary>
        public int NextSide { get; internal set; }

        /// <summary>受け取る側の番：最後に受け取った隣の向き（次はその次の向きから探す）。</summary>
        public int Turn { get; internal set; }

        /// <summary>精錬炉の鉱石、組立機の鉄板の入力の置き場。</summary>
        public IReadOnlyList<Item> InputA => _inAView;

        /// <summary>組立機の銅板の入力の置き場。</summary>
        public IReadOnlyList<Item> InputB => _inBView;

        public IReadOnlyList<Item> Output => _outView;

        /// <summary>作っている物（作っていなければ null）。</summary>
        public ItemKind? Making { get; internal set; }

        /// <summary>精錬炉が最後に作り始めた鉱石（工程の分類に使う。まだ作っていなければ null）。</summary>
        public ItemKind? Recipe { get; internal set; }

        /// <summary>作っている物の進み（Tick、1〜所要）。</summary>
        public int Progress { get; internal set; }

        /// <summary>直近の Tick の状態（置いた直後は <see cref="MachineStatus.Starved"/>）。</summary>
        public MachineStatus Status { get; internal set; } = MachineStatus.Starved;

        /// <summary>計測の窓の中で数えた Tick の数（置いてからの Tick と窓の短い方）。</summary>
        public int Samples { get; private set; }

        /// <summary>窓の中でその状態だった Tick の数（工程を問わない）。</summary>
        public int CountOf(MachineStatus status) => _statusCounts[(int)status];

        /// <summary>
        /// 窓の中で、その工程としてその状態だった Tick の数。精錬炉は鉱石の種類を替えると工程が替わるが、替える前の Tick は前の工程のまま数え、
        /// 窓から出るときも記録した工程から引く。
        /// </summary>
        public int CountOf(Stage stage, MachineStatus status) => _stageCounts[Code(stage, status)];

        /// <summary>窓の中で、その工程だった Tick の数。</summary>
        public int SamplesOf(Stage stage) => CountOf(stage, MachineStatus.Working) + CountOf(stage, MachineStatus.Starved) + CountOf(stage, MachineStatus.Blocked);

        /// <summary>
        /// 滞留の指数移動平均を 1 Tick 進める（重み 1/32）。差を 32 で割った量を、増えるときは切り上げ・減るときは切り捨て（負の向きへ）で足すので、
        /// どちらの向きにも毎 Tick 少なくとも 1 近づき、目標を越えない。止まり続ければ <see cref="StallScale"/> に、流れ続ければ 0 に届く。
        /// </summary>
        public static int StallToward(int stall, bool stuck)
        {
            var d = (stuck ? StallScale : 0) - stall;
            return stall + (d > 0 ? (d + 31) >> 5 : d >> 5);
        }

        private static int Code(Stage? stage, MachineStatus status) => ((stage.HasValue ? (int)stage.Value + 1 : 0) * 3) + (int)status;

        internal List<BeltItem> BeltList => _belt;

        internal List<Item> InA => _inA;

        internal List<Item> InB => _inB;

        internal List<Item> Out => _out;

        /// <summary>この Tick の状態とその時点の工程を計測の窓に記録する（窓の位置は試合の Tick から）。</summary>
        internal void Record(MachineStatus status, Stage? stage, long tick)
        {
            Status = status;
            var slot = (int)(tick % _ring.Length);
            if (Samples == _ring.Length)
            {
                var old = _ring[slot];
                _stageCounts[old]--;
                _statusCounts[old % 3]--;
            }
            else { Samples++; }

            var code = Code(stage, status);
            _ring[slot] = (byte)code;
            _stageCounts[code]++;
            _statusCounts[(int)status]++;
        }

        /// <summary>この建物が持つ物の数（品目ごとに足す）。保存則の「存在する数」に使う。</summary>
        internal void CountItems(long[] counts)
        {
            foreach (var b in _belt) { counts[(int)b.Item.Kind]++; }
            if (Held is { } h) { counts[(int)h.Kind]++; }
            foreach (var i in _inA) { counts[(int)i.Kind]++; }
            foreach (var i in _inB) { counts[(int)i.Kind]++; }
            foreach (var i in _out) { counts[(int)i.Kind]++; }
        }

        /// <summary>持っている物を全て取り出して空にする（撤去）。</summary>
        internal List<Item> TakeAll()
        {
            var all = new List<Item>();
            foreach (var b in _belt) { all.Add(b.Item); }
            if (Held is { } h) { all.Add(h); }
            all.AddRange(_inA);
            all.AddRange(_inB);
            all.AddRange(_out);
            _belt.Clear();
            _inA.Clear();
            _inB.Clear();
            _out.Clear();
            Held = null;
            return all;
        }

        internal Building Clone()
        {
            var c = new Building(Kind, Cell, Dir, _ring.Length, Serial)
            {
                Stall = Stall,
                Held = Held,
                NextSide = NextSide,
                Turn = Turn,
                Making = Making,
                Recipe = Recipe,
                Progress = Progress,
                Status = Status,
                Samples = Samples,
            };
            c._belt.AddRange(_belt);
            c._inA.AddRange(_inA);
            c._inB.AddRange(_inB);
            c._out.AddRange(_out);
            Array.Copy(_ring, c._ring, _ring.Length);
            Array.Copy(_statusCounts, c._statusCounts, _statusCounts.Length);
            Array.Copy(_stageCounts, c._stageCounts, _stageCounts.Length);
            return c;
        }

        internal void Mix(ref TileMotion.StateHash h)
        {
            h.Mix((int)Kind);
            h.Mix(Cell);
            h.Mix((int)Dir);
            h.Mix(Serial);
            h.Mix(Stall);
            h.Mix(Held.HasValue);
            if (Held is { } held) { MixItem(ref h, held); }
            h.Mix(NextSide);
            h.Mix(Turn);
            h.Mix(Making.HasValue ? (int)Making.Value : -1);
            h.Mix(Recipe.HasValue ? (int)Recipe.Value : -1);
            h.Mix(Progress);
            h.Mix((int)Status);
            h.Mix(Samples);
            h.Mix(_belt.Count);
            foreach (var b in _belt)
            {
                MixItem(ref h, b.Item);
                h.Mix(b.Position);
            }

            MixList(ref h, _inA);
            MixList(ref h, _inB);
            MixList(ref h, _out);
            foreach (var s in _ring) { h.Mix(s); }
        }

        private static void MixList(ref TileMotion.StateHash h, List<Item> list)
        {
            h.Mix(list.Count);
            foreach (var i in list) { MixItem(ref h, i); }
        }

        private static void MixItem(ref TileMotion.StateHash h, Item i)
        {
            h.Mix(i.Id);
            h.Mix((int)i.Kind);
        }
    }
}
