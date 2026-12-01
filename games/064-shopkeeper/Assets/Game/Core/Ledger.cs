using System;
using System.Collections.Generic;

namespace Game.Core
{
    public enum EntryKind
    {
        /// <summary>問屋から倉庫へ（数・卸値）。資金が減る。</summary>
        Buy,

        /// <summary>倉庫から棚へ。</summary>
        Shelve,

        /// <summary>棚から倉庫へ。</summary>
        Unshelve,

        /// <summary>棚の 1 個を客に売る（売値・客）。資金が増える。</summary>
        Sale,
    }

    /// <summary>台帳の 1 行（変更できない値）。<see cref="Seq"/> は台帳の通し番号。</summary>
    public readonly struct LedgerEntry : IEquatable<LedgerEntry>
    {
        public LedgerEntry(int seq, EntryKind kind, int day, int item, int quantity, int unitPrice, int visitor)
        {
            Seq = seq;
            Kind = kind;
            Day = day;
            Item = item;
            Quantity = quantity;
            UnitPrice = unitPrice;
            Visitor = visitor;
        }

        public int Seq { get; }
        public EntryKind Kind { get; }
        public int Day { get; }
        public int Item { get; }
        public int Quantity { get; }

        /// <summary>仕入れの卸値・販売の売値（移動では 0）。</summary>
        public int UnitPrice { get; }

        /// <summary>販売した客（その日の番号）。ほかは -1。</summary>
        public int Visitor { get; }

        /// <summary>資金の増減。</summary>
        public long Cash => Kind switch
        {
            EntryKind.Buy => -(long)UnitPrice * Quantity,
            EntryKind.Sale => (long)UnitPrice * Quantity,
            _ => 0,
        };

        public bool Equals(LedgerEntry other) =>
            Seq == other.Seq && Kind == other.Kind && Day == other.Day && Item == other.Item && Quantity == other.Quantity && UnitPrice == other.UnitPrice && Visitor == other.Visitor;

        public override bool Equals(object? obj) => obj is LedgerEntry other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Seq, Kind, Day, Item, Quantity, UnitPrice, Visitor);

        public override string ToString() => $"#{Seq} {Day}日目 {Kind} 品{Item} ×{Quantity} @{UnitPrice} 客{Visitor}";

        public static bool operator ==(LedgerEntry left, LedgerEntry right) => left.Equals(right);

