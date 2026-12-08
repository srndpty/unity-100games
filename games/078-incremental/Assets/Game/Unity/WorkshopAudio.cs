#nullable enable
using System;
using Game.App;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>矩形波の控えめな効果音。AudioPolicy.ShouldMute のときは消音し、破棄時に AudioClip を解放する。</summary>
    public sealed class WorkshopAudio : IDisposable
    {
        private readonly AudioSource _source;
        private readonly AudioClip _clickClip;
        private readonly AudioClip _buyClip;
        private readonly AudioClip _refuseClip;
        private readonly AudioClip _saveClip;
        private readonly AudioClip _goalClip;

        public WorkshopAudio(AudioSource source)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _source.playOnAwake = false;
            _clickClip = CreateTone("Click", 520f, 0.045f, 0.05f);
            _buyClip = CreateChord("Buy", 660f, 880f, 0.11f, 0.05f);
            _refuseClip = CreateTone("Refuse", 180f, 0.09f, 0.05f);
            _saveClip = CreateChord("Save", 587f, 784f, 0.09f, 0.04f);
            _goalClip = CreateChord("Goal", 523.25f, 1046.5f, 0.35f, 0.06f);
        }

        public void Play(FlowEventKind kind, float volume)
        {
            if (AudioPolicy.ShouldMute || volume <= 0f || kind == FlowEventKind.None) { return; }
            var clip = kind switch
            {
                FlowEventKind.Clicked => _clickClip,
                FlowEventKind.Purchased => _buyClip,
                FlowEventKind.Refused => _refuseClip,
                FlowEventKind.Saved => _saveClip,
                FlowEventKind.GoalReached => _goalClip,
                _ => null,
            };

            if (clip != null)
            {
                _source.PlayOneShot(clip, Mathf.Clamp01(volume));
            }
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(_clickClip);
            UnityEngine.Object.Destroy(_buyClip);
            UnityEngine.Object.Destroy(_refuseClip);
            UnityEngine.Object.Destroy(_saveClip);
            UnityEngine.Object.Destroy(_goalClip);
        }

        private static AudioClip CreateTone(string name, float freq, float duration, float amplitude)
        {
            const int sampleRate = 22_050;
            var samples = Math.Max(1, (int)(sampleRate * duration));
            var data = new float[samples];
            for (var i = 0; i < samples; i++)
            {
                var t = i / (float)sampleRate;
                var env = 1f - (i / (float)samples);
                var wave = Mathf.Sin(2f * Mathf.PI * freq * t) >= 0f ? 1f : -1f;
                data[i] = wave * amplitude * env;
            }

            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateChord(string name, float freqA, float freqB, float duration, float amplitude)
        {
            const int sampleRate = 22_050;
            var samples = Math.Max(1, (int)(sampleRate * duration));
            var half = samples / 2;
            var data = new float[samples];
            for (var i = 0; i < samples; i++)
            {
                var t = i / (float)sampleRate;
                var freq = i < half ? freqA : freqB;
                var env = 1f - (i / (float)samples);
                var wave = Mathf.Sin(2f * Mathf.PI * freq * t) >= 0f ? 1f : -1f;
                data[i] = wave * amplitude * env;
            }

            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
