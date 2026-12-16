using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>合成音。素材を使わず、鐘・水・風・反響・衝突を波形から作る。</summary>
    internal static class SynthAudio
    {
        private const int Rate = 48000;

        public static AudioClip Bell()
        {
            var samples = new float[Rate * 2];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)Rate;
                var envelope = Mathf.Exp(-t * 1.6f);
                samples[i] = envelope * 0.5f *
                    (Mathf.Sin(2 * Mathf.PI * 660 * t) +
                     (0.6f * Mathf.Sin(2 * Mathf.PI * 990 * t)) +
                     (0.3f * Mathf.Sin(2 * Mathf.PI * 1320 * t)));
            }

            return Make("Bell", samples);
        }

        public static AudioClip Water()
        {
            var samples = Noise(Rate * 2, 12345);
            var low = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                low += (samples[i] - low) * 0.08f;
                var swell = 0.7f + (0.3f * Mathf.Sin(2 * Mathf.PI * 0.5f * i / Rate));
                samples[i] = low * swell * 0.4f;
            }

            return Make("Water", samples);
        }

        public static AudioClip Wind()
        {
            var samples = Noise(Rate * 2, 67890);
            var low = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                low += (samples[i] - low) * 0.015f;
                var swell = 0.6f + (0.4f * Mathf.Sin(2 * Mathf.PI * 0.23f * i / Rate));
                samples[i] = low * swell * 0.6f;
            }

            return Make("Wind", samples);
        }

        public static AudioClip Ping()
        {
            var samples = new float[Rate * Acoustics.PingSoundMs / 1000];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)Rate;
                samples[i] = Mathf.Exp(-t * 18f) * 0.6f * Mathf.Sin(2 * Mathf.PI * 1560 * t);
            }

            return Make("Ping", samples);
        }

        public static AudioClip Thud()
        {
            var samples = new float[Rate / 5];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)Rate;
                samples[i] = Mathf.Exp(-t * 22f) * 0.7f * Mathf.Sin(2 * Mathf.PI * 90 * t);
            }

            return Make("Thud", samples);
        }

        /// <summary>
        /// 足音。立ち上がりを約 25ms の山なりにし、高い成分を 2 段の平滑で削って柔らかくする
        /// （最大音量から始めると「ザッ」と硬く聞こえる）。
        /// </summary>
        public static AudioClip Step()
        {
            var samples = Noise(Rate / 6, 24680);
            const float attack = Rate * 0.025f;
            var low = 0f;
            var lower = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                low += (samples[i] - low) * 0.1f;
                lower += (low - lower) * 0.1f;
                var rise = i < attack ? 0.5f - (0.5f * Mathf.Cos(Mathf.PI * i / attack)) : 1f;
                var fall = Mathf.Exp(-Mathf.Max(0, i - attack) / Rate * 22f);
                samples[i] = lower * rise * fall * 0.25f;
            }

            return Make("Step", samples);
        }

        /// <summary>メニュー・クリアの短い音。高さごとに別の音にする（再生中にピッチを変えない）。</summary>
        public static AudioClip Tone(string name, float hertz)
        {
            var samples = new float[4800];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = Mathf.Sin(i * 2 * Mathf.PI * hertz / Rate) * (1f - (i / (float)samples.Length));
            }

            return Make(name, samples);
        }

        /// <summary>
        /// 平均 0 の一様ノイズ（−1〜1）。以前は −1〜0 で、平滑化の後に大きな直流成分が残っていた。
        /// 揺らぎの幅が 2 倍になったので、使う側の倍率を半分にして聞こえる大きさを保っている。
        /// </summary>
        private static float[] Noise(int length, int seed)
        {
            var samples = new float[length];
            var state = (uint)seed;
            for (var i = 0; i < length; i++)
            {
                state = (state * 1664525u) + 1013904223u;
                // 上位 24 ビット（0〜16777215）を −1〜1 に写す（平均 0。直流成分を残さない）。
                samples[i] = ((state >> 8) / 8388608f) - 1f;
            }

            return samples;
        }

        private static AudioClip Make(string name, float[] samples)
        {
            var clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
