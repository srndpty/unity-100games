using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：移動途中のイベント重複なし（途中のマスは何も起こさず、止まったマスで 1 回だけ。イベントの移動先で連鎖しない）。</summary>
    public sealed class MovementTests
    {
        [Test]
        public void PassingSquaresTriggersNothing()
        {
            var match = TestKit.Match("SRRRRRBRRR");
            var seat = Act(match, from: 0, coins: 10, face: 6);
            var events = match.Events;
            Assert.That(match.Player(seat).Square, Is.EqualTo(6));
            Assert.That(match.Player(seat).Coins, Is.EqualTo(13));
            Assert.That(TestKit.Count(events, PartyEventKind.Stepped), Is.EqualTo(6));
            Assert.That(TestKit.Count(events, PartyEventKind.Landed), Is.EqualTo(1));
            Assert.That(TestKit.Count(events, PartyEventKind.CoinsChanged), Is.EqualTo(1));
        }

        [Test]
        public void PassingStartPaysTheLapBonusOnce()
        {
            var match = TestKit.Match("SBBBBBBBBB");
            var seat = Act(match, from: 8, coins: 10, face: 4);
            Assert.That(match.Player(seat).Square, Is.EqualTo(2));
            Assert.That(match.Player(seat).Laps, Is.EqualTo(1));
            Assert.That(match.Player(seat).Coins, Is.EqualTo(10 + 5 + 3));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.PassedStart), Is.EqualTo(1));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.Goal), Is.EqualTo(0));
        }

        [Test]
        public void LandingExactlyOnStartPaysOnlyTheGoalBonus()
        {
            var match = TestKit.Match("SBBBBBBBBB");
            var seat = Act(match, from: 8, coins: 10, face: 2);
            Assert.That(match.Player(seat).Square, Is.EqualTo(0));
            Assert.That(match.Player(seat).Laps, Is.EqualTo(1));
            Assert.That(match.Player(seat).Coins, Is.EqualTo(20));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.PassedStart), Is.EqualTo(0));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.Goal), Is.EqualTo(1));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.Landed), Is.EqualTo(1));
        }

        [Test]
        public void StoppingJustBeforeStartPaysNothing()
        {
            var match = TestKit.Match("SBBBBBBBBR");
            var seat = Act(match, from: 6, coins: 10, face: 3);
            Assert.That(match.Player(seat).Square, Is.EqualTo(9));
            Assert.That(match.Player(seat).Laps, Is.EqualTo(0));
            Assert.That(match.Player(seat).Coins, Is.EqualTo(7));
        }

        [Test]
        public void ForwardDoesNotChain()
        {
            // 進むの先（6）は赤だが、何も起きない。
            var match = TestKit.Match("SBBFBBRBBB");
            var seat = Act(match, from: 0, coins: 10, face: 3);
            Assert.That(match.Player(seat).Square, Is.EqualTo(6));
            Assert.That(match.Player(seat).Coins, Is.EqualTo(10));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.Landed), Is.EqualTo(1));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.Moved), Is.EqualTo(1));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.CoinsChanged), Is.EqualTo(0));
        }

        [Test]
        public void ForwardOverStartPaysNothingAndKeepsLaps()
        {
            var match = TestKit.Match("SBBBBBBBBF");
            var seat = Act(match, from: 6, coins: 10, face: 3, laps: 1);
            Assert.That(match.Player(seat).Square, Is.EqualTo(2));
            Assert.That(match.Player(seat).Laps, Is.EqualTo(1));
            Assert.That(match.Player(seat).Coins, Is.EqualTo(10));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.PassedStart), Is.EqualTo(0));
        }

        [Test]
        public void BackOverStartDoesNotChainOrReduceLaps()
        {
            // 戻るの先（8）は赤だが、何も起きない。スタートを逆に越えても周回数は減らない。
            var match = TestKit.Match("SKBBBBBBRB");
            var seat = Act(match, from: 0, coins: 10, face: 1, laps: 2);
            Assert.That(match.Player(seat).Square, Is.EqualTo(8));
            Assert.That(match.Player(seat).Laps, Is.EqualTo(2));
            Assert.That(match.Player(seat).Coins, Is.EqualTo(10));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.Landed), Is.EqualTo(1));
        }

        [Test]
        public void SwapDoesNotTriggerAtEitherDestination()
        {
            var match = TestKit.Match("SBBWRRRZRR");
            var seat = match.CurrentSeat;
            var others = new[] { 4, 5, 7 };
            var k = 0;
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                if (s != seat) { match.Place(s, others[k++], 10); }
            }

            Act(match, from: 0, coins: 10, face: 3);
            Assert.That(TestKit.Count(match.Events, PartyEventKind.Swapped), Is.EqualTo(1));
            var swapped = Find(match, PartyEventKind.Swapped);
            var other = swapped.Value;
            Assert.That(other, Is.Not.EqualTo(seat));
            Assert.That(match.Player(other).Square, Is.EqualTo(3));
            Assert.That(match.Player(seat).Square, Is.EqualTo(swapped.Extra));
            Assert.That(match.Player(seat).Square, Is.Not.EqualTo(3));
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                Assert.That(match.Player(s).Coins, Is.EqualTo(10), $"座席 {s}");
                Assert.That(match.Player(s).Resting, Is.False, $"座席 {s}");
            }

            Assert.That(TestKit.Count(match.Events, PartyEventKind.Landed), Is.EqualTo(1));
        }

        [Test]
        public void SwapPartnerIsEveryOtherSeatAcrossSeeds()
        {
            for (var seat = 0; seat < PartyConfig.Players; seat++)
            {
                var partners = new System.Collections.Generic.HashSet<int>();
                for (var seed = 1; seed <= 300 && partners.Count < 3; seed++)
                {
                    var match = TestKit.Match("SBBWBBBBBB", seed);
                    if (match.CurrentSeat != seat) { continue; }
                    Act(match, from: 0, coins: 10, face: 3);
                    partners.Add(Find(match, PartyEventKind.Swapped).Value);
                }

                Assert.That(partners, Has.Count.EqualTo(3), $"座席 {seat}");
                Assert.That(partners, Has.No.Member(seat));
            }
        }

        [Test]
        public void EveryRollLandsExactlyOnceInLongRandomPlay()
        {
            for (var seed = 1; seed <= 200; seed++)
            {
                TestKit.PlayOut(TestKit.Match(seed), seed * 7, (_, events) =>
                {
                    Assert.That(TestKit.Count(events, PartyEventKind.Rolled), Is.EqualTo(1));
                    Assert.That(TestKit.Count(events, PartyEventKind.Landed), Is.EqualTo(1));
                    Assert.That(TestKit.Count(events, PartyEventKind.Stepped), Is.EqualTo(events[0].Value));
                    var laps = TestKit.Count(events, PartyEventKind.PassedStart) + TestKit.Count(events, PartyEventKind.Goal);
                    Assert.That(laps, Is.LessThanOrEqualTo(1));
                    Assert.That(TestKit.Count(events, PartyEventKind.Moved) + TestKit.Count(events, PartyEventKind.Swapped), Is.LessThanOrEqualTo(1));

                    // 止まった後にマスの出来事（通過・止まる）は起きない。
                    var landed = false;
                    foreach (var e in events)
                    {
                        if (e.Kind == PartyEventKind.Landed) { landed = true; }
                        else if (landed) { Assert.That(e.Kind, Is.Not.EqualTo(PartyEventKind.Stepped).And.Not.EqualTo(PartyEventKind.PassedStart)); }
                    }
                });
            }
        }

        private static int Act(PartyMatch match, int from, int coins, int face, int laps = 0)
        {
            var seat = match.CurrentSeat;
            match.Place(seat, from, coins, laps);
            Assert.That(match.RollFace(seat, DieKind.Normal, face), Is.EqualTo(TurnResult.Done));
            return seat;
        }

        private static PartyEvent Find(PartyMatch match, PartyEventKind kind)
        {
            foreach (var e in match.Events)
            {
                if (e.Kind == kind) { return e; }
            }

            throw new AssertionException($"{kind} がない");
        }
    }
}
