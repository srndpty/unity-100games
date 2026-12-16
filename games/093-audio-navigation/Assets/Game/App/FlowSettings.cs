using System;

namespace Game.App
{
    /// <summary>画面遷移と入力の数値。</summary>
    public sealed class FlowSettings
    {
        public int TickRate { get; set; } = 60;
        public int MaxTicksPerFrame { get; set; } = 8;
        public int RepeatDelayTicks { get; set; } = 14;
        public int RepeatIntervalTicks { get; set; } = 7;
        public int StageClearDelayTicks { get; set; } = 60;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public void Validate()
        {
            if (TickRate is < 1 or > 240)
            {
                throw new ArgumentOutOfRangeException(nameof(TickRate));
            }

            if (MaxTicksPerFrame is < 1 or > 60)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxTicksPerFrame));
            }

            if (RepeatDelayTicks < 1 || RepeatIntervalTicks < 1 || StageClearDelayTicks < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(RepeatDelayTicks));
            }
        }
    }
}
