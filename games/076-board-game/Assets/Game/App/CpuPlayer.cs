using System;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// CPU のサイコロの選び方：通常と小のそれぞれで、出うる全ての目について「その目の価値」を数え、平均の大きい方を選ぶ（同じなら通常）。
    /// 先の出目と幸運・入れ替えの乱数は読まない（Core は出目を公開しない）。<c>mistakePercent</c> の割合で、わざと他方を選ぶ
    /// （乱数は試合のシード・ラウンドと座席から派生、サイコロ・イベントとは別の用途）。人の席の操縦役は割合 0 で同じ関数を使う。
    /// <para>
    /// 目の価値 ＝ コインの即時の増減（Core と同じ順と規則で数える）＋ マスのヒューリスティックな位置の価値。
    /// 即時の増減：通過の報酬を足してから（上限で飽和）、止まったマスを通過後のコインで数える。青・ゴール・幸運は上限までの空き、
    /// 赤は持っている分、寄付は座席の順に「残りの持ち分・相手の空き」で切り詰めた額。幸運は出うる量それぞれを上限で飽和させた平均。
    /// 位置の価値（最後のラウンドでは 0）：進む・戻るは 1 周の報酬をマスの数で割った「1 マスの価値」× マス数、休みは −2 コイン、入れ替えは 0。
    /// 価値は整数で、単位は 1 / <see cref="Scale"/> コイン（幸運の平均と 1 マスの価値を割らずに数える）。
    /// </para>
    /// </summary>
    public static class CpuPlayer
    {
        /// <summary>乱数の用途（Core の用途 1〜3 と重ねない）。</summary>
        public const int PurposeMistake = 11;

        /// <summary>休み 1 回の見込みの損（コイン）。</summary>
        public const int RestPenaltyCoins = 2;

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
            var normal = Total(match, seat, DieKind.Normal);
            var small = Total(match, seat, DieKind.Small);

            // 面の数が違うので、平均は交差して比べる（normal / 6 と small / 3）。
            return small * Dice.Faces(DieKind.Normal) > normal * Dice.Faces(DieKind.Small) ? DieKind.Small : DieKind.Normal;
        }

        public static DieKind Other(DieKind kind) => kind == DieKind.Normal ? DieKind.Small : DieKind.Normal;

        /// <summary>幸運の量の数（LuckyMin〜LuckyMax）。</summary>
        public static long LuckyCount(PartyConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            return (long)config.LuckyMax - config.LuckyMin + 1;
        }

        /// <summary>価値の単位：1 コイン ＝ <c>Scale</c>（幸運の量の数 × マスの数）。</summary>
        public static long Scale(PartyMatch match)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            return LuckyCount(match.Config) * match.Board.Count;
        }

        /// <summary>出うる全ての目の価値の和（単位は <see cref="Scale"/>）。</summary>
        public static long Total(PartyMatch match, int seat, DieKind kind)
        {
            var total = 0L;
            for (var face = 1; face <= Dice.Faces(kind); face++) { total += FaceValue(match, seat, face); }
            return total;
        }

        /// <summary>目 <paramref name="face"/> の価値（単位は <see cref="Scale"/>）：コインの即時の増減 ＋ 位置の価値。</summary>
        public static long FaceValue(PartyMatch match, int seat, int face)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var config = match.Config;
            var board = match.Board;
            var scale = Scale(match);
            var player = match.Player(seat);
            var square = board.Ahead(player.Square, face);
            var kind = board.KindAt(square);

            // Core の解決と同じ順：通過の報酬（上限で飽和）→ 止まったマス（通過後のコインで）
            var passes = square < player.Square && square != 0;
            long coins = passes ? Saturate(player.Coins, config.LapBonus, config.MaxCoins) : player.Coins;
            var value = (coins - player.Coins) * scale;
            value += kind switch
            {
                SquareKind.Start => (Saturate(coins, config.GoalBonus, config.MaxCoins) - coins) * scale,
                SquareKind.Blue => (Saturate(coins, config.BlueCoins, config.MaxCoins) - coins) * scale,
                SquareKind.Red => -Math.Min(config.RedCoins, coins) * scale,
                SquareKind.Lucky => LuckySum(coins, config) * board.Count,
                SquareKind.Donate => -Donated(match, seat, coins) * scale,
                _ => 0,
            };

            // 位置の価値：最後のラウンドでは次の手番がないので数えない
            if (match.Round < match.Rounds - 1)
            {
                var perSquare = config.LapBonus * LuckyCount(config);
                value += kind switch
                {
                    SquareKind.Forward => config.ForwardSteps * perSquare,
                    SquareKind.Back => -config.BackSteps * perSquare,
                    SquareKind.Rest => -RestPenaltyCoins * scale,
                    _ => 0,
                };
            }

            return value;
        }

        /// <summary>コイン <paramref name="coins"/> のときの幸運の増分の和 Σ_{r=LuckyMin}^{LuckyMax} min(r, 上限までの空き)。等差数列の和で数える。</summary>
        public static long LuckySum(long coins, PartyConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            long a = config.LuckyMin;
            long b = config.LuckyMax;
            var room = Math.Max(0L, config.MaxCoins - coins);
            if (room >= b) { return (a + b) * (b - a + 1) / 2; }
            if (room <= a) { return room * (b - a + 1); }
            return ((a + room) * (room - a + 1) / 2) + (room * (b - room));
        }

        /// <summary>寄付で実際に払う額：座席の順に、残りの持ち分と相手の上限までの空きで切り詰める（Core の受け渡しと同じ）。</summary>
        public static long Donated(PartyMatch match, int seat, long coins)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            var config = match.Config;
            var paid = 0L;
            for (var other = 0; other < PartyConfig.Players; other++)
            {
                if (other == seat) { continue; }
                var moved = Math.Min(config.DonateCoins, Math.Min(coins - paid, (long)config.MaxCoins - match.Player(other).Coins));
                paid += Math.Max(0L, moved);
            }

            return paid;
        }

        private static long Saturate(long coins, long delta, long max) => Math.Max(0L, Math.Min(max, coins + delta));
    }
}
