using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>予約の種類。</summary>
    public enum ReserveKind
    {
        /// <summary>マスの山から数を取る（部分予約）。</summary>
        Pile = 0,

        /// <summary>マスへ物を置く空き（運び先）。</summary>
        Space = 1,

        /// <summary>対象（設計図・木・畑のマス・調理台・ベッド）を 1 人で使う。</summary>
        Target = 2,
    }

    /// <summary>予約 1 件。</summary>
    public readonly struct Reservation : IEquatable<Reservation>
    {
        public Reservation(int owner, ReserveKind kind, int cell, ItemKind item, int count)
        {
            Owner = owner;
            Kind = kind;
            Cell = cell;
            Item = item;
            Count = count;
        }

        public int Owner { get; }
        public ReserveKind Kind { get; }
        public int Cell { get; }
        public ItemKind Item { get; }
        public int Count { get; }

        public bool Equals(Reservation other) => Owner == other.Owner && Kind == other.Kind && Cell == other.Cell && Item == other.Item && Count == other.Count;

        public override bool Equals(object? obj) => obj is Reservation other && Equals(other);

        public override int GetHashCode() => (((((Owner * 4) + (int)Kind) * 8192) + Cell) * 8) + (int)Item + (Count * 31);

        public override string ToString() => $"{Kind} 住民{Owner} @{Cell} {Item}×{Count}";

        public static bool operator ==(Reservation left, Reservation right) => left.Equals(right);

        public static bool operator !=(Reservation left, Reservation right) => !left.Equals(right);
    }

    /// <summary>山と置き場の今の数を予約表に教える口（予約表は世界の状態を持たない）。</summary>
    internal interface IPileSource
    {
        /// <summary>マスの山の品目と数（なければ None・0）。</summary>
        (ItemKind Item, int Count) PileAt(int cell);

        /// <summary>そのマスに置ける上限（置けないマスなら 0）。</summary>
        int CapacityAt(int cell);
    }

    /// <summary>
    /// 予約表。予約の唯一の情報源で、住民は予約を内部に持たず毎回ここから読む（062）。
    /// <list type="bullet">
    /// <item>山：予約の合計 ≤ 山の数（二重予約しない）。</item>
    /// <item>空き：今の数 ＋ 置く予約の合計 ≤ 上限、品目はそろう。</item>
    /// <item>対象：1 つの対象に 1 人。</item>
    /// </list>
    /// 予約はジョブを始めるときに <see cref="TryReserveAll"/> で全てまとめて取り（1 件でも取れなければ何も取らない）、
    /// ジョブの終わりに <see cref="ReleaseOwner"/> で全て返す。
    /// </summary>
    public sealed class Reservations
    {
        private readonly List<Reservation> _list = new();

        public int Count => _list.Count;

        public Reservation this[int index] => _list[index];

        /// <summary>山のうち、まだ誰も予約していない数。</summary>
        internal int AvailableAt(IPileSource world, int cell)
        {
            var (_, count) = world.PileAt(cell);
            return count - Sum(ReserveKind.Pile, cell);
        }

        /// <summary>そのマスへまだ置ける数（品目が違えば 0）。</summary>
        internal int FreeSpaceAt(IPileSource world, int cell, ItemKind item)
        {
            var cap = world.CapacityAt(cell);
            if (cap <= 0) { return 0; }
            var (pileItem, count) = world.PileAt(cell);
            if (pileItem != ItemKind.None && pileItem != item) { return 0; }
            foreach (var r in _list)
            {
                if (r.Kind == ReserveKind.Space && r.Cell == cell && r.Item != item) { return 0; }
            }

            var free = cap - count - Sum(ReserveKind.Space, cell);
            return free < 0 ? 0 : free;
        }

        /// <summary>対象を予約している住民（いなければ −1）。</summary>
        public int TargetOwner(int cell)
        {
            foreach (var r in _list)
            {
                if (r.Kind == ReserveKind.Target && r.Cell == cell) { return r.Owner; }
            }

            return -1;
        }

        /// <summary>その住民の予約がある。</summary>
        public bool HasAny(int owner)
        {
            foreach (var r in _list)
            {
                if (r.Owner == owner) { return true; }
            }

            return false;
        }

        /// <summary>その住民の、種類とマスが一致する予約の数（なければ 0）。</summary>
        public int CountOf(int owner, ReserveKind kind, int cell)
        {
            var sum = 0;
            foreach (var r in _list)
            {
                if (r.Owner == owner && r.Kind == kind && r.Cell == cell) { sum += r.Count; }
            }

            return sum;
        }

        /// <summary>
        /// 予約をまとめて取る。1 件でも取れなければ何も取らず false（原子的）。
        /// 同じ要求の中の重なり（同じ山から 2 回など）も合わせて数える。
        /// </summary>
        internal bool TryReserveAll(IPileSource world, IReadOnlyList<Reservation> wanted)
        {
            for (var i = 0; i < wanted.Count; i++)
            {
                var w = wanted[i];
                if (w.Count < 1) { return false; }
                switch (w.Kind)
                {
                    case ReserveKind.Pile:
                        {
                            var (item, _) = world.PileAt(w.Cell);
                            if (item != w.Item) { return false; }
                            if (AvailableAt(world, w.Cell) - SumIn(wanted, i, ReserveKind.Pile, w.Cell) < w.Count) { return false; }
                            break;
                        }

                    case ReserveKind.Space:
                        if (OtherItemIn(wanted, i, w.Cell, w.Item)) { return false; }
                        if (FreeSpaceAt(world, w.Cell, w.Item) - SumIn(wanted, i, ReserveKind.Space, w.Cell) < w.Count) { return false; }
                        break;

                    case ReserveKind.Target:
                        if (TargetOwner(w.Cell) >= 0 || SumIn(wanted, i, ReserveKind.Target, w.Cell) > 0) { return false; }
                        break;

                    default:
                        return false;
                }
            }

            _list.AddRange(wanted);
            return true;
        }

        /// <summary>山から実際に取った分だけ、その住民の山の予約を減らす。予約より多くは取れない。</summary>
        internal void Consume(int owner, int cell, int count)
        {
            for (var i = 0; i < _list.Count; i++)
            {
                var r = _list[i];
                if (r.Owner != owner || r.Kind != ReserveKind.Pile || r.Cell != cell) { continue; }
                if (r.Count < count) { throw new InvalidOperationException($"予約（{r.Count}）より多く取ろうとした（{count}）"); }
                if (r.Count == count) { _list.RemoveAt(i); }
                else { _list[i] = new Reservation(owner, r.Kind, cell, r.Item, r.Count - count); }
                return;
            }

            throw new InvalidOperationException($"住民 {owner} はマス {cell} の山を予約していない");
        }

        /// <summary>置いた分だけ、その住民の空きの予約を消す。</summary>
        internal void ReleaseSpace(int owner, int cell)
        {
            _list.RemoveAll(r => r.Owner == owner && r.Kind == ReserveKind.Space && r.Cell == cell);
        }

        /// <summary>その住民の予約を全て返し、返した数を返す（2 回呼んでも 2 回目は 0 で状態は変わらない）。</summary>
        internal int ReleaseOwner(int owner) => _list.RemoveAll(r => r.Owner == owner);

        /// <summary>そのマスを対象・運び先として予約している住民（取消の通知に使う。山を取る予約は含めない。重複なし、番号の順）。</summary>
        internal List<int> UsersOf(int cell)
        {
            var owners = new List<int>();
            foreach (var r in _list)
            {
                if (r.Cell == cell && r.Kind != ReserveKind.Pile && !owners.Contains(r.Owner)) { owners.Add(r.Owner); }
            }

            owners.Sort();
            return owners;
        }

        /// <summary>不変条件を確かめ、破れていれば理由を返す（空なら正しい）。</summary>
        internal List<string> Violations(IPileSource world)
        {
            var e = new List<string>();
            foreach (var r in _list)
            {
                if (r.Count < 1) { e.Add($"数が 1 未満の予約 {r}"); }
            }

            var cells = new HashSet<int>();
            foreach (var r in _list) { cells.Add(r.Cell); }
            foreach (var cell in cells)
            {
                var (item, count) = world.PileAt(cell);
                var pile = Sum(ReserveKind.Pile, cell);
                if (pile > count) { e.Add($"マス {cell} の山の予約 {pile} が数 {count} を超えた"); }
                var targets = 0;
                var spaceItem = ItemKind.None;
                foreach (var r in _list)
                {
                    if (r.Cell != cell) { continue; }
                    if (r.Kind == ReserveKind.Target) { targets++; }
                    if (r.Kind == ReserveKind.Pile && r.Item != item) { e.Add($"マス {cell} の山の品目と予約の品目が違う {r}"); }
                    if (r.Kind == ReserveKind.Space)
                    {
                        if (spaceItem != ItemKind.None && spaceItem != r.Item) { e.Add($"マス {cell} の空きに違う品目の予約"); }
                        spaceItem = r.Item;
                    }
                }

                if (targets > 1) { e.Add($"マス {cell} の対象を {targets} 人が予約した"); }
                var space = Sum(ReserveKind.Space, cell);
                if (space > 0)
                {
                    if (item != ItemKind.None && item != spaceItem) { e.Add($"マス {cell} の山の品目と置く予約が違う"); }
                    if (count + space > world.CapacityAt(cell)) { e.Add($"マス {cell} の置く予約が上限を超えた"); }
                }
            }

            return e;
        }

        internal Reservations Clone()
        {
            var r = new Reservations();
            r._list.AddRange(_list);
            return r;
        }

        internal void Mix(ref StateHash h)
        {
            h.Mix(_list.Count);
            foreach (var r in _list)
            {
                h.Mix(r.Owner);
                h.Mix((int)r.Kind);
                h.Mix(r.Cell);
                h.Mix((int)r.Item);
                h.Mix(r.Count);
            }
        }

        private int Sum(ReserveKind kind, int cell)
        {
            var sum = 0;
            foreach (var r in _list)
            {
                if (r.Kind == kind && r.Cell == cell) { sum += r.Count; }
            }

            return sum;
        }

        private static int SumIn(IReadOnlyList<Reservation> wanted, int before, ReserveKind kind, int cell)
        {
            var sum = 0;
            for (var i = 0; i < before; i++)
            {
                if (wanted[i].Kind == kind && wanted[i].Cell == cell) { sum += wanted[i].Count; }
            }

            return sum;
        }

        /// <summary>同じ要求の中で、先に同じマスへ違う品目を置く空きの要求がある（空きの品目はそろう）。</summary>
        private static bool OtherItemIn(IReadOnlyList<Reservation> wanted, int before, int cell, ItemKind item)
        {
            for (var i = 0; i < before; i++)
            {
                if (wanted[i].Kind == ReserveKind.Space && wanted[i].Cell == cell && wanted[i].Item != item) { return true; }
            }

            return false;
        }
    }
}
