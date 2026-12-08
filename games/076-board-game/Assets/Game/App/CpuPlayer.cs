using System;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// CPU のサイコロの選び方：通常と小のそれぞれで、出うる全ての目について止まるマスの価値を数え、平均の大きい方を選ぶ（同じなら通常）。
    /// 先の出目は読まない（Core は出目を公開しない）。<c>mistakePercent</c> の割合で、わざと他方を選ぶ（乱数は試合のシード・ラウンドと座席から派生、
    /// サイコロ・イベントとは別の用途）。人の席の操縦役は割合 0 で同じ関数を使う。
    /// </summary>
    public static class CpuPlayer
    {
        /// <summary>乱数の用途（Core の用途 1〜3 と重ねない）。</summary>
        public const int PurposeMistake = 11;

        public static DieKind Choose(PartyMatch match, int seat, int mistakePercent)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var best = Best(match, seat);
            if (mistakePercent <= 0) { return best; }
            var random = RandomSeries.Derive(match.Seed, (match.Round * PartyConfig.Players) + seat, PurposeMistake);
            return random.Chance(mistakePercent) ? Other(best) : best;
        }

        /// <summary>期待値の大きい方（同じなら通常）。</summary>
        public static DieKind Best(PartyMatch match, int seat)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var config = match.Config;
            var normal = Total(match, config, seat, DieKind.Normal);
            var small = Total(match, config, seat, DieKind.Small);

            // 面の数が違うので、平均は交差して比べる（normal / 6 と small / 3）。
            return small * Dice.Faces(DieKind.Normal) > normal * Dice.Faces(DieKind.Small) ? DieKind.Small : DieKind.Normal;
        }

        public static DieKind Other(DieKind kind) => kind == DieKind.Normal ? DieKind.Small : DieKind.Normal;

        /// <summary>出うる全ての目の価値の和（コイン × 10 の整数）。</summary>
        public static long Total(PartyMatch match, PartyConfig config, int seat, DieKind kind)
        {
            var board = match.Board;
            var player = match.Player(seat);
            var total = 0L;
            for (var face = 1; face <= Dice.Faces(kind); face++)
            {
                var square = board.Ahead(player.Square, face);
                var passes = square < player.Square && square != 0;
                total += (passes ? config.LapBonus * 10L : 0) + Value(board.KindAt(square), config, player.Coins);
            }

            return total;
        }

        /// <summary>止まったマスの価値（コイン × 10）。コインは持っている分までしか減らない。</summary>
        public static long Value(SquareKind kind, PartyConfig config, int coins) => kind switch
        {
            SquareKind.Start => config.GoalBonus * 10L,
            SquareKind.Blue => config.BlueCoins * 10L,
            SquareKind.Red => -Math.Min((long)config.RedCoins, coins) * 10,
            SquareKind.Lucky => (config.LuckyMin + (long)config.LuckyMax) * 5,
            SquareKind.Forward => 10,
            SquareKind.Back => -10,
            SquareKind.Swap => 0,
            SquareKind.Donate => -Math.Min((long)config.DonateCoins * (PartyConfig.Players - 1), coins) * 10,
            SquareKind.Rest => -20,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
}
