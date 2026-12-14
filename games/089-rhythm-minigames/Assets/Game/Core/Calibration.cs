using System;

namespace Game.Core
{
    /// <summary>
    /// 音ずれ補正の範囲。正の値は音が遅れて聞こえる環境向けで、表示と判定の位置をその分だけ遅らせる（031 と同じ）。
    /// </summary>
    public static class Calibration
    {
        public const int MinOffsetMs = -200;
        public const int MaxOffsetMs = 300;
        public const int StepMs = 5;

        public static bool ValidOffset(int milliseconds) =>
            milliseconds is >= MinOffsetMs and <= MaxOffsetMs && milliseconds % StepMs == 0;

        public static int ClampOffset(int milliseconds) => Math.Clamp(milliseconds, MinOffsetMs, MaxOffsetMs);

        /// <summary>
        /// 測ったずれの中央値（サンプル、遅く押したら正）から次の補正値を求める。
        /// 遅れて押す人は音が遅れて聞こえているので、補正値を同じだけ増やす。5 ms に丸めて範囲に収める。
        /// </summary>
        public static int Suggest(int currentMs, long medianSamples)
        {
            if (!ValidOffset(currentMs)) { throw new ArgumentOutOfRangeException(nameof(currentMs)); }

            var unit = (long)StepMs * Clock.SamplesPerMs;
            var steps = (Math.Abs(medianSamples) + (unit / 2)) / unit * Math.Sign(medianSamples);
            var next = currentMs + Math.Clamp(steps * StepMs, -1000, 1000);
            return ClampOffset((int)next);
        }
    }
}
