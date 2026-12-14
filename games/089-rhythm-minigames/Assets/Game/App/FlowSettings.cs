using System;

namespace Game.App
{
    /// <summary>画面の流れの設定。</summary>
    public sealed class FlowSettings
    {
        public const double MaxLeadIn = 5;

        /// <summary>演奏を決めてから曲が始まるまでの秒数（音の予約のための余裕）。</summary>
        public double LeadInSeconds { get; set; } = 1;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public FlowSettings Validated()
        {
            if (!double.IsFinite(LeadInSeconds) || LeadInSeconds < 0.1 || LeadInSeconds > MaxLeadIn)
            {
                throw new ArgumentOutOfRangeException(nameof(LeadInSeconds), $"曲が始まるまでの秒数は 0.1〜{MaxLeadIn} です（{LeadInSeconds}）。");
            }

            return this;
        }
    }
}
