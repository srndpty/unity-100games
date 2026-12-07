using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 ラウンドの設定。距離は道路の長さ（整数）、時間は Tick（60 Tick/秒）。浮動小数点を使わないので Mono と .NET で同じ結果になる。
    /// 車両は 2 つの配列（所属倉庫・容量）の同じ番号で 1 台を表す。
    /// </summary>
    [Serializable]
    public sealed class RoutingConfig
    {
        public const int MaxVehicles = 4;

        /// <summary>注文の数の上限。厳密解の表が 3^n × サイト数なので 9 で抑える（19683 × 7）。</summary>
        public const int MaxOrders = 9;

        public const int MaxCapacity = 99;

        public const int MaxRange = 99999;

        public const int MaxClosures = 4;

        /// <summary>星の閾値（最適値に対する上乗せの百分率）の上限。</summary>
        public const int MaxPercent = 1000;

        public const int MaxRestarts = 64;

        public const int MaxAttempts = 1000;

        /// <summary>再生の距離の細かさ：道路の長さ 1 を何等分して進めるか。</summary>
        public const int PlaybackScale = 60;

        public const int MaxPlaybackSpeed = 600;

        public const int MaxDwellTicks = 600;

        /// <summary>車両ごとの所属倉庫（サイトの番号）。</summary>
        public int[] VehicleHomes = { 0, 0, 1 };

        /// <summary>車両ごとの容量。</summary>
        public int[] VehicleCapacities = { 10, 10, 14 };

        /// <summary>車両ごとの走行距離の上限（所属倉庫を出て戻るまで）。</summary>
        public int[] VehicleRanges = { 340, 340, 340 };

        public int OrderCountMin = 7;

        public int OrderCountMax = 8;

        public int AmountMin = 2;

        public int AmountMax = 6;

        public int ClosuresMin;

        public int ClosuresMax = 2;

        /// <summary>総距離が最適値の (100 + これ)% 以下なら星 3。</summary>
        public int StarThreePercent = 5;

        public int StarTwoPercent = 15;

        /// <summary>これを超えたら敗北。</summary>
        public int StarOnePercent = 30;

        /// <summary>最適化の多点スタートの回数（構築法から始める 1 回に加える、乱択の挿入順から始める回数）。</summary>
        public int Restarts = 8;

        /// <summary>盤の生成で、検出に掛かった盤を引き直す回数の上限。超えたら例外。</summary>
        public int GenerationAttempts = 64;

        /// <summary>再生で 1 Tick に進む距離（道路の長さ 1 ＝ <see cref="PlaybackScale"/>）。</summary>
        public int PlaybackSpeed = 40;

        /// <summary>停車ごとに止まる Tick 数。</summary>
        public int DwellTicks = 20;

        public int VehicleCount => VehicleHomes.Length;

        public RoutingConfig Copy()
        {
            var copy = (RoutingConfig)MemberwiseClone();
            copy.VehicleHomes = (int[])VehicleHomes.Clone();
            copy.VehicleCapacities = (int[])VehicleCapacities.Clone();
            copy.VehicleRanges = (int[])VehicleRanges.Clone();
            return copy;
        }

        /// <summary>範囲を検証する。満たさなければ理由付きの例外。</summary>
        public void Validate(RoadMap map)
        {
            if (VehicleHomes == null || VehicleCapacities == null || VehicleRanges == null) { throw new ArgumentException("車両の配列がありません。"); }
            if (VehicleHomes.Length != VehicleCapacities.Length || VehicleHomes.Length != VehicleRanges.Length)
            {
                throw new ArgumentException($"{nameof(VehicleHomes)}・{nameof(VehicleCapacities)}・{nameof(VehicleRanges)} の長さが違います。");
            }

            Require(VehicleHomes.Length, 1, MaxVehicles, "車両の数");
            var largest = 0;
            for (var v = 0; v < VehicleHomes.Length; v++)
            {
                Require(VehicleHomes[v], 0, map.DepotCount - 1, $"{nameof(VehicleHomes)}[{v}]");
                Require(VehicleCapacities[v], 1, MaxCapacity, $"{nameof(VehicleCapacities)}[{v}]");
                Require(VehicleRanges[v], 1, MaxRange, $"{nameof(VehicleRanges)}[{v}]");
                largest = Math.Max(largest, VehicleCapacities[v]);
            }

            Require(OrderCountMin, 1, MaxOrders, nameof(OrderCountMin));
            Require(OrderCountMax, OrderCountMin, MaxOrders, nameof(OrderCountMax));
            Require(AmountMin, 1, largest, nameof(AmountMin));
            Require(AmountMax, AmountMin, largest, nameof(AmountMax));
            Require(ClosuresMin, 0, Math.Min(MaxClosures, map.Roads.Count), nameof(ClosuresMin));
            Require(ClosuresMax, ClosuresMin, Math.Min(MaxClosures, map.Roads.Count), nameof(ClosuresMax));
            Require(StarThreePercent, 0, MaxPercent, nameof(StarThreePercent));
            Require(StarTwoPercent, StarThreePercent, MaxPercent, nameof(StarTwoPercent));
            Require(StarOnePercent, StarTwoPercent, MaxPercent, nameof(StarOnePercent));
            Require(Restarts, 0, MaxRestarts, nameof(Restarts));
            Require(GenerationAttempts, 1, MaxAttempts, nameof(GenerationAttempts));
            Require(PlaybackSpeed, 1, MaxPlaybackSpeed, nameof(PlaybackSpeed));
            Require(DwellTicks, 0, MaxDwellTicks, nameof(DwellTicks));
        }

        /// <summary>全ての値を混ぜる（ラウンドの指紋）。</summary>
        internal void MixInto(ref StateHash hash)
        {
            hash.Mix(VehicleHomes.Length);
            for (var v = 0; v < VehicleHomes.Length; v++)
            {
                hash.Mix(VehicleHomes[v]);
                hash.Mix(VehicleCapacities[v]);
                hash.Mix(VehicleRanges[v]);
            }

            hash.Mix(OrderCountMin);
            hash.Mix(OrderCountMax);
            hash.Mix(AmountMin);
            hash.Mix(AmountMax);
            hash.Mix(ClosuresMin);
            hash.Mix(ClosuresMax);
            hash.Mix(StarThreePercent);
            hash.Mix(StarTwoPercent);
            hash.Mix(StarOnePercent);
            hash.Mix(Restarts);
            hash.Mix(GenerationAttempts);
            hash.Mix(PlaybackSpeed);
            hash.Mix(DwellTicks);
        }

        internal static void Require(int value, int min, int max, string name)
        {
            if (value < min || value > max) { throw new ArgumentOutOfRangeException(name, value, $"{min}〜{max} の範囲で指定してください。"); }
        }
    }
}
