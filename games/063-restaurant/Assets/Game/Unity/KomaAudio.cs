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
    public sealed class KomaAudio : IDisposable
    {
        private const int Rate = 22050;

        private readonly AudioSource _source;
        private readonly AudioClip[] _clips;
        private readonly float[] _gains;
        private readonly int[] _seen;

        public KomaAudio(AudioSource source)
        {
            _source = source ? source : throw new ArgumentNullException(nameof(source));
            _source.playOnAwake = false;
            _clips = new[]
            {
                Tone("Cursor", 660f, 660f, 0.02f),
                Arpeggio("Choose", new[] { 523f, 784f }, 0.05f),
                Tone("Reject", 196f, 146f, 0.08f),
                Arpeggio("Reserve", new[] { 784f, 988f }, 0.035f),
                Tone("Cancel", 520f, 330f, 0.05f),
                Tone("Pick", 600f, 760f, 0.03f),
                Arpeggio("Arrive", new[] { 1319f, 1047f }, 0.06f),
                Arpeggio("Seat", new[] { 659f, 784f }, 0.04f),
                Tone("Order", 880f, 990f, 0.04f),
                Arpeggio("Cooked", new[] { 1175f, 1568f }, 0.05f),
                Arpeggio("Serve", new[] { 784f, 1047f, 1319f }, 0.04f),
                Arpeggio("Pay", new[] { 1568f, 2093f, 2637f }, 0.04f),
                Arpeggio("Angry", new[] { 330f, 247f, 196f }, 0.08f),
                Arpeggio("Close", new[] { 1047f, 784f, 1047f }, 0.08f),
                Arpeggio("Success", new[] { 523f, 659f, 784f, 1047f }, 0.1f),
                Arpeggio("Failure", new[] { 392f, 330f, 262f }, 0.12f),
            };
            _gains = new[] { 0.5f, 0.8f, 0.7f, 0.6f, 0.5f, 0.5f, 0.6f, 0.6f, 0.5f, 0.7f, 0.8f, 0.9f, 0.8f, 0.9f, 1f, 0.9f };
            _seen = new int[_clips.Length];
        }

        private static int[] Counts(AudioCues c) => new[]
        {
            c.Cursor, c.Choose, c.Reject, c.Reserve, c.Cancel, c.Pick, c.Arrive, c.Seat, c.Order, c.Cooked,
            c.Serve, c.Pay, c.Angry, c.Close, c.Success, c.Failure,
        };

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

            var clip = AudioClip.Create("Koma_" + name, samples, 1, Rate, stream: false);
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

            var clip = AudioClip.Create("Koma_" + name, buffer.Length, 1, Rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }
    }
}
