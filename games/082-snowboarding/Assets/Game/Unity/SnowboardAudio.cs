#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 手続き生成 AudioClip による効果音再生。
    /// バッチ実行・証跡撮影時は <see cref="AudioPolicy.ShouldMute"/> で消音し、破棄時は全クリップを解放する。
    /// </summary>
    public sealed class SnowboardAudio : MonoBehaviour
    {
        private AudioSource? _source;
        private AudioClip? _jumpClip;
        private AudioClip? _trickClip;
        private AudioClip? _landClip;
        private AudioClip? _crashClip;
        private AudioClip? _gateClip;
        private AudioClip? _finishClip;
        private float _volume = 0.35f;

        public void Initialize(float masterVolume)
        {
            _volume = Mathf.Clamp01(masterVolume);
            if (_source == null)
            {
                _source = gameObject.GetComponent<AudioSource>();
                if (_source == null)
                {
                    _source = gameObject.AddComponent<AudioSource>();
                }

                _source.playOnAwake = false;
                _source.spatialBlend = 0f;
            }

            if (_jumpClip == null)
            {
                _jumpClip = CreateSweepClip("Jump", 0.14f, 220f, 520f, 0.05f);
                _trickClip = CreateChimeClip("Trick", 0.18f, 660f, 880f, 0.055f);
                _landClip = CreateNoiseBurstClip("Land", 0.10f, 0.045f);
                _crashClip = CreateNoiseBurstClip("Crash", 0.28f, 0.07f);
                _gateClip = CreateChimeClip("Gate", 0.14f, 523f, 784f, 0.045f);
                _finishClip = CreateChimeClip("Finish", 0.42f, 523f, 1046f, 0.06f);
            }
        }

        public void PlayEvents(IReadOnlyList<RunEvent> events)
        {
            if (AudioPolicy.ShouldMute || _source == null || _volume <= 0.001f)
            {
                return;
            }

            for (var i = 0; i < events.Count; i++)
            {
                var clip = events[i].Kind switch
                {
                    RunEventKind.Jumped => _jumpClip,
                    RunEventKind.KickerLaunch => _jumpClip,
                    RunEventKind.TrickPerformed => _trickClip,
                    RunEventKind.LandedClean => _landClip,
                    RunEventKind.LandedCrash => _crashClip,
                    RunEventKind.ObstacleCrash => _crashClip,
                    RunEventKind.GatePassed => _gateClip,
                    RunEventKind.RunCompleted => _finishClip,
                    _ => null,
                };

                if (clip != null)
                {
                    _source.PlayOneShot(clip, _volume);
                }
            }
        }

        private void OnDestroy()
        {
            DestroyClip(ref _jumpClip);
            DestroyClip(ref _trickClip);
            DestroyClip(ref _landClip);
            DestroyClip(ref _crashClip);
            DestroyClip(ref _gateClip);
            DestroyClip(ref _finishClip);
        }

        private static void DestroyClip(ref AudioClip? clip)
        {
            if (clip != null)
            {
                Destroy(clip);
                clip = null;
            }
        }

        private static AudioClip CreateSweepClip(string name, float duration, float f0, float f1, float amp)
        {
            const int sampleRate = 22050;
            var count = Mathf.Max(1, Mathf.RoundToInt(sampleRate * duration));
            var samples = new float[count];
            var phase = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var freq = Mathf.Lerp(f0, f1, t);
                phase += (2f * Mathf.PI * freq) / sampleRate;
                var env = 1f - t;
                samples[i] = Mathf.Sin(phase) * amp * env;
            }

            var clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip CreateChimeClip(string name, float duration, float f0, float f1, float amp)
        {
            const int sampleRate = 22050;
            var count = Mathf.Max(1, Mathf.RoundToInt(sampleRate * duration));
            var samples = new float[count];
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var sec = (float)i / sampleRate;
                var env = (1f - t) * (1f - t);
                var wave = (Mathf.Sin(2f * Mathf.PI * f0 * sec) + Mathf.Sin(2f * Mathf.PI * f1 * sec)) * 0.5f;
                samples[i] = wave * amp * env;
            }

            var clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip CreateNoiseBurstClip(string name, float duration, float amp)
        {
            const int sampleRate = 22050;
            var count = Mathf.Max(1, Mathf.RoundToInt(sampleRate * duration));
            var samples = new float[count];
            uint state = 0x5EED82u;
            var lowpass = 0f;
            for (var i = 0; i < count; i++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                var white = ((state & 0xFFFF) / 32768f) - 1f;
                lowpass = (lowpass * 0.72f) + (white * 0.28f);
                var t = (float)i / count;
                samples[i] = lowpass * amp * (1f - t);
            }

            var clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
