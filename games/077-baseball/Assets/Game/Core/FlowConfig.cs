using System;

namespace Game.Core
{
    /// <summary>
    /// 画面の進み方と CPU の強さの設定（設定アセットに出す）。規則（<see cref="BallConfig"/>）とは分ける。
    /// Tick の速さは規則の <see cref="BallConfig.TicksPerSecond"/>（球の速さが Tick で決まるので変えない）。
    /// </summary>
    [Serializable]
    public sealed class FlowConfig
    {
        /// <summary>早送り（F）の倍率。人が操作する場面（人の投球の選択とワインドアップ、人の打席の投球中）は等速。</summary>
        public int FastMultiplier = 4;

        /// <summary>1 フレームで進める Tick の上限（処理落ちしたら超えた区間を飛ばす）。</summary>
        public int MaxTicksPerFrame = 32;

        /// <summary>CPU の投手が球種とコースを決めるまでの Tick。</summary>
        public int CpuThinkTicks = 45;

        /// <summary>CPU の投手がゾーンの中へ投げる割合（％）。</summary>
        public int CpuStrikePercent = 65;

        /// <summary>CPU の投手のリリースのずれの最大（Tick、コントロール 1 のとき。10 で 1/10）。</summary>
        public int CpuReleaseError = 9;

        /// <summary>CPU の打者がカーソルを動かし始めるまでの Tick（リリースから）。</summary>
        public int CpuReactTicks = 6;

        /// <summary>CPU の打者の狙いのずれの最大（mm、各軸）。</summary>
        public int CpuAimError = 110;

        /// <summary>CPU の打者のスイングの時機のずれの最大（Tick）。</summary>
        public int CpuTimingError = 4;

        /// <summary>CPU の打者がゾーンの球を振る割合（％）。</summary>
        public int CpuSwingPercent = 80;

        /// <summary>CPU の打者がゾーンの外の球を振る割合（％）。</summary>
        public int CpuChasePercent = 25;

        public FlowConfig Copy() => (FlowConfig)MemberwiseClone();

        /// <summary>範囲外なら理由付きの例外。</summary>
        public void Validate()
        {
            Require(FastMultiplier, 1, 16, nameof(FastMultiplier));
            Require(MaxTicksPerFrame, 1, 1000, nameof(MaxTicksPerFrame));
            Require(CpuThinkTicks, 0, BallConfig.MaxDuration, nameof(CpuThinkTicks));
            Require(CpuStrikePercent, 0, 100, nameof(CpuStrikePercent));
            Require(CpuReleaseError, 0, 60, nameof(CpuReleaseError));
            Require(CpuReactTicks, 0, 60, nameof(CpuReactTicks));
            Require(CpuAimError, 0, 1000, nameof(CpuAimError));
            Require(CpuTimingError, 0, 30, nameof(CpuTimingError));
            Require(CpuSwingPercent, 0, 100, nameof(CpuSwingPercent));
            Require(CpuChasePercent, 0, 100, nameof(CpuChasePercent));
        }

        private static void Require(int value, int min, int max, string name)
        {
            if (value < min || value > max) { throw new ArgumentException($"{name} は {min}〜{max}（{value}）。"); }
        }
    }
}
