#nullable enable
using System;
using Game.App;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity
{
    /// <summary>控えめな矩形波効果音を生成・再生する。所有する AudioClip は Dispose で破棄する。</summary>
    public sealed class CircuitAudio : IDisposable
    {
        private readonly AudioSource _source;
        private readonly AudioClip _click;
        private readonly AudioClip _step;
        private readonly AudioClip _output;
        private readonly AudioClip _pass;
        private readonly AudioClip _fail;
        private readonly AudioClip _error;
        private float _volume;
        private bool _disposed;

        public CircuitAudio(GameObject host, float volume)
        {
            _source = host.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            _volume = Mathf.Clamp01(volume);

            _click = MakeTone("Click", 520f, 0.045f, 0.045f);
            _step = MakeTone("Step", 420f, 0.035f, 0.035f);
            _output = MakeTone("Output", 680f, 0.06f, 0.045f);
            _pass = MakeChord("Pass", new[] { 523.25f, 659.25f, 783.99f }, 0.22f, 0.05f);
            _fail = MakeTone("Fail", 190f, 0.18f, 0.05f);
            _error = MakeTone("Error", 240f, 0.09f, 0.045f);
        }

        public void SetVolume(float volume) => _volume = Mathf.Clamp01(volume);

        public void Play(SoundCue cue)
        {
            if (_disposed || cue == SoundCue.None || AudioPolicy.ShouldMute || _volume <= 0f)
            {
                return;
            }

            AudioClip? clip = cue switch
            {
                SoundCue.Click => _click,
                SoundCue.Step => _step,
                SoundCue.Output => _output,
                SoundCue.Pass => _pass,
                SoundCue.Fail => _fail,
                SoundCue.Error => _error,
                _ => null,
            };

            if (clip != null)
            {
                _source.PlayOneShot(clip, _volume);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DestroyClip(_click);
            DestroyClip(_step);
            DestroyClip(_output);
            DestroyClip(_pass);
            DestroyClip(_fail);
            DestroyClip(_error);
        }

        private static void DestroyClip(AudioClip clip)
        {
            if (clip != null)
            {
                Object.Destroy(clip);
            }
        }

        private static AudioClip MakeTone(string name, float freq, float duration, float amp)
        {
            const int sampleRate = 22050;
            var count = Mathf.Max(1, Mathf.RoundToInt(sampleRate * duration));
            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                var t = i / (float)sampleRate;
                var env = 1f - (i / (float)count);
                var wave = Mathf.Sin(2f * Mathf.PI * freq * t) >= 0f ? 1f : -1f;
                samples[i] = wave * amp * env;
            }

            var clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip MakeChord(string name, float[] freqs, float duration, float amp)
        {
            const int sampleRate = 22050;
            var count = Mathf.Max(1, Mathf.RoundToInt(sampleRate * duration));
            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                var t = i / (float)sampleRate;
                var env = 1f - (i / (float)count);
                var sum = 0f;
                for (int f = 0; f < freqs.Length; f++)
                {
                    sum += Mathf.Sin(2f * Mathf.PI * freqs[f] * t) >= 0f ? 1f : -1f;
                }

                samples[i] = (sum / freqs.Length) * amp * env;
            }

            var clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
