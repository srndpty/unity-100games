using System;
using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>試合の共通テスト：拒否・状態遷移・再現性・順位・設定と盤の検証。</summary>
    public sealed class MatchTests
    {
        private static readonly int[] _tiedOnCoins = { 3, 1, 1, 4 };

        private static readonly int[] _allTied = { 1, 1, 1, 1 };

        private static readonly uint[] _fixedHashes = { 1911889295u, 2356462459u, 249470505u };

        [Test]
        public void RefusalsChangeNothing()
        {
            var match = TestKit.Match(11);
            var hash = match.Hash();
            var events = new List<PartyEvent>(match.Events);
            var other = (match.CurrentSeat + 1) % PartyConfig.Players;
            Assert.That(match.Roll(other, DieKind.Normal), Is.EqualTo(TurnResult.NotYourTurn));
            Assert.That(match.Roll(-1, DieKind.Normal), Is.EqualTo(TurnResult.UnknownSeat));
            Assert.That(match.Roll(4, DieKind.Normal), Is.EqualTo(TurnResult.UnknownSeat));
            Assert.That(match.Hash(), Is.EqualTo(hash));
            Assert.That(match.Events, Is.EqualTo(events));
        }

        [Test]
        public void FinishedMatchRefusesEveryCommand()
        {
            var match = TestKit.Match(12);
            TestKit.PlayOut(match, 12);
            var hash = match.Hash();
            var events = new List<PartyEvent>(match.Events);
            for (var seat = -1; seat <= PartyConfig.Players; seat++)
            {
                Assert.That(match.Roll(seat, DieKind.Normal), Is.EqualTo(TurnResult.Finished));
                Assert.That(match.Roll(seat, (DieKind)9), Is.EqualTo(TurnResult.Finished));
            }

            Assert.That(match.Hash(), Is.EqualTo(hash));
            Assert.That(match.Events, Is.EqualTo(events));
        }

        [Test]
        public void SameSeedAndChoicesReplayTheSameEvents()
        {
            for (var seed = 1; seed <= 50; seed++)
            {
                var a = Record(TestKit.Match(seed), seed + 1000);
                var b = Record(TestKit.Match(seed), seed + 1000);
                Assert.That(b.Events, Is.EqualTo(a.Events), $"シード {seed}");
                Assert.That(b.Hash, Is.EqualTo(a.Hash));
            }
        }

        [Test]
        public void FinalHashesMatchFixedValuesOnMonoAndDotNet()
        {
            // 整数だけで進むので Mono（Unity）と .NET で同じ値になる。
            var hashes = new[] { Record(TestKit.Match(7601), 1).Hash, Record(TestKit.Match(7602), 2).Hash, Record(TestKit.Match(-5), 3).Hash };
            Assert.That(hashes, Is.EqualTo(_fixedHashes));
        }

        [Test]
        public void DifferentSeedsGiveDifferentMatches()
        {
            var hashes = new HashSet<uint>();
            var orders = new HashSet<string>();
            for (var seed = 1; seed <= 300; seed++)
            {
                var match = TestKit.Match(seed);
                orders.Add($"{match.OrderAt(0)}{match.OrderAt(1)}{match.OrderAt(2)}{match.OrderAt(3)}");
                if (seed <= 50) { hashes.Add(Record(match, 1).Hash); }
            }

            Assert.That(hashes, Has.Count.EqualTo(50));
            Assert.That(orders, Has.Count.EqualTo(24), "4 人の並び 24 通りが全て出る");
        }

        [Test]
        public void CloneIsIndependent()
        {
            var match = TestKit.Match(13);
            var hash = match.Hash();
            var clone = match.Clone();
            Assert.That(clone.Hash(), Is.EqualTo(hash));
            TestKit.PlayOut(clone, 1);
            Assert.That(match.Hash(), Is.EqualTo(hash));
            Assert.That(match.Status, Is.EqualTo(MatchStatus.Running));
            Assert.That(clone.Events, Is.Not.EqualTo(match.Events));
        }

        [Test]
        public void ConfigIsCopiedAndHidden()
        {
            var config = new PartyConfig();
            var match = PartyMatch.Create(config, TestKit.Standard, 14);
            var hash = match.Hash();
            config.BlueCoins = 50;
            match.Config.BlueCoins = 60;
            Assert.That(match.Config.BlueCoins, Is.EqualTo(3));
            Assert.That(match.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void RanksUseCoinsThenLapsAndShareTies()
        {
            var match = TestKit.Match(15);
            match.Place(0, 0, 5, 0);
            match.Place(1, 0, 5, 1);
            match.Place(2, 0, 5, 1);
            match.Place(3, 0, 3, 4);
            Assert.That(match.Ranks(), Is.EqualTo(_tiedOnCoins));

            for (var s = 0; s < PartyConfig.Players; s++) { match.Place(s, 0, 7, 2); }
            Assert.That(match.Ranks(), Is.EqualTo(_allTied));
        }

        [Test]
        public void RanksAreDecidedAfterTenRounds()
        {
            for (var seed = 1; seed <= 100; seed++)
            {
                var match = TestKit.Match(seed);
                TestKit.PlayOut(match, seed);
                var ranks = match.Ranks();
                Assert.That(ranks, Has.Member(1));
                for (var s = 0; s < PartyConfig.Players; s++)
                {
                    var ahead = 0;
                    for (var o = 0; o < PartyConfig.Players; o++)
                    {
                        var a = match.Player(o);
                        var b = match.Player(s);
                        if (a.Coins > b.Coins || (a.Coins == b.Coins && a.Laps > b.Laps)) { ahead++; }
                    }

                    Assert.That(ranks[s], Is.EqualTo(ahead + 1));
                }
            }
        }

        [Test]
        public void StandardBoardHasEveryEventAndTwentySquares()
        {
            Assert.That(TestKit.Standard.Count, Is.EqualTo(20));
            Assert.That(TestKit.Standard.MissingEvents(), Is.Empty);
            Assert.That(TestKit.Board("SBRLFKWDBB").MissingEvents(), Is.EqualTo(new[] { SquareKind.Rest }));
            var cells = new HashSet<Vec2i>();
            for (var i = 0; i < TestKit.Standard.Count; i++)
            {
                cells.Add(TestKit.Standard.CellAt(i));
                if (i > 0)
                {
                    var d = TestKit.Standard.CellAt(i) - TestKit.Standard.CellAt(i - 1);
                    Assert.That(d.LengthSquared, Is.EqualTo(1), "隣のマスは格子で隣り合う");
                }
            }

            Assert.That(cells, Has.Count.EqualTo(20));
            Assert.That((TestKit.Standard.CellAt(19) - TestKit.Standard.CellAt(0)).LengthSquared, Is.EqualTo(1), "輪が閉じる");
        }

        [Test]
        public void BoardRejectsBadShapes()
        {
            Assert.Throws<ArgumentException>(() => TestKit.Board("SBBBBBB"), "7 マス");
            Assert.Throws<ArgumentException>(() => TestKit.Board("S" + new string('B', 40)), "41 マス");
            Assert.Throws<ArgumentException>(() => TestKit.Board("BSBBBBBB"), "スタートが 0 でない");
            Assert.Throws<ArgumentException>(() => TestKit.Board("SBBBSBBB"), "スタートが 2 つ");
            Assert.DoesNotThrow(() => TestKit.Board("SBBBBBBB"));
            Assert.DoesNotThrow(() => TestKit.Board("S" + new string('B', 39)));

            var kinds = new[] { SquareKind.Start, SquareKind.Blue, SquareKind.Blue, SquareKind.Blue, SquareKind.Blue, SquareKind.Blue, SquareKind.Blue, SquareKind.Blue };
            var cells = StandardBoard.RingCells(3, 3);
            Assert.DoesNotThrow(() => _ = new BoardLayout(kinds, cells));
            cells[7] = cells[0];
            Assert.Throws<ArgumentException>(() => _ = new BoardLayout(kinds, cells), "同じ位置");
            Assert.Throws<ArgumentException>(() => _ = new BoardLayout(kinds, StandardBoard.RingCells(3, 4)), "位置の数が違う");
            kinds[3] = (SquareKind)99;
            Assert.Throws<ArgumentException>(() => _ = new BoardLayout(kinds, StandardBoard.RingCells(3, 3)), "知らない種類");
        }

        [Test]
        public void ConfigValidationChecksRangesAndMoves()
        {
            var board = TestKit.Standard;
            Assert.DoesNotThrow(() => new PartyConfig().Validate(board));
            Assert.DoesNotThrow(() => new PartyConfig { Rounds = 99, MaxCoins = 1_000_000, StartCoins = 1_000_000, ForwardSteps = 19, BackSteps = 19 }.Validate(board));
            Assert.DoesNotThrow(() => new PartyConfig { MaxCoins = 1, StartCoins = 0, LapBonus = 1_000_000, LuckyMin = 0, LuckyMax = 0 }.Validate(board));

            var bad = new Func<PartyConfig>[]
            {
                () => new PartyConfig { Rounds = 0 },
                () => new PartyConfig { Rounds = 100 },
                () => new PartyConfig { MaxCoins = 0, StartCoins = 0 },
                () => new PartyConfig { MaxCoins = 1_000_001 },
                () => new PartyConfig { StartCoins = -1 },
                () => new PartyConfig { MaxCoins = 9, StartCoins = 10 },
                () => new PartyConfig { LapBonus = -1 },
                () => new PartyConfig { GoalBonus = 1_000_001 },
                () => new PartyConfig { BlueCoins = -1 },
                () => new PartyConfig { RedCoins = int.MinValue },
                () => new PartyConfig { LuckyMin = 4, LuckyMax = 3 },
                () => new PartyConfig { LuckyMax = int.MaxValue },
                () => new PartyConfig { DonateCoins = -1 },
                () => new PartyConfig { ForwardSteps = 0 },
                () => new PartyConfig { ForwardSteps = 20 },
                () => new PartyConfig { BackSteps = 20 },
                () => new PartyConfig { BackSteps = -3 },
            };
            for (var i = 0; i < bad.Length; i++)
            {
                var config = bad[i]();
                Assert.Throws<ArgumentException>(() => config.Validate(board), $"{i} 番目");
                Assert.Throws<ArgumentException>(() => PartyMatch.Create(config, board, 1), $"{i} 番目");
            }

            // 盤より長い進む・戻るは小さい盤で拒否する。
            Assert.Throws<ArgumentException>(() => new PartyConfig { ForwardSteps = 8 }.Validate(TestKit.Board("SBBBBBBB")));
            Assert.DoesNotThrow(() => new PartyConfig { ForwardSteps = 7 }.Validate(TestKit.Board("SBBBBBBB")));
        }

        private static (List<PartyEvent> Events, uint Hash) Record(PartyMatch match, int choiceSeed)
        {
            var events = new List<PartyEvent>(match.Events);
            TestKit.PlayOut(match, choiceSeed, (_, e) => events.AddRange(e));
            return (events, match.Hash());
        }
    }
}
