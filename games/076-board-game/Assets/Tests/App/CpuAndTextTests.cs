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
            Assert.That(CpuPlayer.Total(match, seat, DieKind.Normal), Is.GreaterThan(0));
        }

        [Test]
        public void ThePassBonusIsCountedBeforeTheLandingAndSaturates()
        {
            var match = Match("SRRRRRRBBR");
            var seat = match.CurrentSeat;
            var scale = CpuPlayer.Scale(match);

            // 0 枚で通過して赤：通過の +5 の後に −3 を払う（通過前の 0 枚で数えると −0）。
            match.Place(seat, 8, 0);
            Assert.That(CpuPlayer.FaceValue(match, seat, 3), Is.EqualTo(2 * scale));

            // 上限の 1 枚手前で通過して青：上限で飽和して +1 だけ。
            var blue = Match("SBBBBBBBBB");
            blue.Place(seat, 8, blue.Config.MaxCoins - 1);
            Assert.That(CpuPlayer.FaceValue(blue, seat, 3), Is.EqualTo(1 * scale));

            // 上限ちょうどでゴールに止まる：何も増えない。
            blue.Place(seat, 8, blue.Config.MaxCoins);
            Assert.That(CpuPlayer.FaceValue(blue, seat, 2), Is.EqualTo(0));
        }

        [Test]
        public void FaceValueMatchesTheCoinsCoreMovesInTheLastRound()
        {
            // 最後のラウンドでは位置の価値が 0 なので、幸運以外の目の価値は Core が実際に動かすコインと一致する。
            var config = new PartyConfig { Rounds = 1 };
            var board = StandardBoard.Create();
            var random = RandomSeries.Derive(76, 0, 1);
            var compared = new int[(int)SquareKind.Rest + 1];
            for (var seed = 1; seed <= 4000; seed++)
            {
                var match = PartyMatch.Create(config, board, seed);
                var seat = match.CurrentSeat;
                for (var s = 0; s < PartyConfig.Players; s++) { match.Place(s, random.Range(0, board.Count - 1), Coins(random, config)); }
                var values = new long[Dice.Faces(DieKind.Normal) + 1];
                for (var face = 1; face < values.Length; face++) { values[face] = CpuPlayer.FaceValue(match, seat, face); }
                var before = match.Player(seat).Coins;
                Assert.That(match.Roll(seat, DieKind.Normal), Is.EqualTo(TurnResult.Done));
                var rolled = 0;
                var landed = SquareKind.Start;
                foreach (var e in match.Events)
                {
                    if (e.Kind == PartyEventKind.Rolled) { rolled = e.Value; }
                    if (e.Kind == PartyEventKind.Landed) { landed = (SquareKind)e.Extra; }
                }

                if (landed == SquareKind.Lucky) { continue; }
                compared[(int)landed]++;
                Assert.That(values[rolled], Is.EqualTo((match.Player(seat).Coins - before) * CpuPlayer.Scale(match)), $"シード {seed}・{landed}");
            }

            for (var kind = SquareKind.Start; kind <= SquareKind.Rest; kind++)
            {
                if (kind != SquareKind.Lucky) { Assert.That(compared[(int)kind], Is.GreaterThan(0), kind.ToString()); }
            }
        }

        [Test]
        public void LuckySumMatchesTheSaturatedAmountsOneByOne()
        {
            var configs = new[]
            {
                new PartyConfig(),
                new PartyConfig { LuckyMin = 3, LuckyMax = 3 },
                new PartyConfig { LuckyMin = 2, LuckyMax = 9, MaxCoins = 50 },
            };
            foreach (var config in configs)
            {
                for (long coins = 0; coins <= config.MaxCoins; coins++)
                {
                    var expected = 0L;
                    for (var r = config.LuckyMin; r <= config.LuckyMax; r++) { expected += Math.Min(r, config.MaxCoins - coins); }
                    Assert.That(CpuPlayer.LuckySum(coins, config), Is.EqualTo(expected), $"{config.LuckyMin}〜{config.LuckyMax}・{coins}/{config.MaxCoins}");
                }
            }
        }

        [Test]
        public void DonationIsCutByTheReceiversRoom()
        {
            var match = PartyMatch.Create(new PartyConfig { DonateCoins = 4 }, StandardBoard.Create(), 1);
            var seat = match.CurrentSeat;
            var others = 0;
            for (var s = 0; s < PartyConfig.Players; s++)
            {
                if (s == seat) { continue; }

                // 1 人は上限、1 人は上限の 1 枚手前、1 人は空きが十分。
                match.Place(s, 0, match.Config.MaxCoins - (others == 0 ? 0 : others == 1 ? 1 : 100));
                others++;
            }

            Assert.That(CpuPlayer.Donated(match, seat, 100), Is.EqualTo(0 + 1 + 4));
            Assert.That(CpuPlayer.Donated(match, seat, 3), Is.EqualTo(3), "持っている分まで");
        }

        [Test]
        public void StepsScaleThePositionValueAndTheLastRoundIgnoresIt()
        {
            var board = StandardBoard.Create();
            var forward = Square(board, SquareKind.Forward);
            var back = Square(board, SquareKind.Back);
            var rest = Square(board, SquareKind.Rest);
            long Value(int steps, int square, bool last)
            {
                var config = new PartyConfig { ForwardSteps = steps, BackSteps = steps, Rounds = last ? 1 : 10 };
                var match = PartyMatch.Create(config, board, 1);
                var seat = match.CurrentSeat;
                match.Place(seat, (square - 1 + board.Count) % board.Count, 10);
                return CpuPlayer.FaceValue(match, seat, 1);
            }

            const int three = 3;
            const int six = 6;
            Assert.That(Value(three, forward, false), Is.GreaterThan(0));
            Assert.That(Value(six, forward, false), Is.EqualTo(2 * Value(three, forward, false)));
            Assert.That(Value(three, back, false), Is.LessThan(0));
            Assert.That(Value(six, back, false), Is.EqualTo(2 * Value(three, back, false)));
            Assert.That(Value(three, rest, false), Is.LessThan(0));
            Assert.That(Value(three, forward, true), Is.EqualTo(0));
            Assert.That(Value(three, back, true), Is.EqualTo(0));
            Assert.That(Value(three, rest, true), Is.EqualTo(0));
        }

        private static int Square(BoardLayout board, SquareKind kind)
        {
            for (var i = 0; i < board.Count; i++)
            {
                if (board.KindAt(i) == kind) { return i; }
            }

            throw new ArgumentException(kind.ToString());
        }

        private static int Coins(RandomSeries random, PartyConfig config) => random.Range(0, 3) switch
        {
            0 => random.Range(0, 4),
            1 => random.Range(config.MaxCoins - 6, config.MaxCoins),
            _ => random.Range(0, config.MaxCoins),
        };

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
