using System;

namespace Game.Core
{
    /// <summary>採点：星（1〜3）か敗北（星 0）と、最適値に対する上乗せ（千分率、切り上げ）。</summary>
    public readonly struct Grade
    {
        public Grade(int stars, long overPermille)
        {
            Stars = stars;
            OverPermille = overPermille;
        }

        /// <summary>0 なら敗北。</summary>
        public int Stars { get; }

        public bool Lost => Stars == 0;

        /// <summary>(総距離 − 最適値) / 最適値 の千分率（切り上げ。0 なら最適）。</summary>
        public long OverPermille { get; }

        /// <summary>
        /// 総距離が最適値の (100 + p)% 以下かを整数で判定する：総距離 × 100 ≤ 最適値 × (100 + p)。
        /// 星 3 → 星 2 → 星 1 の順に見て、どれにも入らなければ敗北。
        /// </summary>
        public static Grade Of(long total, long optimum, RoutingConfig config)
        {
            if (optimum < 1) { throw new ArgumentOutOfRangeException(nameof(optimum), optimum, "最適値は 1 以上です。"); }
            if (total < optimum) { throw new ArgumentOutOfRangeException(nameof(total), total, "総距離が最適値より短くなっています。"); }
            var stars = Within(total, optimum, config.StarThreePercent) ? 3
                : Within(total, optimum, config.StarTwoPercent) ? 2
                : Within(total, optimum, config.StarOnePercent) ? 1
                : 0;
            var over = total - optimum;
            return new Grade(stars, ((over * 1000) + optimum - 1) / optimum);
        }

        /// <summary>その星の上限の総距離（これ以下なら届く）。</summary>
        public static long Limit(long optimum, int percent) => optimum * (100 + percent) / 100;

        private static bool Within(long total, long optimum, int percent) => total * 100 <= optimum * (100 + percent);
    }
}
