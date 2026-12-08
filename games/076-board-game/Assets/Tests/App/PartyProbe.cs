using System;
using System.Text;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 既定値を決めるための測定（手動で流す）。Core を直接回し、座席 0 の戦略ごとの 1 位の率（同率を含む・単独）・平均順位・平均コイン・
    /// 小サイコロを選んだ率、手番の位置ごとの 1 位の率、イベントの頻度を出す。他の席は製品の CPU（ゆらぎあり）。
    /// Legacy はレビュー前の評価（通過の報酬を止まったマスと別に足し、上限の飽和・寄付の相手の空き・最後のラウンドを見ない）で、比較のためにここにだけ残す。シード 1〜<see cref="Seeds"/>（遊べるかの検証のシード 7601〜 とは分ける）。
    /// 実行：dotnet test games/076-board-game/dotnet/App.Tests --filter PartyProbe --logger "console;verbosity=detailed"
    /// </summary>
    [Explicit("測定用")]
    public sealed class PartyProbe
    {
        private const int Seeds = 2000;

        private enum Strategy
        {
            Best,
            Legacy,
            Cpu,
            AlwaysNormal,
            AlwaysSmall,
            Random,
        }

        [Test]
        public void Measure()
        {
            var config = new PartyConfig();
            var play = new PlayConfig();
            var board = StandardBoard.Create();
            var report = new StringBuilder();
            for (var strategy = Strategy.Best; strategy <= Strategy.Random; strategy++)
            {
                var first = 0;
                var solo = 0;
                var rankSum = 0L;
                var coins = 0L;
                var small = new long[2];
                for (var seed = 1; seed <= Seeds; seed++)
                {
                    var match = Run(config, board, seed, strategy, play.CpuMistakePercent, null, small);
                    var ranks = match.Ranks();
                    var ones = 0;
                    foreach (var r in ranks) { if (r == 1) { ones++; } }
                    if (ranks[0] == 1) { first++; }
                    if (ranks[0] == 1 && ones == 1) { solo++; }
                    rankSum += ranks[0];
                    coins += match.Player(0).Coins;
                }

                report.AppendLine($"座席 0 が {strategy}：1 位 {Percent(first)}（単独 {Percent(solo)}）・平均順位 {rankSum / (double)Seeds:F3}・平均コイン {coins / (double)Seeds:F1}・小 {small[1] * 100.0 / Math.Max(1, small[0]):F1}%");
            }

            // 全員が CPU（ゆらぎあり）のときの、手番の位置ごとの 1 位の率とコインの分布。
            var byPosition = new int[PartyConfig.Players];
            var landings = new long[(int)SquareKind.Rest + 1];
            var min = int.MaxValue;
            var max = 0;
            for (var seed = 1; seed <= Seeds; seed++)
            {
                var match = Run(config, board, seed, Strategy.Cpu, play.CpuMistakePercent, landings, null);
                var ranks = match.Ranks();
                for (var i = 0; i < PartyConfig.Players; i++)
                {
                    var seat = match.OrderAt(i);
                    if (ranks[seat] == 1) { byPosition[i]++; }
                    min = Math.Min(min, match.Player(seat).Coins);
                    max = Math.Max(max, match.Player(seat).Coins);
                }
            }

            report.AppendLine($"手番の位置ごとの 1 位：{Percent(byPosition[0])} / {Percent(byPosition[1])} / {Percent(byPosition[2])} / {Percent(byPosition[3])}");
            report.AppendLine($"終わりのコイン：最小 {min}・最大 {max}");
            report.Append("1 試合あたりの止まった回数：");
            for (var kind = SquareKind.Start; kind <= SquareKind.Rest; kind++)
            {
                report.Append($"{Texts.SquareName(kind)} {landings[(int)kind] / (double)Seeds:F2}　");
            }

            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary><paramref name="small"/>：[0] 座席 0 が振った数、[1] そのうち小。</summary>
        private static PartyMatch Run(PartyConfig config, BoardLayout board, int seed, Strategy strategy, int mistake, long[]? landings, long[]? small)
        {
            var match = PartyMatch.Create(config, board, seed);
            var random = RandomSeries.Derive(seed, 0, 99);
            while (match.Status == MatchStatus.Running)
            {
                var seat = match.CurrentSeat;
                var die = seat != 0 ? CpuPlayer.Choose(match, seat, mistake) : strategy switch
                {
                    Strategy.Best => CpuPlayer.Best(match, seat),
                    Strategy.Legacy => Legacy(match, seat),
                    Strategy.Cpu => CpuPlayer.Choose(match, seat, mistake),
                    Strategy.AlwaysNormal => DieKind.Normal,
                    Strategy.AlwaysSmall => DieKind.Small,
                    Strategy.Random => random.Chance(50) ? DieKind.Normal : DieKind.Small,
                    _ => throw new ArgumentOutOfRangeException(nameof(strategy)),
                };
                var resting = match.Player(seat).Resting;
                match.Roll(seat, die);
                if (small != null && seat == 0 && !resting)
                {
                    small[0]++;
                    if (die == DieKind.Small) { small[1]++; }
                }

                if (landings == null) { continue; }
                foreach (var e in match.Events)
                {
                    if (e.Kind == PartyEventKind.Landed) { landings[e.Extra]++; }
                }
            }

            return match;
        }

        /// <summary>レビュー前の評価（比較用）。</summary>
        private static DieKind Legacy(PartyMatch match, int seat)
        {
            long Total(DieKind kind)
            {
                var config = match.Config;
                var player = match.Player(seat);
                var total = 0L;
                for (var face = 1; face <= Dice.Faces(kind); face++)
                {
                    var square = match.Board.Ahead(player.Square, face);
                    var passes = square < player.Square && square != 0;
                    total += (passes ? config.LapBonus * 10L : 0) + match.Board.KindAt(square) switch
                    {
                        SquareKind.Start => config.GoalBonus * 10L,
                        SquareKind.Blue => config.BlueCoins * 10L,
                        SquareKind.Red => -Math.Min((long)config.RedCoins, player.Coins) * 10,
                        SquareKind.Lucky => (config.LuckyMin + (long)config.LuckyMax) * 5,
                        SquareKind.Forward => 10,
                        SquareKind.Back => -10,
                        SquareKind.Donate => -Math.Min((long)config.DonateCoins * (PartyConfig.Players - 1), player.Coins) * 10,
                        SquareKind.Rest => -20,
                        _ => 0,
                    };
                }

                return total;
            }

            return Total(DieKind.Small) * Dice.Faces(DieKind.Normal) > Total(DieKind.Normal) * Dice.Faces(DieKind.Small) ? DieKind.Small : DieKind.Normal;
        }

        private static string Percent(int count) => $"{count * 100.0 / Seeds:F1}%";
    }
}
