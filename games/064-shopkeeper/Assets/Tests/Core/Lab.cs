using System;
using System.Collections.Generic;
using System.Linq;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る道具と、乱択の通し・不変条件の検査。</summary>
    internal static class Lab
    {
        /// <summary>何も買わない重みを 0 にした規則（棚に品があれば客は必ず手に取る）。</summary>
        public static ShopRules Eager(Action<ShopConfig>? tweak = null)
        {
            var c = new ShopConfig { BrowseWeight = 0 };
            tweak?.Invoke(c);
            return ShopRules.Create(c);
        }

        /// <summary>朝に薬草（全ての客の予算に入る）を仕入れて棚に並べ、開店した店。</summary>
        public static ShopRun OpenWithHerbs(ShopRules? rules = null, int seed = 7, int count = 5)
        {
            var s = new ShopRun(rules ?? Eager(), seed);
            Assert.That(s.Buy(0, count).Accepted, Is.True);
            Assert.That(s.Shelve(0, count).Accepted, Is.True);
            Assert.That(s.Open().Accepted, Is.True);
            return s;
        }

        /// <summary>品を手に取る客が来るまで迎える（見るだけの客は飛ばす）。</summary>
        public static Deal NextDeal(ShopRun s)
        {
            for (int i = 0; i < 100; i++)
            {
                Assert.That(s.NextCustomer().Accepted, Is.True);
                if (s.Deal != null) { return s.Deal; }
                Assert.That(s.Phase, Is.EqualTo(Phase.Business), "客が品を手に取る前に店が閉まった");
            }

            throw new InvalidOperationException("品を手に取る客が来ない");
        }

        /// <summary>台帳だけから作り直した値と、試合の状態が一致する（取り置きの 1 個は棚に数える）。</summary>
        public static void AssertLedgerMatches(ShopRun s)
        {
            var t = s.Ledger.Totals(s.Rules.StartFunds);
            Assert.That(t.Funds, Is.EqualTo(s.Funds), "資金");
            for (int i = 0; i < ShopConfig.ItemCount; i++)
            {
                Assert.That(t.Warehouse[i], Is.EqualTo(s.Warehouse[i]), $"品 {i} の倉庫");
                Assert.That(t.Shelf[i], Is.EqualTo(s.OnShelf(i)), $"品 {i} の棚（取り置きを含む）");
                Assert.That(t.Bought[i], Is.EqualTo(t.Sold[i] + s.Warehouse[i] + s.OnShelf(i)), $"品 {i}：仕入れ ＝ 販売 ＋ 倉庫 ＋ 棚");
                Assert.That(s.Ledger.LotQuantity(i), Is.EqualTo(s.Warehouse[i] + s.OnShelf(i)), $"品 {i} のロット");
                Assert.That(s.Warehouse[i], Is.GreaterThanOrEqualTo(0));
                Assert.That(s.Shelf[i], Is.GreaterThanOrEqualTo(0));
            }

            Assert.That(t.Cogs + t.RemainingCost, Is.EqualTo(t.Purchases), "売上原価 ＋ 残りの原価 ＝ 仕入れ");
            Assert.That(s.Funds, Is.EqualTo(s.Rules.StartFunds - t.Purchases + t.Revenue), "資金 ＝ 初期 − 仕入れ ＋ 販売");
            Assert.That(s.Stats.Sum(d => d.Revenue), Is.EqualTo(t.Revenue), "日ごとの売上の和");
            Assert.That(s.Stats.Sum(d => d.Cogs), Is.EqualTo(t.Cogs), "日ごとの原価の和");
            Assert.That(s.Stats.Sum(d => d.Purchases), Is.EqualTo(t.Purchases), "日ごとの仕入れの和");
            Assert.That(s.Funds, Is.GreaterThanOrEqualTo(0));
            Assert.That(s.WarehouseTotal, Is.LessThanOrEqualTo(s.Rules.WarehouseCapacity));
            Assert.That(s.ShelfKinds, Is.LessThanOrEqualTo(ShopConfig.ShelfKinds));

            // 販売は客ごとに高々 1 回
            var sales = s.Ledger.Entries.Where(e => e.Kind == EntryKind.Sale).Select(e => (e.Day, e.Visitor)).ToList();
            Assert.That(sales.Distinct().Count(), Is.EqualTo(sales.Count), "同じ客に 2 回売った");
        }

        /// <summary>
        /// 乱択の通し：毎命令の後に台帳との一致を確かめ、拒否なら状態とハッシュが変わらないことを確かめる。
        /// 終わりまで進めて最終の状態を返す。
        /// </summary>
        public static ShopRun RandomRun(ShopRules rules, int seed, int commandSeed, Action<ShopRun>? each = null)
        {
            var s = new ShopRun(rules, seed);
            var rng = new RandomSeries(commandSeed);
            for (int step = 0; step < 20_000 && !s.Finished; step++)
            {
                var before = s.StateHash();
                var clone = s.Clone();
                var o = RandomCommand(s, rng);
                if (!o.Accepted)
                {
                    Assert.That(s.StateHash(), Is.EqualTo(before), $"拒否（{o.Reason}）で状態が変わった");
                    Assert.That(clone.StateHash(), Is.EqualTo(before));
                }

                AssertLedgerMatches(s);
                each?.Invoke(s);
            }

            Assert.That(s.Finished, Is.True, "通しが終わらない");
            return s;
        }

        private static Outcome RandomCommand(ShopRun s, RandomSeries rng)
        {
            var item = rng.Range(-1, ShopConfig.ItemCount);
            var qty = rng.Range(0, 4);
            switch (s.Phase)
            {
                case Phase.Morning:
                    return rng.Next(40) switch
                    {
                        < 14 => s.Buy(item, qty),
                        < 28 => s.Shelve(item, qty),
                        < 31 => s.Unshelve(item, qty),
                        < 36 => s.SetTag(item, rng.Range(9, 42) * 5),
                        36 => s.Offer(10),
                        37 => s.NextDay(),
                        _ => s.Open(),
                    };
                case Phase.Business:
                    if (s.Deal == null) { return rng.Next(8) == 0 ? s.Buy(0, 1) : s.NextCustomer(); }
                    return rng.Next(10) switch
                    {
                        0 => s.Decline(),
                        1 or 2 => s.Accept(),
                        3 => s.NextCustomer(),
                        4 => s.Offer(rng.Range(-5, 5)),
                        _ => s.Offer((int)(s.Deal.Value * rng.Range(50, 160) / 100)),
                    };
                case Phase.Night:
                    return rng.Next(5) == 0 ? s.Open() : s.NextDay();
                default:
                    return s.NextDay();
            }
        }

        public static uint HashOf(IEnumerable<LedgerEntry> entries)
        {
            var h = TileMotion.StateHash.Start();
            foreach (var e in entries)
            {
                h.Mix((int)e.Kind);
                h.Mix(e.Day);
                h.Mix(e.Item);
                h.Mix(e.Quantity);
                h.Mix(e.UnitPrice);
                h.Mix(e.Visitor);
            }

            return h.Value;
        }
    }
}
