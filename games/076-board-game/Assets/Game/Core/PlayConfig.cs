using System;

namespace Game.Core
{
    /// <summary>
    /// 画面の進み方と CPU の設定（遊んで決める値なので設定アセットに出す）。Core の試合は時間を持たず、これは App の Flow が使う。
    /// 演出の長さは Tick（等速で 1 秒 <see cref="TicksPerSecond"/> Tick）。
    /// </summary>
    [Serializable]
    public sealed class PlayConfig
    {
        public const int MaxDuration = 600;

        public int TicksPerSecond = 30;

        /// <summary>早送り（F）の倍率。</summary>
        public int FastMultiplier = 4;

        /// <summary>1 フレームで進める Tick の上限（処理落ちしたら超えた区間を飛ばす）。</summary>
        public int MaxTicksPerFrame = 32;

        /// <summary>試合の始めに手番の並びを見せる長さ（決定で飛ばせる）。</summary>
        public int OrderRevealTicks = 75;

        /// <summary>CPU が振るまでの間。</summary>
        public int CpuThinkTicks = 15;

        /// <summary>サイコロの目を見せる長さ。</summary>
        public int RollTicks = 18;

        /// <summary>1 マス進む長さ。</summary>
        public int StepTicks = 6;

        /// <summary>止まったマスを見せる長さ。</summary>
        public int LandTicks = 15;

        /// <summary>コインの増減・移動・入れ替え・休み・周回を見せる長さ。</summary>
        public int EffectTicks = 24;

        /// <summary>ラウンドの始めと試合の終わりを見せる長さ。</summary>
        public int RoundTicks = 30;

        /// <summary>CPU がわざと良くない方のサイコロを選ぶ割合（％）。</summary>
        public int CpuMistakePercent = 20;

        public PlayConfig Copy() => (PlayConfig)MemberwiseClone();

        /// <summary>範囲外なら理由付きの例外。</summary>
        public void Validate()
        {
            Require(TicksPerSecond, 1, 240, nameof(TicksPerSecond));
            Require(FastMultiplier, 1, 64, nameof(FastMultiplier));
            Require(MaxTicksPerFrame, 1, 1000, nameof(MaxTicksPerFrame));
            Require(OrderRevealTicks, 0, MaxDuration, nameof(OrderRevealTicks));
            Require(CpuThinkTicks, 0, MaxDuration, nameof(CpuThinkTicks));
            Require(RollTicks, 0, MaxDuration, nameof(RollTicks));
            Require(StepTicks, 0, MaxDuration, nameof(StepTicks));
            Require(LandTicks, 0, MaxDuration, nameof(LandTicks));
            Require(EffectTicks, 0, MaxDuration, nameof(EffectTicks));
            Require(RoundTicks, 0, MaxDuration, nameof(RoundTicks));
            Require(CpuMistakePercent, 0, 100, nameof(CpuMistakePercent));
        }

        private static void Require(int value, int min, int max, string name)
        {
            if (value < min || value > max) { throw new ArgumentException($"{name} は {min}〜{max}（{value}）。"); }
        }
    }
}
