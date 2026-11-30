using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>皿に載った節点の多重集合（最大 <see cref="Capacity"/> 個、小さい順に並べて持つ）。</summary>
    public readonly struct PlateItems : IEquatable<PlateItems>
    {
        public const int Capacity = 3;

        private readonly int _a;
        private readonly int _b;
        private readonly int _c;

        private PlateItems(int count, int a, int b, int c)
        {
            Count = count;
            _a = a;
            _b = b;
            _c = c;
        }

        public static PlateItems Empty => default;

        public int Count { get; }

        public bool IsFull => Count >= Capacity;

        public int this[int index]
        {
            get
            {
                if (index < 0 || index >= Count) { throw new ArgumentOutOfRangeException(nameof(index)); }
                return index == 0 ? _a : index == 1 ? _b : _c;
            }
        }

        /// <summary>節点を 1 つ足した皿。満杯なら例外。</summary>
        public PlateItems With(int node)
        {
            if (IsFull) { throw new InvalidOperationException("皿が満杯です"); }
            var items = new int[Count + 1];
            for (var i = 0; i < Count; i++) { items[i] = this[i]; }
            items[Count] = node;
            Array.Sort(items);
            return new PlateItems(items.Length, items[0], items.Length > 1 ? items[1] : 0, items.Length > 2 ? items[2] : 0);
        }

        public bool Contains(int node)
        {
            for (var i = 0; i < Count; i++)
            {
                if (this[i] == node) { return true; }
            }

            return false;
        }

        /// <summary>多重集合として <paramref name="other"/> に含まれるか。</summary>
        public bool IsSubsetOf(PlateItems other)
        {
            // どちらも小さい順なので、並びを 1 回なめる
            var j = 0;
            for (var i = 0; i < Count; i++)
            {
                while (j < other.Count && other[j] < this[i]) { j++; }
                if (j >= other.Count || other[j] != this[i]) { return false; }
                j++;
            }

            return true;
        }

        /// <summary>多重集合の差（<paramref name="other"/> にあるものを 1 つずつ除く）。</summary>
        public PlateItems Without(PlateItems other)
        {
            var result = Empty;
            var used = new bool[other.Count];
            for (var i = 0; i < Count; i++)
            {
                var removed = false;
                for (var j = 0; j < other.Count && !removed; j++)
                {
                    if (!used[j] && other[j] == this[i])
                    {
                        used[j] = true;
                        removed = true;
                    }
                }

                if (!removed) { result = result.With(this[i]); }
            }

            return result;
        }

        internal void Mix(ref StateHash h)
        {
            h.Mix(Count);
            for (var i = 0; i < Count; i++) { h.Mix(this[i]); }
        }

        public bool Equals(PlateItems other) => Count == other.Count && _a == other._a && _b == other._b && _c == other._c;

        public override bool Equals(object? obj) => obj is PlateItems other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Count, _a, _b, _c);

        public static bool operator ==(PlateItems left, PlateItems right) => left.Equals(right);

        public static bool operator !=(PlateItems left, PlateItems right) => !left.Equals(right);
    }

    public enum HeldKind
    {
        None,
        Food,
        Plate,
    }

    /// <summary>
    /// 人物の手や台の上にある物（1 つまで）。食材は工程 DAG の節点と、今の節点から出る工程の進み（Tick）を持つ。
    /// 進みは食材が持つので、途中で持ち上げても残る。
    /// </summary>
    public readonly struct Held : IEquatable<Held>
    {
        private Held(HeldKind kind, int node, int progress, PlateItems plate)
        {
            Kind = kind;
            Node = node;
            Progress = progress;
            Plate = plate;
        }

        public static Held Nothing => default;

        public HeldKind Kind { get; }

        /// <summary>食材の節点（食材のときだけ意味がある）。</summary>
        public int Node { get; }

        /// <summary>今の節点から出る工程の進み（Tick）。</summary>
        public int Progress { get; }

        /// <summary>皿の中身（皿のときだけ意味がある）。</summary>
        public PlateItems Plate { get; }

        public bool IsEmpty => Kind == HeldKind.None;

        public bool IsFood => Kind == HeldKind.Food;

        public bool IsPlate => Kind == HeldKind.Plate;

        public static Held Food(int node, int progress = 0) => new(HeldKind.Food, node, progress, PlateItems.Empty);

        public static Held OfPlate(PlateItems plate) => new(HeldKind.Plate, 0, 0, plate);

        /// <summary>食材の数（皿は中身の数）。食材の保存の検査に使う。</summary>
        public int FoodCount => Kind == HeldKind.Food ? 1 : Kind == HeldKind.Plate ? Plate.Count : 0;

        internal void Mix(ref StateHash h)
        {
            h.Mix((int)Kind);
            h.Mix(Node);
            h.Mix(Progress);
            Plate.Mix(ref h);
        }

        public bool Equals(Held other) => Kind == other.Kind && Node == other.Node && Progress == other.Progress && Plate.Equals(other.Plate);

        public override bool Equals(object? obj) => obj is Held other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Node, Progress, Plate);

        public static bool operator ==(Held left, Held right) => left.Equals(right);

        public static bool operator !=(Held left, Held right) => !left.Equals(right);
    }
}
