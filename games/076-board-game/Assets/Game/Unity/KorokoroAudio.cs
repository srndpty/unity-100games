#nullable enable
using System;
using Game.App;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// Flow の出来事（<see cref="FlowEvents"/>）から短い効果音を鳴らす。1 フレームに同じ種類は 1 回。音は小さく、バッチ実行・撮影中は鳴らさない。
    /// 実行時に作った <see cref="AudioClip"/> は <see cref="Dispose"/> で破棄する。
    /// </summary>
    public sealed class KorokoroAudio : IDisposable
    {
        private const int Rate = 22050;

        private static readonly FlowEvents[] _kinds =
        {
            FlowEvents.DieChanged, FlowEvents.Rolled, FlowEvents.Stepped, FlowEvents.CoinsUp, FlowEvents.CoinsDown,
            FlowEvents.Moved, FlowEvents.Rest, FlowEvents.Lap, FlowEvents.Round, FlowEvents.Won, FlowEvents.Lost,
        };

        private static readonly float[] _gains = { 0.4f, 0.6f, 0.3f, 0.6f, 0.6f, 0.5f, 0.5f, 0.7f, 0.5f, 0.9f, 0.9f };

        private readonly AudioSource _source;
        private readonly AudioClip[] _clips;

        public KorokoroAudio(AudioSource source)
        {
            _source = source ? source : throw new ArgumentNullException(nameof(source));
            _source.playOnAwake = false;
            _clips = new[]
            {
                Tone("Die", 660f, 660f, 0.02f),
                Arpeggio("Rolled", new[] { 392f, 523f, 392f, 659f }, 0.025f),
                Tone("Step", 988f, 988f, 0.015f),
                Arpeggio("CoinsUp", new[] { 988f, 1318f }, 0.04f),
                Arpeggio("CoinsDown", new[] { 330f, 262f }, 0.05f),
                Tone("Moved", 440f, 880f, 0.08f),
                Arpeggio("Rest", new[] { 294f, 294f }, 0.06f),
                Arpeggio("Lap", new[] { 523f, 659f, 784f }, 0.05f),
                Tone("Round", 784f, 784f, 0.04f),
                Arpeggio("Won", new[] { 523f, 659f, 784f, 1046f }, 0.08f),
                Arpeggio("Lost", new[] { 392f, 330f, 262f }, 0.12f),
            };
        }

        public void Play(FlowEvents events, float volume)
        {
            if (events == FlowEvents.None || AudioPolicy.ShouldMute || volume <= 0f) { return; }
            for (var i = 0; i < _kinds.Length; i++)
            {
                if ((events & _kinds[i]) != 0) { _source.PlayOneShot(_clips[i], Mathf.Clamp01(volume * _gains[i])); }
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

            var clip = AudioClip.Create("Korokoro_" + name, samples, 1, Rate, stream: false);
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

            var clip = AudioClip.Create("Korokoro_" + name, buffer.Length, 1, Rate, stream: false);
            clip.SetData(buffer, 0);
            return clip;
        }
    }
}
