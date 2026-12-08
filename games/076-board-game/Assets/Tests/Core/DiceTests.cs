using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：サイコロの範囲保証。</summary>
    public sealed class DiceTests
    {
        private static readonly uint[] _boundaries =
        {
            0u, 1u, 2u, 3u, 4u, 5u, 6u, 7u, 11u, 12u, 0x7FFFFFFFu, 0x80000000u, 0xFFFFFFFEu, 0xFFFFFFFFu,
        };

        [Test]
        public void FaceStaysInRangeAtBoundaries()
        {
            foreach (var r in _boundaries)
            {
                Assert.That(Dice.Face(DieKind.Normal, r), Is.InRange(1, 6), $"通常 r={r}");
                Assert.That(Dice.Face(DieKind.Small, r), Is.InRange(1, 3), $"小 r={r}");
            }

            Assert.That(Dice.Face(DieKind.Normal, 0u), Is.EqualTo(1));
            Assert.That(Dice.Face(DieKind.Normal, 5u), Is.EqualTo(6));
            Assert.That(Dice.Face(DieKind.Small, 2u), Is.EqualTo(3));
            Assert.That(Dice.Face(DieKind.Small, 3u), Is.EqualTo(1));
        }

        [Test]
        public void FaceStaysInRangeForRandomValues()
        {
            var random = new RandomSeries(76);
            for (var i = 0; i < 100_000; i++)
            {
                var r = random.NextUInt();
                Assert.That(Dice.Face(DieKind.Normal, r), Is.InRange(1, 6));
                Assert.That(Dice.Face(DieKind.Small, r), Is.InRange(1, 3));
            }
        }

        [Test]
        public void SmallIsTheNormalRollFolded()
        {
            // 同じ乱数を割り方だけ変えるので、小の目は通常の目から決まる（6 は 3 の倍数）。
            for (var seed = 1; seed <= 200; seed++)
            {
                var match = TestKit.Match(seed);
                var seat = match.CurrentSeat;
                var normal = match.PeekFace(seat, DieKind.Normal);
                Assert.That(match.PeekFace(seat, DieKind.Small), Is.EqualTo(((normal - 1) % 3) + 1));
            }
        }

        [Test]
        public void EveryFaceAppearsAndRolledFacesStayInRange()
        {
            var normal = new HashSet<int>();
            var small = new HashSet<int>();
            for (var seed = 1; seed <= 100; seed++)
            {
                TestKit.PlayOut(TestKit.Match(seed), seed, (_, events) =>
                {
                    foreach (var e in events)
                    {
                        if (e.Kind != PartyEventKind.Rolled) { continue; }
                        if ((DieKind)e.Extra == DieKind.Normal)
                        {
                            Assert.That(e.Value, Is.InRange(1, 6));
                            normal.Add(e.Value);
                        }
                        else
                        {
                            Assert.That(e.Value, Is.InRange(1, 3));
                            small.Add(e.Value);
                        }
                    }
                });
            }

            Assert.That(normal, Is.EquivalentTo(TestKit.NormalFaces));
            Assert.That(small, Is.EquivalentTo(TestKit.SmallFaces));
        }

        [Test]
        public void UnknownDieIsRefusedWithoutChange()
        {
            var match = TestKit.Match(5);
            var hash = match.Hash();
            var events = new List<PartyEvent>(match.Events);
            Assert.That(match.Roll(match.CurrentSeat, (DieKind)2), Is.EqualTo(TurnResult.UnknownDie));
            Assert.That(match.Roll(match.CurrentSeat, (DieKind)(-1)), Is.EqualTo(TurnResult.UnknownDie));
            Assert.That(match.Hash(), Is.EqualTo(hash));
            Assert.That(match.Events, Is.EqualTo(events));
        }

        [Test]
        public void ChoiceOfDieDoesNotChangeOtherPlayersRolls()
        {
            // 座席 0 だけ選び方を変えた 2 試合で、他の座席の出目（ラウンドと座席ごとの乱数）は同じ。
            // 入れ替え・休みは他の人の位置と手番の有無を変えるので、その 2 つのない盤で比べる。
            const string board = "SBRLBFBKBDBRBLBFBKBB";
            var a = TestKit.Match(board, 321);
            var b = TestKit.Match(board, 321);
            var facesA = new List<(int, int)>();
            var facesB = new List<(int, int)>();
            Play(a, DieKind.Normal, facesA);
            Play(b, DieKind.Small, facesB);
            Assert.That(facesA, Is.Not.Empty);
            Assert.That(facesB, Is.EqualTo(facesA));
        }

        private static void Play(PartyMatch match, DieKind seatZero, List<(int, int)> othersFaces)
        {
            while (match.Status == MatchStatus.Running)
            {
                var seat = match.CurrentSeat;
                var round = match.Round;
                match.Roll(seat, seat == 0 ? seatZero : DieKind.Normal);
                foreach (var e in match.Events)
                {
                    if (e.Kind == PartyEventKind.Rolled && e.Seat != 0) { othersFaces.Add((round * 10 + e.Seat, e.Value)); }
                }
            }
        }
    }
}
