using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class CpuAndTextTests
    {
        private static PartyMatch Match(string squares, int seed = 1)
        {
            var kinds = new SquareKind[squares.Length];
            var cells = new Vec2i[squares.Length];
            for (var i = 0; i < squares.Length; i++)
            {
                kinds[i] = squares[i] switch
                {
                    'S' => SquareKind.Start,
                    'B' => SquareKind.Blue,
                    'R' => SquareKind.Red,
                    'Z' => SquareKind.Rest,
                    _ => throw new ArgumentException(squares),
                };
                cells[i] = new Vec2i(i, 0);
            }

            return PartyMatch.Create(new PartyConfig(), new BoardLayout(kinds, cells), seed);
        }

        [Test]
        public void BestPicksTheDieWithTheBetterAverageLanding()
        {
            // 小（1〜3）は青だけ、通常（1〜6）は半分が赤：小を選ぶ。
            var small = Match("SBBBRRRBBB");
            Assert.That(CpuPlayer.Best(small, small.CurrentSeat), Is.EqualTo(DieKind.Small));

            // 小は休みばかり、通常は青が多い：通常を選ぶ。
            var normal = Match("SZZZBBBBBB");
            Assert.That(CpuPlayer.Best(normal, normal.CurrentSeat), Is.EqualTo(DieKind.Normal));

            // 同じ平均なら通常。
            var tie = Match("SBBBBBBBBB");
            Assert.That(CpuPlayer.Best(tie, tie.CurrentSeat), Is.EqualTo(DieKind.Normal));
        }

        [Test]
        public void PassingStartCountsTheLapBonus()
        {
            var match = Match("SRRRRRRBBR");
            var seat = match.CurrentSeat;
            match.Place(seat, 8, 10);

            // 通常の 2〜6 はスタートを通るか止まる（報酬つき）、小の 1〜3 は赤・ゴール・赤。
            Assert.That(CpuPlayer.Total(match, match.Config, seat, DieKind.Normal), Is.GreaterThan(0));
        }

        [Test]
        public void MistakesFollowThePercentAndTheSeed()
        {
            var flips = 0;
            for (var seed = 1; seed <= 1000; seed++)
            {
                var match = PartyMatch.Create(new PartyConfig(), StandardBoard.Create(), seed);
                var seat = match.CurrentSeat;
                var best = CpuPlayer.Best(match, seat);
                Assert.That(CpuPlayer.Choose(match, seat, 0), Is.EqualTo(best));
                Assert.That(CpuPlayer.Choose(match, seat, 100), Is.EqualTo(CpuPlayer.Other(best)));
                Assert.That(CpuPlayer.Choose(match, seat, 20), Is.EqualTo(CpuPlayer.Choose(match, seat, 20)), "同じ試合・同じ番なら同じ");
                if (CpuPlayer.Choose(match, seat, 20) != best) { flips++; }
            }

            Assert.That(flips, Is.InRange(150, 250));
        }

        [Test]
        public void EveryEventButAStepHasAMessageAndTheRulesUseTheConfig()
        {
            var config = new PartyConfig { BlueCoins = 7, LapBonus = 9, GoalBonus = 13, ForwardSteps = 4 };
            var board = StandardBoard.Create();
            for (var kind = PartyEventKind.RoundStarted; kind <= PartyEventKind.Finished; kind++)
            {
                var extra = kind == PartyEventKind.Landed ? (int)SquareKind.Blue : kind == PartyEventKind.Rolled ? (int)DieKind.Small : 0;
                var text = Texts.Describe(new PartyEvent(kind, kind == PartyEventKind.Finished ? -1 : 1, 2, extra), board, config);
                // 1 マス進むたびの知らせは出さない（駒の動きで見せる）。
                if (kind == PartyEventKind.Stepped) { Assert.That(text, Is.Empty); }
                else { Assert.That(text, Is.Not.Empty, kind.ToString()); }
            }

            var howTo = Texts.HowTo(config, board);
            foreach (var expected in new[] { "+9", "+13", "コイン +7", "4 マス進む", "20 マス" })
            {
                Assert.That(howTo.Contains(expected, StringComparison.Ordinal), Is.True, expected);
            }

            // 盤の札：全ての種類に札があり、数は設定から
            for (var kind = SquareKind.Start; kind <= SquareKind.Rest; kind++) { Assert.That(Texts.SquareTag(kind, config), Is.Not.Empty, kind.ToString()); }
            Assert.That(Texts.SquareTag(SquareKind.Blue, config), Is.EqualTo("青 +7"));
            Assert.That(Texts.SquareTag(SquareKind.Forward, config), Is.EqualTo("進む 4"));

            Assert.That(Texts.Describe(new PartyEvent(PartyEventKind.Moved, 0, 5, 1), board, config).Contains("進んで", StringComparison.Ordinal), Is.True);
            Assert.That(Texts.Describe(new PartyEvent(PartyEventKind.Moved, 0, 17, 1), board, config).Contains("戻って", StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void OutcomeAndStandingsFollowTheRanks()
        {
            var match = PartyMatch.Create(new PartyConfig(), StandardBoard.Create(), 3);
            match.Place(0, 0, 20, 1);
            match.Place(1, 0, 20, 1);
            match.Place(2, 0, 5, 0);
            match.Place(3, 0, 30, 0);
            Assert.That(Texts.Outcome(match), Is.EqualTo("あなたは 2 位（同率）"));
            var rows = Texts.Standings(match);
            Assert.That(rows, Has.Count.EqualTo(4));
            Assert.That(rows[0].StartsWith("1 位　CPU 3", StringComparison.Ordinal), Is.True, rows[0]);
            Assert.That(rows[1].StartsWith("2 位　あなた", StringComparison.Ordinal), Is.True, rows[1]);
            Assert.That(rows[2].StartsWith("2 位　CPU 1", StringComparison.Ordinal), Is.True, rows[2]);
            match.Place(3, 0, 1, 0);
            Assert.That(Texts.Outcome(match), Is.EqualTo("あなたの勝ち！ 1 位（同率）"));
        }
    }
}
