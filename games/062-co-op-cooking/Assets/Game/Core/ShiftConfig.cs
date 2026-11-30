using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 営業（1 試合）の調整値。全て整数で、時間は Tick（60 Tick = 1 秒）。
    /// 範囲は <see cref="Validate"/> で検証し、試合は作ったときの写しだけを使う。
    /// </summary>
    public sealed class ShiftConfig
    {
        public const int TickRate = Units.TickRate;
        public const long MaxScore = 99_999_999L;

        /// <summary>営業の長さ。この Tick 数を進めたら終わり、以後の提供は無効。</summary>
        public int DurationTicks = 180 * TickRate;

        /// <summary>人物の速さ（1 Tick の単位。1 マス = 256 単位）。斜めは 181/256 倍。</summary>
        public int ChefSpeed = 20;

        /// <summary>人物の当たりの大きさ（正方形の 1 辺、単位）。</summary>
        public int ChefSize = 192;

        public int ChopTicks = 90;
        public int GrillTicks = 300;

        /// <summary>焼き上がってから焦げるまでの Tick。</summary>
        public int BurnTicks = 360;

        public int SaladPoints = 20;
        public int DonPoints = 30;
        public int FishPoints = 40;

        /// <summary>注文が出る間隔。</summary>
        public int OrderIntervalTicks = 12 * TickRate;

        /// <summary>注文の待ち時間。出てからこの Tick 数で期限切れ。</summary>
        public int OrderLifetimeTicks = 60 * TickRate;

        /// <summary>同時に並ぶ注文の数の上限。</summary>
        public int MaxOrders = 4;

        /// <summary>期限内に出したときのチップの上限（残り時間の割合を掛けて切り捨て）。</summary>
        public int TipMax = 10;

        /// <summary>期限切れの減点（正の値を引く）。</summary>
        public int ExpirePenalty = 10;

        /// <summary>この得点以上で成功。</summary>
        public int TargetScore = 200;

        /// <summary>星 2・星 3 の得点（星 1 は <see cref="TargetScore"/>）。</summary>
        public int TwoStarScore = 300;
        public int ThreeStarScore = 400;

        public ShiftConfig Copy() => (ShiftConfig)MemberwiseClone();

        /// <summary>範囲の外の値と、値の組み合わせの誤りを全て挙げる（空なら有効）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(DurationTicks), DurationTicks, TickRate, 30 * 60 * TickRate);
            Range(nameof(ChefSize), ChefSize, 64, Units.Tile - 16);
            Range(nameof(ChefSpeed), ChefSpeed, 1, 64);
            if ((long)ChefSpeed >= ChefSize) { e.Add($"{nameof(ChefSpeed)}（{ChefSpeed}）は {nameof(ChefSize)}（{ChefSize}）より小さくする（1 Tick で相手をすり抜けない）"); }
            Range(nameof(ChopTicks), ChopTicks, 1, 60 * TickRate);
            Range(nameof(GrillTicks), GrillTicks, 1, 60 * TickRate);
            Range(nameof(BurnTicks), BurnTicks, 1, 60 * TickRate);
            Range(nameof(SaladPoints), SaladPoints, 0, 9999);
            Range(nameof(DonPoints), DonPoints, 0, 9999);
            Range(nameof(FishPoints), FishPoints, 0, 9999);
            Range(nameof(OrderIntervalTicks), OrderIntervalTicks, 1, 10 * 60 * TickRate);
            Range(nameof(OrderLifetimeTicks), OrderLifetimeTicks, 1, 10 * 60 * TickRate);
            Range(nameof(MaxOrders), MaxOrders, 1, 6);
            Range(nameof(TipMax), TipMax, 0, 9999);
            Range(nameof(ExpirePenalty), ExpirePenalty, 0, 9999);
            Range(nameof(TargetScore), TargetScore, 1, MaxScore);
            Range(nameof(TwoStarScore), TwoStarScore, 1, MaxScore);
            Range(nameof(ThreeStarScore), ThreeStarScore, 1, MaxScore);
            if (TwoStarScore <= TargetScore || ThreeStarScore <= TwoStarScore)
            {
                e.Add($"星の得点は {nameof(TargetScore)}（{TargetScore}）＜ {nameof(TwoStarScore)}（{TwoStarScore}）＜ {nameof(ThreeStarScore)}（{ThreeStarScore}）の順にする");
            }

            // 1 試合で出うる注文の数 × 1 皿の最大の点が得点の上限を超えない（long で数える）。
            // 注文は間隔のほか「待っている注文が 0 になった Tick」にも出るので、間隔では数を抑えられない。
            // 1 Tick に出る注文は 1 つまでなので、営業の Tick 数を上界にする
            var orders = (long)DurationTicks;
            var perOrder = (long)System.Math.Max(System.Math.Max(SaladPoints, DonPoints), FishPoints) + TipMax + ExpirePenalty;
            if (orders * perOrder > MaxScore) { e.Add($"注文の数（{orders}）× 1 皿の点（{perOrder}）が得点の上限 {MaxScore} を超えます"); }
            return e;
        }

        internal uint Fingerprint()
        {
            var h = StateHash.Start();
            h.Mix(DurationTicks);
            h.Mix(ChefSpeed);
            h.Mix(ChefSize);
            h.Mix(ChopTicks);
            h.Mix(GrillTicks);
            h.Mix(BurnTicks);
            h.Mix(SaladPoints);
            h.Mix(DonPoints);
            h.Mix(FishPoints);
            h.Mix(OrderIntervalTicks);
            h.Mix(OrderLifetimeTicks);
            h.Mix(MaxOrders);
            h.Mix(TipMax);
            h.Mix(ExpirePenalty);
            h.Mix(TargetScore);
            h.Mix(TwoStarScore);
            h.Mix(ThreeStarScore);
            return h.Value;
        }
    }
}
