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
    public sealed class RtsAudio : IDisposable
    {
        private readonly AudioSource _source;
        private readonly AudioClip[] _clips;
        private readonly float[] _gains;
        private readonly int[] _seen;

        public RtsAudio(AudioSource source)
        {
            _source = source ? source : throw new ArgumentNullException(nameof(source));
            _source.playOnAwake = false;
            _clips = new[]
            {
                Tone("Select", 700f, 760f, 0.03f),
                Arpeggio("Order", new[] { 587f, 784f }, 0.03f),
                Tone("Reject", 196f, 146f, 0.08f),
                Noise("Attack", 0.06f, 3),
                Arpeggio("Kill", new[] { 392f, 262f }, 0.05f),
                Noise("Destroyed", 0.35f, 2),
                Arpeggio("Place", new[] { 392f, 523f }, 0.05f),
                Arpeggio("Built", new[] { 523f, 659f, 784f }, 0.06f),
                Arpeggio("Trained", new[] { 659f, 880f }, 0.05f),
                Arpeggio("Alert", new[] { 880f, 659f, 880f, 659f }, 0.07f),
                Tone("Cursor", 660f, 660f, 0.02f),
                Arpeggio("Choose", new[] { 523f, 784f }, 0.05f),
                Arpeggio("End", new[] { 523f, 659f, 784f, 1047f }, 0.09f),
            };
            _gains = new[] { 0.4f, 0.5f, 0.8f, 0.35f, 0.6f, 1f, 0.7f, 0.8f, 0.7f, 0.9f, 0.4f, 0.8f, 1f };
            _next = new float[_clips.Length];
            _seen = new int[_clips.Length];
        }

        /// <summary>同じ音を続けて鳴らさない間隔（秒）。戦闘の攻撃は Tick ごとに何十回も起きる。</summary>
        public const float Gap = 0.09f;

        private readonly float[] _next;
        private readonly int[] _counts = new int[13];

        private void Count(AudioCues c)
        {
            _counts[0] = c.Select;
            _counts[1] = c.Order;
            _counts[2] = c.Reject;
            _counts[3] = c.Attack;
            _counts[4] = c.Kill;
            _counts[5] = c.Destroyed;
            _counts[6] = c.Place;
            _counts[7] = c.Built;
            _counts[8] = c.Trained;
            _counts[9] = c.Alert;
            _counts[10] = c.Cursor;
            _counts[11] = c.Choose;
            _counts[12] = c.End;
        }

        public void SyncBaseline(AudioCues cues)
        {
            Count(cues);
            Array.Copy(_counts, _seen, _seen.Length);
        }

        public void PlayNew(AudioCues cues, float volume)
        {
            Count(cues);
            var canPlay = !AudioPolicy.ShouldMute && volume > 0f;
            var now = Time.unscaledTime;
            for (var i = 0; i < _seen.Length; i++)
            {
                if (_counts[i] <= _seen[i]) { continue; }
                _seen[i] = _counts[i];
                if (!canPlay || now < _next[i]) { continue; }
                _next[i] = now + Gap;
                _source.PlayOneShot(_clips[i], Mathf.Clamp01(volume * _gains[i]));
            }
        }

        public void Dispose()
        {
            foreach (var c in _clips)
            {
                if (c != null) { UnityEngine.Object.Destroy(c); }
            }
        }

        private static AudioClip Noise(string name, float seconds, int lowness)
        {
            const int rate = 22050;
            var n = Mathf.Max(64, Mathf.RoundToInt(seconds * rate));
            var buffer = new float[n];
            uint state = 0x13579BDu;
            var held = 0f;
            for (var i = 0; i < n; i++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                if (i % lowness == 0) { held = ((state & 0xFFFF) / 32768f) - 1f; }
                var t = i / (float)n;
                var body = Mathf.Sin(2f * Mathf.PI * 60f * i / rate);
                buffer[i] = ((0.7f * held) + (0.3f * body)) * Mathf.Pow(1f - t, 3f);
            }

            var clip = AudioClip.Create("Rts_" + name, n, 1, rate, stream: false);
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

            var clip = AudioClip.Create("Rts_" + name, samples, 1, rate, stream: false);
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

            var clip = AudioClip.Create("Rts_" + name, buffer.Length, 1, rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }
    }
}