        public static bool operator !=(LedgerEntry left, LedgerEntry right) => !left.Equals(right);
    }

    /// <summary>台帳から一意に決まる値（在庫・資金・原価）。<see cref="Ledger.Totals"/> で台帳だけから作り直し、試合の状態と照合する。</summary>
    public sealed class LedgerTotals
    {
        internal LedgerTotals(long funds, int[] warehouse, int[] shelf, int[] bought, int[] sold, long purchases, long revenue, long cogs, long remainingCost)
        {
            Funds = funds;
            Warehouse = Array.AsReadOnly(warehouse);
            Shelf = Array.AsReadOnly(shelf);
            Bought = Array.AsReadOnly(bought);
            Sold = Array.AsReadOnly(sold);
            Purchases = purchases;
            Revenue = revenue;
            Cogs = cogs;
            RemainingCost = remainingCost;
        }

        public long Funds { get; }
        public IReadOnlyList<int> Warehouse { get; }
        public IReadOnlyList<int> Shelf { get; }
        public IReadOnlyList<int> Bought { get; }
        public IReadOnlyList<int> Sold { get; }
        public long Purchases { get; }
        public long Revenue { get; }

        /// <summary>売上原価（先入先出）。</summary>
        public long Cogs { get; }

        /// <summary>残った在庫の原価（先入先出の残り）。<see cref="Cogs"/> との和は <see cref="Purchases"/>。</summary>
        public long RemainingCost { get; }
    }

    /// <summary>
    /// 在庫台帳：取引を追記するだけの列と、品ごとの先入先出のロット（原価）。
    /// 追記は <see cref="ShopRun"/> の受付を通った取引だけ（受付は在庫と資金を先に確かめる）。
    /// </summary>
    public sealed class Ledger
    {
        private readonly List<LedgerEntry> _entries = new();
        private readonly List<Lot>[] _lots = NewLots();

        public Ledger()
        {
            Entries = _entries.AsReadOnly();
        }

        public IReadOnlyList<LedgerEntry> Entries { get; }

        public int Count => _entries.Count;

        /// <summary>品の残ったロット（古い順）の原価の合計。</summary>
        public long RemainingCost(int item)
        {
            long sum = 0;
            foreach (var l in _lots[item]) { sum += (long)l.Quantity * l.UnitCost; }
            return sum;
        }

        /// <summary>品の残ったロットの数の合計（倉庫 + 棚 + 取り置き）。</summary>
        public int LotQuantity(int item)
        {
            var n = 0;
            foreach (var l in _lots[item]) { n += l.Quantity; }
            return n;
        }

        public Ledger Clone()
        {
            var c = new Ledger();
            c._entries.AddRange(_entries);
            for (int i = 0; i < _lots.Length; i++)
            {
                foreach (var l in _lots[i]) { c._lots[i].Add(l); }
            }

            return c;
        }

        /// <summary>追記する。販売なら先入先出で原価を払い出し、その額を返す（ほかは 0）。</summary>
        internal long Append(EntryKind kind, int day, int item, int quantity, int unitPrice, int visitor)
        {
            var e = new LedgerEntry(_entries.Count, kind, day, item, quantity, unitPrice, visitor);
            _entries.Add(e);
            return ApplyLots(_lots, e);
        }

        /// <summary>台帳の行だけから在庫・資金・原価を作り直す（試合の状態とは独立）。</summary>
        public LedgerTotals Totals(long startFunds)
        {
            var n = ShopConfig.ItemCount;
            var warehouse = new int[n];
            var shelf = new int[n];
            var bought = new int[n];
            var sold = new int[n];
            var lots = NewLots();
            long funds = startFunds, purchases = 0, revenue = 0, cogs = 0;
            foreach (var e in _entries)
            {
                funds += e.Cash;
                switch (e.Kind)
                {
                    case EntryKind.Buy:
                        warehouse[e.Item] += e.Quantity;
                        bought[e.Item] += e.Quantity;
                        purchases += (long)e.UnitPrice * e.Quantity;
                        break;
                    case EntryKind.Shelve:
                        warehouse[e.Item] -= e.Quantity;
                        shelf[e.Item] += e.Quantity;
                        break;
                    case EntryKind.Unshelve:
                        shelf[e.Item] -= e.Quantity;
                        warehouse[e.Item] += e.Quantity;
                        break;
                    case EntryKind.Sale:
                        shelf[e.Item] -= e.Quantity;
                        sold[e.Item] += e.Quantity;
                        revenue += (long)e.UnitPrice * e.Quantity;
                        break;
                    default:
                        throw new InvalidOperationException($"未知の取引 {e.Kind}");
                }

                cogs += ApplyLots(lots, e);
            }

            long remaining = 0;
            foreach (var list in lots)
            {
                foreach (var l in list) { remaining += (long)l.Quantity * l.UnitCost; }
            }

            return new LedgerTotals(funds, warehouse, shelf, bought, sold, purchases, revenue, cogs, remaining);
        }

        private static List<Lot>[] NewLots()
        {
            var a = new List<Lot>[ShopConfig.ItemCount];
            for (int i = 0; i < a.Length; i++) { a[i] = new List<Lot>(); }
            return a;
        }

        private static long ApplyLots(List<Lot>[] lots, LedgerEntry e)
        {
            if (e.Kind == EntryKind.Buy)
            {
                lots[e.Item].Add(new Lot(e.Quantity, e.UnitPrice));
                return 0;
            }

            if (e.Kind != EntryKind.Sale) { return 0; }
            var list = lots[e.Item];
            var need = e.Quantity;
            long cost = 0;
            while (need > 0)
            {
                if (list.Count == 0) { throw new InvalidOperationException($"品 {e.Item} のロットが足りません（{e}）"); }
                var head = list[0];
                var take = Math.Min(need, head.Quantity);
                cost += (long)take * head.UnitCost;
                need -= take;
                if (take == head.Quantity) { list.RemoveAt(0); }
                else { list[0] = new Lot(head.Quantity - take, head.UnitCost); }
            }

            return cost;
        }

        private readonly struct Lot
        {
            public Lot(int quantity, int unitCost)
            {
                Quantity = quantity;
                UnitCost = unitCost;
            }

            public int Quantity { get; }
            public int UnitCost { get; }
        }
    }
}
