using System;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の流れの設定。</summary>
    public sealed class FlowSettings
    {
        public const double MaxLeadIn = 5;

        /// <summary>演奏を決めてから曲が始まるまでの秒数（音の予約のための余裕）。</summary>
        public double LeadInSeconds { get; set; } = 1;

        /// <summary>ずれ測定で鳴らすクリック（押す回数）の数。16〜32 の 4 の倍数。</summary>
        public int MeasureClicks { get; set; } = 24;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public FlowSettings Validated()
        {
            if (!double.IsFinite(LeadInSeconds) || LeadInSeconds < 0.1 || LeadInSeconds > MaxLeadIn)
            {
                throw new ArgumentOutOfRangeException(nameof(LeadInSeconds), $"曲が始まるまでの秒数は 0.1〜{MaxLeadIn} です（{LeadInSeconds}）。");
            }

            if (!Calibration.ValidClicks(MeasureClicks))
            {
                throw new ArgumentOutOfRangeException(nameof(MeasureClicks), $"ずれ測定のクリックの数は {Calibration.MinClicks}〜{Calibration.MaxClicks} の 4 の倍数です（{MeasureClicks}）。");
            }

            return this;
        }
    }
}
