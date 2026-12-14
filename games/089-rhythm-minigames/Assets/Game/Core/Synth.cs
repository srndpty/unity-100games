using System;

namespace Game.Core
{
    /// <summary>
    /// 譜面から伴奏と合図の音を合成する（48 kHz・モノラル）。音と判定が同じ時刻表（<see cref="TempoMap"/>）から作られる。
    /// 休止の小節では伴奏と合図を鳴らさない。押した音は Unity の効果音が出す。
    /// 浮動小数点で合成するので、値は判定やハッシュに使わない。
    /// </summary>
    public static class Synth
    {
        /// <summary>各音の振幅。重なっても 1 を超えないように和を 1 未満に抑える。</summary>
        public const float ClickAmplitude = 0.25f;

        public const float BassAmplitude = 0.2f;
        public const float CueAmplitude = 0.4f;

        private const int ClickMs = 30;
        private const int BassMs = 180;
        private const int CueMs = 70;

        public static float[] Render(Chart chart)
        {
            if (chart.Length > int.MaxValue) { throw new ArgumentException("曲が長すぎます。", nameof(chart)); }

            var pcm = new float[chart.Length];
            foreach (var e in chart.Events)
            {
                var bar = (int)(e.Step / Clock.StepsPerBar);
                if (chart.IsRest(bar)) { continue; }

                switch (e.Kind)
                {
                    case TimelineKind.Beat:
                        var head = e.Step % Clock.StepsPerBar == 0;
                        Tone(pcm, e.Sample, head ? 1568 : 1046, ClickMs, ClickAmplitude);
                        if (e.Step % (Clock.StepsPerBar / 2) == 0) { Tone(pcm, e.Sample, head ? 110 : 147, BassMs, BassAmplitude); }
                        break;
                    case TimelineKind.Cue:
                        Tone(pcm, e.Sample, CuePitch(chart.Kind, e.CueKind), CueMs, CueAmplitude);
                        break;
                    default:
                        break;
                }
            }

            return pcm;
        }

        /// <summary>合図の音の高さ（Hz）。side は低い＝左・高い＝右、pose は向きごとに 4 つの高さ。</summary>
        public static int CuePitch(GameKind game, TargetKind cue) => (game, cue) switch
        {
            (GameKind.Side, TargetKind.Left) => 392,
            (GameKind.Side, _) => 784,
            (GameKind.Pose, TargetKind.Up) => 880,
            (GameKind.Pose, TargetKind.Down) => 523,
            (GameKind.Pose, TargetKind.PoseLeft) => 659,
            (GameKind.Pose, _) => 740,
            (GameKind.Hold, _) => 587,
            _ => 698,
        };

        private static void Tone(float[] pcm, long start, int hertz, int ms, float amplitude)
        {
            var length = (int)Math.Min(Clock.Ms(ms), pcm.Length - start);
            for (var i = 0; i < length; i++)
            {
                var t = (double)i / Clock.SampleRate;
                var envelope = 1.0 - ((double)i / length);
                pcm[start + i] += (float)(Math.Sin(2 * Math.PI * hertz * t) * envelope * envelope * amplitude);
            }
        }
    }
}
