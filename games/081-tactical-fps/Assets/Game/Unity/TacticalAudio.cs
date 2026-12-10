#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 武器 3 種の射撃音・命中音・ヘッドショット音・リロード音などを手続き生成して再生する。
    /// <see cref="AudioPolicy.ShouldMute"/> が true のときは無音にし、生成した AudioClip は破棄時にすべて解放する。
    /// </summary>
    public sealed class TacticalAudio : MonoBehaviour
    {
        private const int SampleRate = 22050;

        private readonly List<AudioClip> _ownedClips = new();
        private AudioSource? _source;
        private AudioClip? _pistolClip;
        private AudioClip? _smgClip;
        private AudioClip? _rifleClip;
        private AudioClip? _hitClip;
        private AudioClip? _headshotClip;
        private AudioClip? _reloadClip;
        private AudioClip? _buyClip;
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

            if (_pistolClip == null)
            {
                _pistolClip = CreateNoiseBurst("SfxPistol", 0.08f, 340f, 0.16f);
                _smgClip = CreateNoiseBurst("SfxSmg", 0.06f, 520f, 0.14f);
                _rifleClip = CreateNoiseBurst("SfxRifle", 0.12f, 190f, 0.22f);
                _hitClip = CreateTone("SfxHit", 0.06f, 880f, 660f, 0.14f);
                _headshotClip = CreateTone("SfxHeadshot", 0.10f, 1480f, 1960f, 0.18f);
                _reloadClip = CreateTone("SfxReload", 0.14f, 420f, 620f, 0.10f);
                _buyClip = CreateTone("SfxBuy", 0.10f, 560f, 840f, 0.12f);
            }
        }

        public void PlayShot(WeaponId weapon, bool fromPlayer)
        {
            var clip = weapon switch
            {
                WeaponId.Pistol => _pistolClip,
                WeaponId.Smg => _smgClip,
                _ => _rifleClip,
            };

            Play(clip, fromPlayer ? 1f : 0.45f);
        }

        public void PlayHit(bool headshot) => Play(headshot ? _headshotClip : _hitClip, 1f);

        public void PlayReload() => Play(_reloadClip, 0.8f);

        public void PlayBuy() => Play(_buyClip, 0.8f);

        private void Play(AudioClip? clip, float scale)
        {
            if (AudioPolicy.ShouldMute || clip == null || _source == null || _volume <= 0f) { return; }
            _source.PlayOneShot(clip, _volume * scale);
        }

        private AudioClip CreateNoiseBurst(string clipName, float duration, float baseFreq, float amplitude)
        {
            var count = Mathf.Max(64, Mathf.RoundToInt(SampleRate * duration));
            var samples = new float[count];
            uint rng = 2463534242u;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var env = Mathf.Pow(1f - t, 2.2f);
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                var noise = ((rng & 0xFFFF) / 32768f) - 1f;
                var tone = Mathf.Sin(2f * Mathf.PI * baseFreq * (i / (float)SampleRate));
                samples[i] = ((noise * 0.65f) + (tone * 0.35f)) * env * amplitude;
            }

            var clip = AudioClip.Create(clipName, count, 1, SampleRate, false);
            clip.SetData(samples, 0);
            _ownedClips.Add(clip);
            return clip;
        }

        private AudioClip CreateTone(string clipName, float duration, float startFreq, float endFreq, float amplitude)
        {
            var count = Mathf.Max(64, Mathf.RoundToInt(SampleRate * duration));
            var samples = new float[count];
            var phase = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var freq = Mathf.Lerp(startFreq, endFreq, t);
                phase += 2f * Mathf.PI * freq / SampleRate;
                var env = 1f - t;
                samples[i] = Mathf.Sin(phase) * env * amplitude;
            }

            var clip = AudioClip.Create(clipName, count, 1, SampleRate, false);
            clip.SetData(samples, 0);
            _ownedClips.Add(clip);
            return clip;
        }

        private void OnDestroy()
        {
            for (var i = 0; i < _ownedClips.Count; i++)
            {
                if (_ownedClips[i] != null)
                {
                    Destroy(_ownedClips[i]);
                }
            }

            _ownedClips.Clear();
        }
    }
}
