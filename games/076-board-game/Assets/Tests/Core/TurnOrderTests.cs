using System.Collections.Generic;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>ターン順序：シードで決まる手番の並び、休みの飛ばし、10 ラウンドで終わる。</summary>
    public sealed class TurnOrderTests
    {
        [Test]
        public void OrderIsAPermutationAndEverySeatTakesEveryPosition()
        {
            var seen = new bool[PartyConfig.Players, PartyConfig.Players];
            for (var seed = 1; seed <= 200; seed++)
            {
                var match = TestKit.Match(seed);
                var seats = new HashSet<int>();
                for (var i = 0; i < PartyConfig.Players; i++)
                {
                    seats.Add(match.OrderAt(i));
                    seen[i, match.OrderAt(i)] = true;
                }

                Assert.That(seats, Is.EquivalentTo(TestKit.Seats), $"シード {seed}");
                Assert.That(match.CurrentSeat, Is.EqualTo(match.OrderAt(0)));
            }

            foreach (var hit in seen) { Assert.That(hit, Is.True); }
        }

        [Test]
        public void TurnsFollowTheOrderEveryRound()
        {
            var match = TestKit.Match("SBBBBBBBBB", 42);
            for (var round = 0; round < match.Rounds; round++)
            {
                for (var i = 0; i < PartyConfig.Players; i++)
                {
                    Assert.That(match.Round, Is.EqualTo(round));
                    Assert.That(match.CurrentSeat, Is.EqualTo(match.OrderAt(i)));
                    match.Roll(match.CurrentSeat, DieKind.Small);
                }
            }

            Assert.That(match.Status, Is.EqualTo(MatchStatus.Finished));
            Assert.That(match.CurrentSeat, Is.EqualTo(-1));
            Assert.That(match.Round, Is.EqualTo(10));
        }

        [Test]
        public void EveryMatchEndsAfterTenRoundsOfFourTurns()
        {
            for (var seed = 1; seed <= 200; seed++)
            {
                var match = TestKit.Match(seed);
                var turns = 0;
                var rounds = 1;
                var finished = 0;
                TestKit.PlayOut(match, seed, (_, events) =>
                {
                    turns += TestKit.Count(events, PartyEventKind.Rolled) + TestKit.Count(events, PartyEventKind.Rested);
                    rounds += TestKit.Count(events, PartyEventKind.RoundStarted);
                    finished += TestKit.Count(events, PartyEventKind.Finished);
                });
                Assert.That(turns, Is.EqualTo(40), $"シード {seed}");
                Assert.That(rounds, Is.EqualTo(10));
                Assert.That(finished, Is.EqualTo(1));
                Assert.That(match.Status, Is.EqualTo(MatchStatus.Finished));
            }
        }

        [Test]
        public void RestSkipsOnlyTheNextOwnTurn()
        {
            var match = TestKit.Match("SZBBBBBBBB", 9);
            var seat = match.CurrentSeat;
            match.Place(seat, 0, 10);
            match.RollFace(seat, DieKind.Normal, 1);
            Assert.That(match.Player(seat).Resting, Is.True);
            Assert.That(TestKit.Count(match.Events, PartyEventKind.RestSet), Is.EqualTo(1));

            // 他の 3 人が（休みでないマスへ）振ると、休みの人の番は飛ばされて次のラウンドの 2 人目へ。
            var rested = 0;
            for (var i = 0; i < 3; i++)
            {
                Assert.That(match.CurrentSeat, Is.Not.EqualTo(seat));
                match.RollFace(match.CurrentSeat, DieKind.Normal, 2);
                rested += TestKit.Count(match.Events, PartyEventKind.Rested);
            }

            Assert.That(rested, Is.EqualTo(1));
            Assert.That(match.Round, Is.EqualTo(1));
            Assert.That(match.TurnIndex, Is.EqualTo(1));
            Assert.That(match.Player(seat).Resting, Is.False);

            // その次のラウンドでは振れる。
            while (match.CurrentSeat != seat) { match.RollFace(match.CurrentSeat, DieKind.Normal, 2); }
            Assert.That(match.Round, Is.EqualTo(2));
        }

        [Test]
        public void RestOnTheLastTurnEndsTheMatchNormally()
        {
            var match = TestKit.Match("SZBBBBBBBB", 3, new PartyConfig { Rounds = 1 });
            for (var i = 0; i < 3; i++) { match.RollFace(match.CurrentSeat, DieKind.Normal, 2); }
            var seat = match.CurrentSeat;
            match.Place(seat, 0, 10);
            match.RollFace(seat, DieKind.Normal, 1);
            Assert.That(match.Status, Is.EqualTo(MatchStatus.Finished));
            Assert.That(TestKit.Count(match.Events, PartyEventKind.Rested), Is.EqualTo(0));
        }
    }
}
