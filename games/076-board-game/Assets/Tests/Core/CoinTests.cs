using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：資産が規則外で負数にならない（0 で切り詰め・上限で飽和・寄付の総額保存）。</summary>
    public sealed class CoinTests
    {
        private static readonly int[] _lapThenBlueAtCap = { 2, 0 };

        private static readonly int[] _paidUntilEmpty = { 1, 1, 0 };

        [TestCase(0, 0, 0)]
        [TestCase(2, 0, -2)]
        [TestCase(3, 0, -3)]
        [TestCase(4, 1, -3)]
        public void RedStopsAtZero(int before, int after, int delta)
        {
            var match = TestKit.Match("SRBBBBBBBB");
            var seat = Act(match, coins: before);
            Assert.That(match.Player(seat).Coins, Is.EqualTo(after));
            Assert.That(Changes(match, seat), Is.EqualTo(new[] { delta }));
        }

        [TestCase(999, 999, 0)]
        [TestCase(998, 999, 1)]
        [TestCase(996, 999, 3)]
        [TestCase(995, 998, 3)]
        public void BlueSaturatesAtTheCap(int before, int after, int delta)
        {
            var match = TestKit.Match("SBBBBBBBBB");
            var seat = Act(match, coins: before);
            Assert.That(match.Player(seat).Coins, Is.EqualTo(after));
            Assert.That(Changes(match, seat), Is.EqualTo(new[] { delta }));
        }

        [Test]
        public void GoalAndLapBonusSaturateAtTheCap()
        {
            var goal = TestKit.Match("SBBBBBBBBB");
            var seat = goal.CurrentSeat;
            goal.Place(seat, 9, 995);
            goal.RollFace(seat, DieKind.Normal, 1);
            Assert.That(goal.Player(seat).Coins, Is.EqualTo(999));

            var lap = TestKit.Match("SBBBBBBBBB");
            seat = lap.CurrentSeat;
            lap.Place(seat, 9, 997);
            lap.RollFace(seat, DieKind.Normal, 2);
            Assert.That(lap.Player(seat).Coins, Is.EqualTo(999));
            Assert.That(Changes(lap, seat), Is.EqualTo(_lapThenBlueAtCap));
        }

        [Test]
        public void DonateWithNoCoinsPaysNothing()
        {
            var match = TestKit.Match("SDBBBBBBBB");
            var seat = Act(match, coins: 0);
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                Assert.That(match.Player(s).Coins, Is.EqualTo(s == seat ? 0 : 10));
            }
        }

        [Test]
        public void DonatePaysOthersInSeatOrderUntilEmpty()
        {
            var match = TestKit.Match("SDBBBBBBBB");
            var seat = Act(match, coins: 2);
            Assert.That(match.Player(seat).Coins, Is.EqualTo(0));
            var paid = new List<int>();
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                if (s != seat) { paid.Add(match.Player(s).Coins - 10); }
            }

            Assert.That(paid, Is.EqualTo(_paidUntilEmpty));
        }

        [Test]
        public void DonateSkipsReceiversAtTheCap()
        {
            var match = TestKit.Match("SDBBBBBBBB");
            var seat = match.CurrentSeat;
            var full = (seat + 1) % PartyConfig.Players;
            match.Place(full, 5, 999);
            Act(match, coins: 10);
            Assert.That(match.Player(full).Coins, Is.EqualTo(999));
            Assert.That(match.Player(seat).Coins, Is.EqualTo(8));
            Assert.That(Total(match), Is.EqualTo(999 + 8 + 11 + 11));
        }

        [Test]
        public void LuckyStaysWithinItsRange()
        {
            var seen = new HashSet<int>();
            for (var seed = 1; seed <= 300; seed++)
            {
                var match = TestKit.Match("SLBBBBBBBB", seed);
                var seat = Act(match, coins: 10);
                var delta = match.Player(seat).Coins - 10;
                Assert.That(delta, Is.InRange(1, 6));
                seen.Add(delta);
            }

            Assert.That(seen, Is.EquivalentTo(TestKit.NormalFaces));
        }

        [TestCase(999)]
        [TestCase(12)]
        [TestCase(1)]
        public void CoinsStayInRangeAndDonationsConserveInLongRandomPlay(int cap)
        {
            var config = new PartyConfig { MaxCoins = cap, StartCoins = System.Math.Min(10, cap) };
            for (var seed = 1; seed <= 100; seed++)
            {
                var match = PartyMatch.Create(config, TestKit.Standard, seed);
                TestKit.PlayOut(match, seed, (m, events) =>
                {
                    var donation = 0L;
                    var donating = false;
                    foreach (var e in events)
                    {
                        if (e.Kind == PartyEventKind.Landed) { donating = (SquareKind)e.Extra == SquareKind.Donate; }
                        if (e.Kind != PartyEventKind.CoinsChanged) { continue; }
                        Assert.That(e.Extra, Is.InRange(0, cap));
                        if (donating) { donation += e.Value; }
                    }

                    Assert.That(donation, Is.EqualTo(0), "寄付で払った額と受け取った額");
                    for (var s = 0; s < PartyConfig.Players; s++) { Assert.That(m.Player(s).Coins, Is.InRange(0, cap)); }
                });
            }
        }

        private static int Act(PartyMatch match, int coins)
        {
            var seat = match.CurrentSeat;
            match.Place(seat, 0, coins);
            Assert.That(match.RollFace(seat, DieKind.Normal, 1), Is.EqualTo(TurnResult.Done));
            return seat;
        }

        private static List<int> Changes(PartyMatch match, int seat)
        {
            var list = new List<int>();
            foreach (var e in match.Events)
            {
                if (e.Kind == PartyEventKind.CoinsChanged && e.Seat == seat) { list.Add(e.Value); }
            }

            return list;
        }

        private static int Total(PartyMatch match)
        {
            var total = 0;
            for (var s = 0; s < PartyConfig.Players; s++) { total += match.Player(s).Coins; }
            return total;
        }
    }
}
