using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 所持品の取引：取り除く物の列と加える物の列（と枠の増加）。<see cref="Inventory.TryApply"/> が所持品の写しに
    /// 取り除く → 枠を増やす → 加える の順に当て、全て成り立ったときだけ一度に置き換える。所持品の増減は全てこの口を通る。
    /// </summary>
    public sealed class Transaction
    {
        private readonly List<(ItemKind Item, int Count, int Slot)> _removes = new();
        private readonly List<(ItemKind Item, int Count)> _adds = new();

        /// <summary>取り除く物（Slot は枠の番号、-1 ならどの枠からでも）。</summary>
        public IReadOnlyList<(ItemKind Item, int Count, int Slot)> Removes => _removes.AsReadOnly();

        public IReadOnlyList<(ItemKind Item, int Count)> Adds => _adds.AsReadOnly();

        /// <summary>増やす枠の数。</summary>
        public int AddSlots { get; private set; }

        public Transaction Remove(ItemKind item, int count, int slot = -1)
        {
            _removes.Add((item, count, slot));
            return this;
        }

        public Transaction Add(ItemKind item, int count)
        {
            _adds.Add((item, count));
            return this;
        }

        public Transaction GrowSlots(int count)
        {
            AddSlots += count;
            return this;
        }
    }

    /// <summary>
    /// 所持品。枠ごとに 1 品目、品目ごとの重ね上限まで。変更は <see cref="TryApply"/> だけ（Core の中だけ）で、外へは読む口だけを出す（042）。
    /// 取り除く順：その品目の枠のうち数の少ない枠から（同じ数なら番号の小さい枠）。空いた枠は空になる。
    /// 加える順：同じ品目の枠を番号の小さい順に上限まで埋め、残りを空いた枠に番号の小さい順で入れる。
    /// </summary>
    public sealed class Inventory
    {
        private readonly ItemKind[] _items = new ItemKind[SurvivalConfig.MaxSlots];
        private readonly int[] _counts = new int[SurvivalConfig.MaxSlots];

        internal Inventory(int slots) => SlotCount = slots;

        private Inventory(Inventory other)
        {
            Array.Copy(other._items, _items, _items.Length);
            Array.Copy(other._counts, _counts, _counts.Length);
            SlotCount = other.SlotCount;
            Version = other.Version;
        }

        /// <summary>使える枠の数。</summary>
        public int SlotCount { get; private set; }

        /// <summary>変わるたびに増える版（表示の書き換えの要否に使う、032）。</summary>
        public int Version { get; private set; }

        public ItemKind ItemAt(int slot) => slot >= 0 && slot < SlotCount ? _items[slot] : ItemKind.None;

        public int CountAt(int slot) => slot >= 0 && slot < SlotCount ? _counts[slot] : 0;

        /// <summary>品目の合計（全ての枠）。</summary>
        public int Total(ItemKind item)
        {
            var n = 0;
            for (var i = 0; i < SlotCount; i++)
            {
                if (_items[i] == item) { n += _counts[i]; }
            }

            return n;
        }

        /// <summary>空いている枠の数。</summary>
        public int FreeSlots
        {
            get
            {
                var n = 0;
                for (var i = 0; i < SlotCount; i++)
                {
                    if (_items[i] == ItemKind.None) { n++; }
                }

                return n;
            }
        }

        internal Inventory Clone() => new(this);

        /// <summary>取引が成り立つかだけを返す（所持品は変えない）。</summary>
        internal Reject Check(Transaction t, SurvivalRules rules) => Clone().ApplyInPlace(t, rules);

        /// <summary>取引を当てる。成り立たなければ理由を返し、所持品は一切変えない。</summary>
        internal Reject TryApply(Transaction t, SurvivalRules rules)
        {
            var scratch = Clone();
            var r = scratch.ApplyInPlace(t, rules);
            if (r != Reject.None) { return r; }
            Array.Copy(scratch._items, _items, _items.Length);
            Array.Copy(scratch._counts, _counts, _counts.Length);
            SlotCount = scratch.SlotCount;
            Version++;
            return Reject.None;
        }

        private Reject ApplyInPlace(Transaction t, SurvivalRules rules)
        {
            foreach (var (item, count, slot) in t.Removes)
            {
                if (!Kinds.IsItem(item) || count < 1) { return Reject.BadCommand; }
                if (slot >= 0)
                {
                    if (slot >= SlotCount || _items[slot] != item || _counts[slot] < count) { return Reject.MissingInput; }
                    Take(slot, count);
                    continue;
                }

                if (Total(item) < count) { return Reject.MissingInput; }
                var left = count;
                while (left > 0)
                {
                    var best = -1;
                    for (var i = 0; i < SlotCount; i++)
                    {
                        if (_items[i] == item && (best < 0 || _counts[i] < _counts[best])) { best = i; }
                    }

                    var n = Math.Min(left, _counts[best]);
                    Take(best, n);
                    left -= n;
                }
            }

            if (t.AddSlots != 0)
            {
                if (t.AddSlots < 0 || SlotCount + t.AddSlots > SurvivalConfig.MaxSlots) { return Reject.BadCommand; }
                SlotCount += t.AddSlots;
            }

            foreach (var (item, count) in t.Adds)
            {
                if (!Kinds.IsItem(item) || count < 1) { return Reject.BadCommand; }
                var limit = rules.StackLimit(item);
                var left = count;
                for (var i = 0; i < SlotCount && left > 0; i++)
                {
                    if (_items[i] != item) { continue; }
                    var n = Math.Min(left, limit - _counts[i]);
                    if (n <= 0) { continue; }
                    _counts[i] += n;
                    left -= n;
                }

                for (var i = 0; i < SlotCount && left > 0; i++)
                {
                    if (_items[i] != ItemKind.None) { continue; }
                    var n = Math.Min(left, limit);
                    _items[i] = item;
                    _counts[i] = n;
                    left -= n;
                }

                if (left > 0) { return Reject.NoSpace; }
            }

            return Reject.None;
        }

        private void Take(int slot, int count)
        {
            _counts[slot] -= count;
            if (_counts[slot] == 0) { _items[slot] = ItemKind.None; }
        }

        internal void Mix(ref StateHash h)
        {
            h.Mix(SlotCount);
            for (var i = 0; i < SlotCount; i++)
            {
                h.Mix((int)_items[i]);
                h.Mix(_counts[i]);
            }
        }

        /// <summary>不変条件の破れ（空なら正しい）。</summary>
        internal void Violations(SurvivalRules rules, List<string> e)
        {
            for (var i = 0; i < SurvivalConfig.MaxSlots; i++)
            {
                var item = _items[i];
                var count = _counts[i];
                if (i >= SlotCount)
                {
                    if (item != ItemKind.None || count != 0) { e.Add($"使えない枠 {i} に物がある"); }
                    continue;
                }

                if (item == ItemKind.None)
                {
                    if (count != 0) { e.Add($"空の枠 {i} の数が {count}"); }
                }
                else if (count < 1 || count > rules.StackLimit(item))
                {
                    e.Add($"枠 {i} の {item} ×{count} が重ね上限の範囲外");
                }
            }
        }
    }
}
