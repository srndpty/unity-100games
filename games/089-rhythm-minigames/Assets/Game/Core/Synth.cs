using System;

namespace Game.Core
{
    /// <summary>
    /// 譜面から伴奏と合図の音を合成する（48 kHz・モノラル）。音と判定が同じ時刻表（<see cref="TempoMap"/>）から作られる。
    /// 休止の小節では伴奏と合図を鳴らさない。押した音は、押した時に Unity の効果音が出すか、
    /// <c>hits</c> を指定して対象の時刻に打鍵音を曲へ書き込む（出力の遅れが大きい環境でも曲とそろう）。
    /// 浮動小数点で合成するので、値は判定やハッシュに使わない。
    /// </summary>
    public static class Synth
    {
        /// <summary>各音の振幅。重なっても 1 を超えないように和を 1 未満に抑える。</summary>
        public const float ClickAmplitude = 0.25f;

        public const float BassAmplitude = 0.2f;
        public const float CueAmplitude = 0.4f;

        /// <summary>譜面どおりの打鍵音（押したかに依らず対象の時刻に鳴る）。</summary>
        public const float HitAmplitude = 0.14f;

        private const int ClickMs = 30;
        private const int BassMs = 180;
        private const int CueMs = 70;
        private const int HitMs = 40;

        public static float[] Render(Chart chart, bool hits = false)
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

            if (hits)
            {
                foreach (var target in chart.Targets) { Tone(pcm, target.Sample, HitPitch(target.Kind), HitMs, HitAmplitude); }
            }

            return pcm;
        }

        /// <summary>打鍵音の高さ（Hz）。離すは低く、左右・向きは合図と同じ並びで少し高い。</summary>
        public static int HitPitch(TargetKind kind) => kind switch
        {
            TargetKind.Release => 330,
            TargetKind.Left => 494,
            TargetKind.Right => 988,
            TargetKind.Up => 1175,
            TargetKind.Down => 784,
            TargetKind.PoseLeft => 880,
            TargetKind.PoseRight => 1047,
            _ => 1319,
        };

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
