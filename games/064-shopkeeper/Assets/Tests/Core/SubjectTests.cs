using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有のテスト：販売後の在庫減算が一回／資金不足の仕入れ不可／交渉失敗時の状態ロールバック。</summary>
    public sealed class SubjectTests
    {
        // ---- 販売後の在庫減算が一回 ----

        [Test]
        public void SaleRemovesOneFromShelfAndWritesOneLine()
        {
            var s = Lab.OpenWithHerbs();
            var d = Lab.NextDeal(s);
            Assert.That(s.Shelf[0], Is.EqualTo(4), "手に取った 1 個は取り置き");
            Assert.That(s.OnShelf(0), Is.EqualTo(5), "台帳から見た棚は取り置きを含む");
            var lines = s.Ledger.Count;
            var funds = s.Funds;

            Assert.That(s.Offer(d.Expect).Accepted, Is.True);
            Assert.That(d.State, Is.EqualTo(DealState.Sold));
            Assert.That(s.Shelf[0], Is.EqualTo(4));
            Assert.That(s.OnShelf(0), Is.EqualTo(4));
            Assert.That(s.Ledger.Count, Is.EqualTo(lines + 1));
            var e = s.Ledger.Entries[lines];
            Assert.That(e.Kind, Is.EqualTo(EntryKind.Sale));
            Assert.That(e.Quantity, Is.EqualTo(1));
            Assert.That(e.UnitPrice, Is.EqualTo(d.Expect));
            Assert.That(s.Funds, Is.EqualTo(funds + d.Expect));
            Lab.AssertLedgerMatches(s);
        }

        [Test]
        public void SettlingTwiceIsRejectedWithoutChange()
        {
            var s = Lab.OpenWithHerbs();
            var d = Lab.NextDeal(s);
            Assert.That(s.Offer(d.Limit).Accepted, Is.True);
            if (d.State == DealState.Countered) { Assert.That(s.Accept().Accepted, Is.True); }
            Assert.That(d.State, Is.EqualTo(DealState.Sold));
            var hash = s.StateHash();
            var lines = s.Ledger.Count;

            // 同じ交渉をもう一度成立させる・出し直す・断る
            Assert.That(s.Accept().Reason, Is.EqualTo(Reject.NoDeal));
            Assert.That(s.Offer(1).Reason, Is.EqualTo(Reject.NoDeal));
            Assert.That(s.Decline().Reason, Is.EqualTo(Reject.NoDeal));
            Assert.That(s.StateHash(), Is.EqualTo(hash));
            Assert.That(s.Ledger.Count, Is.EqualTo(lines));
            Assert.That(s.Ledger.Entries.Count(x => x.Kind == EntryKind.Sale), Is.EqualTo(1));
            Lab.AssertLedgerMatches(s);
        }

        [Test]
        public void AcceptWithoutCounterIsRejected()
        {
            var s = Lab.OpenWithHerbs();
            Lab.NextDeal(s);
            var hash = s.StateHash();
            Assert.That(s.Accept().Reason, Is.EqualTo(Reject.NoCounter));
            Assert.That(s.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void RandomRunsSellEachVisitorAtMostOnce([Values(1, 2, 3, 4, 5)] int seed)
        {
            var s = Lab.RandomRun(ShopRules.Default, seed, seed * 31);
            var sales = s.Ledger.Entries.Where(e => e.Kind == EntryKind.Sale).ToList();
            Assert.That(sales.Select(e => (e.Day, e.Visitor)).Distinct().Count(), Is.EqualTo(sales.Count));
            Assert.That(s.Stats.Sum(d => d.Sold), Is.EqualTo(sales.Count));
        }

        // ---- 資金不足の仕入れ不可 ----

        [Test]
        public void BuyingExactlyTheFundsIsAcceptedOneShortIsRejected()
        {
            var probe = new ShopRun(ShopRules.Default, 3);
            var price = probe.Plan.Wholesale(9);

            // 指輪 2 個ちょうどの資金
            var exact = new ShopRun(ShopRules.Create(new ShopConfig { StartFunds = price * 2 }), 3);
            Assert.That(exact.Buy(9, 2).Accepted, Is.True);
            Assert.That(exact.Funds, Is.EqualTo(0));

            var shortRun = new ShopRun(ShopRules.Create(new ShopConfig { StartFunds = (price * 2) - 1 }), 3);
            var hash = shortRun.StateHash();
            var o = shortRun.Buy(9, 2);
            Assert.That(o.Reason, Is.EqualTo(Reject.NoFunds));
            Assert.That(shortRun.StateHash(), Is.EqualTo(hash), "拒否で状態が変わらない");
            Assert.That(shortRun.Funds, Is.EqualTo((price * 2) - 1));
            Assert.That(shortRun.Warehouse[9], Is.EqualTo(0));
            Assert.That(shortRun.SupplyLeft[9], Is.EqualTo(ShopRules.Default.Item(9).Supply));
            Assert.That(shortRun.Ledger.Count, Is.EqualTo(0));
            Assert.That(shortRun.Events.Single().Reason, Is.EqualTo(Reject.NoFunds));

            // 1 個なら買える
            Assert.That(shortRun.Buy(9, 1).Accepted, Is.True);
        }

        [Test]
        public void HugeQuantitiesAreRejectedWithoutOverflow()
        {
            var s = new ShopRun(ShopRules.Default, 1);
            var hash = s.StateHash();
            Assert.That(s.Buy(9, int.MaxValue).Reason, Is.EqualTo(Reject.NoSupply));
            Assert.That(s.Buy(0, 0).Reason, Is.EqualTo(Reject.BadQuantity));
            Assert.That(s.Buy(0, -1).Reason, Is.EqualTo(Reject.BadQuantity));
            Assert.That(s.Buy(-1, 1).Reason, Is.EqualTo(Reject.BadItem));
            Assert.That(s.Buy(ShopConfig.ItemCount, 1).Reason, Is.EqualTo(Reject.BadItem));
            Assert.That(s.Shelve(0, int.MaxValue).Reason, Is.EqualTo(Reject.NotInWarehouse));
            Assert.That(s.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void SpendingDownToZeroBlocksFurtherBuys()
        {
            var s = new ShopRun(ShopRules.Default, 11);
            for (int guard = 0; guard < 1000; guard++)
            {
                var bought = false;
                for (int i = 0; i < ShopConfig.ItemCount; i++)
                {
                    if (s.Buy(i, 1).Accepted) { bought = true; }
                }

                if (!bought) { break; }
            }

            for (int i = 0; i < ShopConfig.ItemCount; i++)
            {
                var r = s.CheckBuy(i, 1);
                Assert.That(new[] { Reject.NoFunds, Reject.NoSupply, Reject.WarehouseFull }, Has.Member(r));
                if (r == Reject.NoFunds) { Assert.That(s.Plan.Wholesale(i), Is.GreaterThan(s.Funds)); }
            }

            Assert.That(s.Funds, Is.GreaterThanOrEqualTo(0));
            Lab.AssertLedgerMatches(s);
        }

        // ---- 交渉失敗時の状態ロールバック ----

        [Test]
        public void DeclineRestoresShelfLedgerAndFunds()
        {
            var s = Lab.OpenWithHerbs();
            var before = Snapshot(s);
            Lab.NextDeal(s);
            var arrived = Snapshot(s);
            Assert.That(s.Offer(s.Deal!.Limit).Accepted, Is.True);
            Assert.That(s.Decline().Accepted, Is.True);
            AssertRolledBack(s, before);
            Assert.That(s.Today.Walked, Is.EqualTo(1));
            Assert.That(arrived.Shelf, Is.EqualTo(before.Shelf), "取り置きも台帳から見た棚に数える");
        }

        [Test]
        public void ThreeFailedOffersAndDeclineRollBack()
        {
            var s = Lab.OpenWithHerbs(Lab.Eager(c => { foreach (var t in c.Types) { t.Patience = 5; } }), seed: 21);
            var before = Snapshot(s);
            var d = Lab.NextDeal(s);
            var p = d.Expect + 1;
            for (int i = 0; i < ShopConfig.MaxOffers; i++)
            {
                if (!d.IsActive) { break; }
                Assert.That(s.Offer(p).Accepted, Is.True);
            }

            if (d.IsActive)
            {
                Assert.That(d.OffersLeft, Is.EqualTo(0));
                Assert.That(s.Offer(1).Reason, Is.EqualTo(Reject.NoOffersLeft), "4 回目は出せない");
                Assert.That(s.Decline().Accepted, Is.True);
            }

            Assert.That(d.State, Is.EqualTo(DealState.Walked));
            AssertRolledBack(s, before);
        }

        [Test]
        public void MoodZeroWalksAndRollsBack()
        {
            var s = Lab.OpenWithHerbs();
            var before = Snapshot(s);
            var d = Lab.NextDeal(s);
            var max = s.Rules.Item(d.Item).MaxOffer;
            Assert.That(max, Is.GreaterThan(d.Limit));
            var offers = 0;
            while (d.IsActive && d.OffersLeft > 0)
            {
                Assert.That(s.Offer(max).Accepted, Is.True);
                offers++;
            }

            Assert.That(d.State, Is.EqualTo(DealState.Walked), "上限を超える提示を続けると機嫌が 0 になる");
            Assert.That(offers, Is.EqualTo(d.MaxMood));
            Assert.That(d.Mood, Is.EqualTo(0));
            AssertRolledBack(s, before);
        }

        [Test]
        public void FailureDoesNotChangeLaterVisitorsDraws()
        {
            // 同じ客を売った場合と帰した場合で、次の客が手に取る品は同じ（棚の数が同じになるよう、売った方は 1 個足す）
            var rules = Lab.Eager();
            var a = Lab.OpenWithHerbs(rules, seed: 9);
            var b = Lab.OpenWithHerbs(rules, seed: 9);
            var da = Lab.NextDeal(a);
            var db = Lab.NextDeal(b);
            Assert.That(a.Offer(da.Expect).Accepted, Is.True);
            Assert.That(b.Decline().Accepted, Is.True);
            var na = Lab.NextDeal(a);
            var nb = Lab.NextDeal(b);
            Assert.That(na.Visitor, Is.EqualTo(nb.Visitor));
            Assert.That(na.Expect, Is.EqualTo(nb.Expect));
            Assert.That(na.Limit, Is.EqualTo(nb.Limit));
        }

        private readonly struct Shot
        {
            public Shot(ShopRun s)
            {
                Shelf = s.OnShelf(0);
                Funds = s.Funds;
                Lines = s.Ledger.Count;
                Ledger = Lab.HashOf(s.Ledger.Entries);
                Warehouse = s.Warehouse[0];
            }

            public int Shelf { get; }
            public long Funds { get; }
            public int Lines { get; }
            public uint Ledger { get; }
            public int Warehouse { get; }
        }

        private static Shot Snapshot(ShopRun s) => new(s);

        private static void AssertRolledBack(ShopRun s, Shot before)
        {
            Assert.That(s.Deal, Is.Null);
            Assert.That(s.Shelf[0], Is.EqualTo(before.Shelf), "品は棚へ戻る");
            Assert.That(s.OnShelf(0), Is.EqualTo(before.Shelf));
            Assert.That(s.Funds, Is.EqualTo(before.Funds));
            Assert.That(s.Ledger.Count, Is.EqualTo(before.Lines));
            Assert.That(Lab.HashOf(s.Ledger.Entries), Is.EqualTo(before.Ledger));
            Assert.That(s.Warehouse[0], Is.EqualTo(before.Warehouse));
            Assert.That(s.Events[s.Events.Count - 1].Kind, Is.EqualTo(EventKind.Walked));
            Lab.AssertLedgerMatches(s);
        }
    }
}
