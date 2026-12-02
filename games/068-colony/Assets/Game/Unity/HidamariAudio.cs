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
        private const int Rate = 22050;

        private readonly AudioSource _source;
        private readonly AudioClip[] _clips;
        private readonly float[] _gains;
        private readonly int[] _seen;
        private readonly int[] _counts;

        public HidamariAudio(AudioSource source)
        {
            _source = source ? source : throw new ArgumentNullException(nameof(source));
            _source.playOnAwake = false;
            _clips = new[]
            {
                Tone("Cursor", 660f, 660f, 0.02f),
                Arpeggio("Choose", new[] { 523f, 784f }, 0.05f),
                Tone("Reject", 196f, 146f, 0.08f),
                Arpeggio("Order", new[] { 392f, 523f }, 0.03f),
                Tone("Cancel", 330f, 165f, 0.07f),
                Arpeggio("Built", new[] { 523f, 659f, 784f }, 0.04f),
                Tone("Chopped", 220f, 180f, 0.05f),
                Arpeggio("Harvested", new[] { 784f, 988f }, 0.03f),
                Arpeggio("Cooked", new[] { 659f, 880f }, 0.03f),
                Arpeggio("Starving", new[] { 330f, 311f }, 0.08f),
                Arpeggio("Collapsed", new[] { 294f, 247f, 196f }, 0.10f),
                Arpeggio("Dawn", new[] { 523f, 659f, 784f }, 0.06f),
                Arpeggio("Win", new[] { 523f, 659f, 784f, 1047f }, 0.10f),
                Arpeggio("Lose", new[] { 392f, 330f, 262f }, 0.12f),
            };
            _gains = new[] { 0.5f, 0.8f, 0.7f, 0.5f, 0.6f, 0.5f, 0.25f, 0.35f, 0.35f, 0.7f, 0.9f, 0.6f, 0.9f, 0.9f };
            _seen = new int[_clips.Length];
            _counts = new int[_clips.Length];
        }

        private void Count(AudioCues c)
        {
            _counts[0] = c.Cursor;
            _counts[1] = c.Choose;
            _counts[2] = c.Reject;
            _counts[3] = c.Order;
            _counts[4] = c.Cancel;
            _counts[5] = c.Built;
            _counts[6] = c.Chopped;
            _counts[7] = c.Harvested;
            _counts[8] = c.Cooked;
            _counts[9] = c.Starving;
            _counts[10] = c.Collapsed;
            _counts[11] = c.Dawn;
            _counts[12] = c.Win;
            _counts[13] = c.Lose;
        }

        public void SyncBaseline(AudioCues cues)
        {
            if (cues == null) { throw new ArgumentNullException(nameof(cues)); }
            Count(cues);
            Array.Copy(_counts, _seen, _seen.Length);
        }

        public void PlayNew(AudioCues cues, float volume)
        {
            if (cues == null) { throw new ArgumentNullException(nameof(cues)); }
            Count(cues);
            var canPlay = !AudioPolicy.ShouldMute && volume > 0f;
            for (var i = 0; i < _seen.Length; i++)
            {
                if (_counts[i] <= _seen[i]) { continue; }
                _seen[i] = _counts[i];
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

        private static AudioClip Tone(string name, float startHz, float endHz, float seconds)
        {
            var samples = Mathf.Max(64, Mathf.RoundToInt(seconds * Rate));
            var buffer = new float[samples];
            var phase = 0f;
            for (var i = 0; i < samples; i++)
            {
                var t = i / (float)samples;
                phase += Mathf.Lerp(startHz, endHz, t) / Rate;
                buffer[i] = (phase % 1f < 0.5f ? 1f : -1f) * (1f - t);
            }

            var clip = AudioClip.Create("Hidamari_" + name, samples, 1, Rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }

        private static AudioClip Arpeggio(string name, float[] notes, float step)
        {
            var n = Mathf.Max(64, Mathf.RoundToInt(step * Rate));
            var buffer = new float[n * notes.Length];
            var phase = 0f;
            for (var k = 0; k < notes.Length; k++)
            {
                for (var i = 0; i < n; i++)
                {
                    phase += notes[k] / Rate;
                    buffer[(k * n) + i] = (phase % 1f < 0.5f ? 0.9f : -0.9f) * (1f - (0.5f * i / n));
                }
            }

            var clip = AudioClip.Create("Hidamari_" + name, buffer.Length, 1, Rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }
    }
}
