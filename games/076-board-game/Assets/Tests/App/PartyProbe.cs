using System;
using System.Text;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 既定値を決めるための測定（手動で流す）。Core を直接回し、座席 0 の戦略ごとの 1 位の率・コイン、手番の位置ごとの 1 位の率、
    /// イベントの頻度を出す。シード 1〜<see cref="Seeds"/>（遊べるかの検証のシード 7601〜 とは分ける）。
    /// 実行：dotnet test games/076-board-game/dotnet/App.Tests --filter PartyProbe --logger "console;verbosity=detailed"
    /// </summary>
    [Explicit("測定用")]
    public sealed class PartyProbe
    {
        private const int Seeds = 2000;

        private enum Strategy
        {
            Best,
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
                var coins = 0L;
                var shared = 0;
                for (var seed = 1; seed <= Seeds; seed++)
                {
                    var match = Run(config, board, seed, strategy, play.CpuMistakePercent, null);
                    var ranks = match.Ranks();
                    if (ranks[0] == 1) { first++; }
                    coins += match.Player(0).Coins;
                    var ones = 0;
                    foreach (var r in ranks) { if (r == 1) { ones++; } }
                    if (ones > 1) { shared++; }
                }

                report.AppendLine($"座席 0 が {strategy}：1 位 {Percent(first)}・平均コイン {coins / (double)Seeds:F1}・1 位が同率 {Percent(shared)}");
            }

            // 全員が CPU（ゆらぎあり）のときの、手番の位置ごとの 1 位の率とコインの分布。
            var byPosition = new int[PartyConfig.Players];
            var landings = new long[(int)SquareKind.Rest + 1];
            var min = int.MaxValue;
            var max = 0;
            for (var seed = 1; seed <= Seeds; seed++)
            {
                var match = Run(config, board, seed, Strategy.Cpu, play.CpuMistakePercent, landings);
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

        private static PartyMatch Run(PartyConfig config, BoardLayout board, int seed, Strategy strategy, int mistake, long[]? landings)
        {
            var match = PartyMatch.Create(config, board, seed);
            var random = RandomSeries.Derive(seed, 0, 99);
            while (match.Status == MatchStatus.Running)
            {
                var seat = match.CurrentSeat;
                var die = seat != 0 ? CpuPlayer.Choose(match, seat, mistake) : strategy switch
                {
                    Strategy.Best => CpuPlayer.Best(match, seat),
                    Strategy.Cpu => CpuPlayer.Choose(match, seat, mistake),
                    Strategy.AlwaysNormal => DieKind.Normal,
                    Strategy.AlwaysSmall => DieKind.Small,
                    Strategy.Random => random.Chance(50) ? DieKind.Normal : DieKind.Small,
                    _ => throw new ArgumentOutOfRangeException(nameof(strategy)),
                };
                match.Roll(seat, die);
                if (landings == null) { continue; }
                foreach (var e in match.Events)
                {
                    if (e.Kind == PartyEventKind.Landed) { landings[e.Extra]++; }
                }
            }

            return match;
        }

        private static string Percent(int count) => $"{count * 100.0 / Seeds:F1}%";
    }
}
