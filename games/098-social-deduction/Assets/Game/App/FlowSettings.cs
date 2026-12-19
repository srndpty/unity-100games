using System;

namespace Game.App
{
    /// <summary>画面遷移と入力の数値。</summary>
    public sealed class FlowSettings
    {
        public int TickRate { get; set; } = 60;
        public int AiCrewTaskIntervalTicks { get; set; } = 180;
        public int MaxTicksPerFrame { get; set; } = 8;
        public int RepeatDelayTicks { get; set; } = 14;
        public int RepeatIntervalTicks { get; set; } = 7;
        public int LapTicks { get; set; } = 240;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public void Validate()
        {
            // Core の歩く速さ（1 Tick に速さ / 60）は 60Hz を前提にしているので、他の値は受け付けない。
            if (TickRate != 60)
            {
                throw new ArgumentOutOfRangeException(nameof(TickRate));
            }

            if (AiCrewTaskIntervalTicks is < 30 or > 600)
            {
                throw new ArgumentOutOfRangeException(nameof(AiCrewTaskIntervalTicks));
            }

            if (LapTicks is < 60 or > 1800)
            {
                throw new ArgumentOutOfRangeException(nameof(LapTicks));
            }

            if (MaxTicksPerFrame is < 1 or > 60)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxTicksPerFrame));
            }

            if (RepeatDelayTicks < 1 || RepeatIntervalTicks < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(RepeatDelayTicks));
            }
        }
    }
}
