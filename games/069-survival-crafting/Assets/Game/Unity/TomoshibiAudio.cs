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
    public sealed class TomoshibiAudio : IDisposable
    {
        private const int Rate = 22050;

        private readonly AudioSource _source;
        private readonly AudioClip[] _clips;
        private readonly float[] _gains;
        private readonly int[] _seen;
        private readonly int[] _counts;

        public TomoshibiAudio(AudioSource source)
        {
            _source = source ? source : throw new ArgumentNullException(nameof(source));
            _source.playOnAwake = false;
            _clips = new[]
            {
                Tone("Cursor", 660f, 660f, 0.02f),
                Arpeggio("Choose", new[] { 523f, 784f }, 0.05f),
                Tone("Reject", 196f, 146f, 0.08f),
                Tone("GatherStart", 330f, 392f, 0.03f),
                Arpeggio("Gathered", new[] { 784f, 988f }, 0.03f),
                Arpeggio("Crafted", new[] { 523f, 659f, 784f }, 0.04f),
                Arpeggio("FirePlaced", new[] { 392f, 523f, 659f }, 0.05f),
                Arpeggio("Ate", new[] { 659f, 880f }, 0.03f),
                Tone("Fed", 260f, 520f, 0.06f),
                Arpeggio("TorchLit", new[] { 440f, 660f }, 0.04f),
                Tone("FireOut", 300f, 120f, 0.12f),
                Tone("Hurt", 160f, 110f, 0.09f),
                Arpeggio("Dusk", new[] { 523f, 440f }, 0.08f),
                Arpeggio("Night", new[] { 392f, 330f, 262f }, 0.08f),
                Arpeggio("Dawn", new[] { 523f, 659f, 784f }, 0.06f),
                Arpeggio("Won", new[] { 523f, 659f, 784f, 1047f }, 0.10f),
                Arpeggio("Lost", new[] { 392f, 330f, 262f }, 0.12f),
            };
            _gains = new[] { 0.5f, 0.8f, 0.7f, 0.3f, 0.5f, 0.7f, 0.8f, 0.6f, 0.5f, 0.6f, 0.6f, 0.8f, 0.6f, 0.7f, 0.7f, 0.9f, 0.9f };
            _seen = new int[_clips.Length];
            _counts = new int[_clips.Length];
        }

        private void Count(AudioCues c)
        {
            _counts[0] = c.Cursor;
            _counts[1] = c.Choose;
            _counts[2] = c.Reject;
            _counts[3] = c.GatherStart;
            _counts[4] = c.Gathered;
            _counts[5] = c.Crafted;
            _counts[6] = c.FirePlaced;
            _counts[7] = c.Ate;
            _counts[8] = c.Fed;
            _counts[9] = c.TorchLit;
            _counts[10] = c.FireOut;
            _counts[11] = c.Hurt;
            _counts[12] = c.Dusk;
            _counts[13] = c.Night;
            _counts[14] = c.Dawn;
            _counts[15] = c.Won;
            _counts[16] = c.Lost;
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

            var clip = AudioClip.Create("Tomoshibi_" + name, samples, 1, Rate, stream: false);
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

            var clip = AudioClip.Create("Tomoshibi_" + name, buffer.Length, 1, Rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }
    }
}
