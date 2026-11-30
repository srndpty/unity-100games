#nullable enable
using System;
using Game.App;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <see cref="AudioCues"/> の累計の差から短い効果音を鳴らす（039）。音は小さく、バッチ実行・撮影中は鳴らさない。
    /// 実行時に作った <see cref="AudioClip"/> は <see cref="Dispose"/> で破棄する。
    /// </summary>
    public sealed class HidamariAudio : IDisposable
    {
        private readonly AudioSource _source;
        private readonly AudioClip[] _clips;
        private readonly float[] _gains;
        private readonly int[] _seen;

        public HidamariAudio(AudioSource source)
        {
            _source = source ? source : throw new ArgumentNullException(nameof(source));
            _source.playOnAwake = false;
            _clips = new[]
            {
                Noise("Till", 0.07f, 4),
                Noise("Water", 0.16f, 1),
                Tone("Plant", 520f, 700f, 0.05f),
                Arpeggio("Harvest", new[] { 659f, 880f }, 0.05f),
                Arpeggio("Ship", new[] { 392f, 523f }, 0.05f),
                Arpeggio("Buy", new[] { 784f, 1047f }, 0.04f),
                Tone("Reject", 196f, 146f, 0.08f),
                Tone("Cursor", 660f, 660f, 0.02f),
                Arpeggio("Choose", new[] { 523f, 784f }, 0.05f),
                Arpeggio("Sleep", new[] { 523f, 392f, 330f, 262f }, 0.09f),
                Arpeggio("Coins", new[] { 988f, 1319f, 988f, 1319f }, 0.04f),
                Arpeggio("Success", new[] { 523f, 659f, 784f, 1047f }, 0.1f),
                Arpeggio("Failure", new[] { 392f, 330f, 262f }, 0.12f),
            };
            _gains = new[] { 0.5f, 0.35f, 0.6f, 0.8f, 0.7f, 0.7f, 0.8f, 0.5f, 0.8f, 0.8f, 0.7f, 1f, 0.9f };
            _seen = new int[_clips.Length];
        }

        private static int[] Counts(AudioCues c) => new[] { c.Till, c.Water, c.Plant, c.Harvest, c.Ship, c.Buy, c.Reject, c.Cursor, c.Choose, c.Sleep, c.Coins, c.Success, c.Failure };

        /// <summary>今の数を「鳴らした」として覚える（Flow を作り直したとき）。</summary>
        public void SyncBaseline(AudioCues cues) => Array.Copy(Counts(cues), _seen, _seen.Length);

        public void PlayNew(AudioCues cues, float volume)
        {
            var counts = Counts(cues);
            var canPlay = !AudioPolicy.ShouldMute && volume > 0f;
            for (var i = 0; i < _seen.Length; i++)
            {
                if (counts[i] <= _seen[i]) { continue; }
                _seen[i] = counts[i];
                if (canPlay) { _source.PlayOneShot(_clips[i], Mathf.Clamp01(volume * _gains[i])); }
            }
        }

        public void Dispose()
        {
            foreach (var c in _clips)
            {
                if (c != null) { UnityEngine.Object.Destroy(c); }
            }
        }

        /// <summary>土や水の音：決まった種の乱数のノイズを、低い音と混ぜて減衰させる。</summary>
        private static AudioClip Noise(string name, float seconds, int lowness)
        {
            const int rate = 22050;
            var n = Mathf.Max(64, Mathf.RoundToInt(seconds * rate));
            var buffer = new float[n];
            uint state = 0x2468ACEu;
            var held = 0f;
            for (var i = 0; i < n; i++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                if (i % lowness == 0) { held = ((state & 0xFFFF) / 32768f) - 1f; }
                var t = i / (float)n;
                var body = Mathf.Sin(2f * Mathf.PI * 70f * i / rate);
                buffer[i] = ((0.7f * held) + (0.3f * body)) * Mathf.Pow(1f - t, 3f);
            }

            var clip = AudioClip.Create("Hidamari_" + name, n, 1, rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }

        private static AudioClip Tone(string name, float startHz, float endHz, float seconds)
        {
            const int rate = 22050;
            var samples = Mathf.Max(64, Mathf.RoundToInt(seconds * rate));
            var buffer = new float[samples];
            var phase = 0f;
            for (var i = 0; i < samples; i++)
            {
                var t = i / (float)samples;
                phase += Mathf.Lerp(startHz, endHz, t) / rate;
                buffer[i] = (phase % 1f < 0.5f ? 1f : -1f) * (1f - t);
            }

            var clip = AudioClip.Create("Hidamari_" + name, samples, 1, rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }

        private static AudioClip Arpeggio(string name, float[] notes, float step)
        {
            const int rate = 22050;
            var n = Mathf.Max(64, Mathf.RoundToInt(step * rate));
            var buffer = new float[n * notes.Length];
            var phase = 0f;
            for (var k = 0; k < notes.Length; k++)
            {
                for (var i = 0; i < n; i++)
                {
                    phase += notes[k] / rate;
                    buffer[(k * n) + i] = (phase % 1f < 0.5f ? 0.9f : -0.9f) * (1f - (0.5f * i / n));
                }
            }

            var clip = AudioClip.Create("Hidamari_" + name, buffer.Length, 1, rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }
    }
}
