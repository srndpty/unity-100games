using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>鉱石と木材の量の組。</summary>
    public readonly struct Cost : IEquatable<Cost>
    {
        public Cost(int ore, int wood)
        {
            Ore = ore;
            Wood = wood;
        }

        public int Ore { get; }

        public int Wood { get; }

        public bool IsZero => Ore == 0 && Wood == 0;

        public static Cost Of(ResourceKind kind, int amount) => kind == ResourceKind.Ore ? new Cost(amount, 0) : new Cost(0, amount);

        public bool Equals(Cost other) => Ore == other.Ore && Wood == other.Wood;

        public override bool Equals(object? obj) => obj is Cost c && Equals(c);

        public override int GetHashCode() => unchecked((Ore * 397) ^ Wood);

        public static bool operator ==(Cost a, Cost b) => a.Equals(b);

        public static bool operator !=(Cost a, Cost b) => !a.Equals(b);

        public override string ToString() => $"鉱 {Ore}・木 {Wood}";
    }

    /// <summary>
    /// 陣営の所持する資源と帳簿。資源を減らすのは <see cref="TrySpend"/> だけで、両方が足りるときだけ両方を一度に引く（足りなければ何も変えない）。
    /// 帳簿は「最初 ＋ 収入 − 支出 ＋ 返金 ＝ 今」を保つ（テストで全 Tick に確かめる）。
    /// </summary>
    public sealed class Treasury
    {
        internal Treasury(int ore, int wood)
        {
            if (ore < 0 || wood < 0) { throw new ArgumentOutOfRangeException(nameof(ore), "最初の資源は 0 以上"); }
            Ore = ore;
            Wood = wood;
            StartOre = ore;
            StartWood = wood;
        }

        public int Ore { get; private set; }

        public int Wood { get; private set; }

        public int StartOre { get; }

        public int StartWood { get; }

        /// <summary>納品で得た量の累計。</summary>
        public long IncomeOre { get; private set; }

        public long IncomeWood { get; private set; }

        /// <summary>支払った量の累計（生産の予約・基礎）。</summary>
        public long SpentOre { get; private set; }

        public long SpentWood { get; private set; }

        /// <summary>取り消しで返した量の累計。</summary>
        public long RefundOre { get; private set; }

        public long RefundWood { get; private set; }

        /// <summary>支払いの回数。</summary>
        public int Payments { get; private set; }

        public bool CanAfford(Cost c) => c.Ore <= Ore && c.Wood <= Wood;

        internal bool TrySpend(Cost c)
        {
            if (c.Ore < 0 || c.Wood < 0) { throw new ArgumentOutOfRangeException(nameof(c), c, "費用は 0 以上"); }
            if (!CanAfford(c)) { return false; }
            Ore -= c.Ore;
            Wood -= c.Wood;
            SpentOre += c.Ore;
            SpentWood += c.Wood;
            Payments++;
            return true;
        }

        internal void Refund(Cost c)
        {
            if (c.Ore < 0 || c.Wood < 0) { throw new ArgumentOutOfRangeException(nameof(c), c, "返金は 0 以上"); }
            Ore = checked(Ore + c.Ore);
            Wood = checked(Wood + c.Wood);
            RefundOre += c.Ore;
            RefundWood += c.Wood;
        }

        internal void Earn(ResourceKind kind, int amount)
        {
            if (amount < 0) { throw new ArgumentOutOfRangeException(nameof(amount), amount, "収入は 0 以上"); }
            if (kind == ResourceKind.Ore)
            {
                Ore = checked(Ore + amount);
                IncomeOre += amount;
            }
            else
            {
                Wood = checked(Wood + amount);
                IncomeWood += amount;
            }
        }

        /// <summary>帳簿が今の量と一致するか。</summary>
        public bool Balanced => StartOre + IncomeOre - SpentOre + RefundOre == Ore && StartWood + IncomeWood - SpentWood + RefundWood == Wood;

        internal void MixInto(ref StateHash h)
        {
            h.Mix(Ore);
            h.Mix(Wood);
            h.Mix(IncomeOre);
            h.Mix(IncomeWood);
            h.Mix(SpentOre);
            h.Mix(SpentWood);
            h.Mix(RefundOre);
            h.Mix(RefundWood);
            h.Mix(Payments);
        }
    }

    /// <summary>生産キューの先頭が止まっている理由。</summary>
    public enum QueueBlock
    {
        None = 0,

        /// <summary>人口が足りない。</summary>
        Supply,

        /// <summary>建物の周りに出る所がない。</summary>
        NoSpace,
    }

    /// <summary>
    /// 建物の生産キュー。予約の時点で費用を払い、先頭だけが進む。予約は試合の中で一意の番号を持ち、取り消しは番号で指す
    /// （先頭が完成して並びがずれても、別の予約を取り消さない）。
    /// </summary>
    public sealed class Production
    {
        private readonly List<(int Id, UnitKind Kind)> _items = new();

        public int Count => _items.Count;

        public UnitKind this[int index] => _items[index].Kind;

        /// <summary>予約の番号。</summary>
        public int EntryId(int index) => _items[index].Id;

        /// <summary>予約の番号の位置（無ければ −1）。</summary>
        public int IndexOf(int entryId)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].Id == entryId) { return i; }
            }

            return -1;
        }

        /// <summary>先頭の進み（Tick）。</summary>
        public int Progress { get; internal set; }

        /// <summary>先頭が完成したが出られずに待っている理由。</summary>
        public QueueBlock Blocked { get; internal set; }

        public bool Waiting => Blocked != QueueBlock.None;

        internal void Add(int id, UnitKind kind) => _items.Add((id, kind));

        internal UnitKind RemoveAt(int index)
        {
            var k = _items[index].Kind;
            _items.RemoveAt(index);
            if (index == 0)
            {
                Progress = 0;
                Blocked = QueueBlock.None;
            }

            return k;
        }

        internal void MixInto(ref StateHash h)
        {
            h.Mix(_items.Count);
            foreach (var (id, k) in _items)
            {
                h.Mix(id);
                h.Mix((int)k);
            }

            h.Mix(Progress);
            h.Mix((int)Blocked);
        }
    }
}
