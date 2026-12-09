#nullable enable
using System;
using UnityEngine;

namespace Game.Unity
{
    public enum SfxKind
    {
        Move,
        Grab,
        Drop,
        Process,
        Deliver,
        Sync,
        Clear,
        Fail,
    }

    /// <summary>プロシージャル矩形波による控えめな効果音。AudioPolicy.ShouldMute 時は無音。</summary>
    public sealed class AutomationAudio : IDisposable
    {
        private const int SampleRate = 22050;
        private readonly AudioSource _source;
        private readonly float _volume;
        private readonly AudioClip _moveClip;
        private readonly AudioClip _grabClip;
        private readonly AudioClip _dropClip;
        private readonly AudioClip _processClip;
        private readonly AudioClip _deliverClip;
        private readonly AudioClip _syncClip;
        private readonly AudioClip _clearClip;
        private readonly AudioClip _failClip;
        private bool _disposed;

        public AutomationAudio(GameObject host, float volume)
        {
            _source = host.GetComponent<AudioSource>();
            if (_source == null)
            {
                _source = host.AddComponent<AudioSource>();
            }

            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            _volume = Mathf.Clamp01(volume);

            _moveClip = CreateTone("SfxMove", new[] { 240f }, 0.035f, 0.03f);
            _grabClip = CreateTone("SfxGrab", new[] { 380f, 520f }, 0.045f, 0.045f);
            _dropClip = CreateTone("SfxDrop", new[] { 480f, 320f }, 0.045f, 0.045f);
            _processClip = CreateTone("SfxProcess", new[] { 520f, 660f }, 0.055f, 0.05f);
            _deliverClip = CreateTone("SfxDeliver", new[] { 587f, 880f }, 0.07f, 0.05f);
            _syncClip = CreateTone("SfxSync", new[] { 440f, 554f }, 0.05f, 0.04f);
            _clearClip = CreateTone("SfxClear", new[] { 523f, 659f, 784f, 1046f }, 0.09f, 0.055f);
            _failClip = CreateTone("SfxFail", new[] { 220f, 165f }, 0.11f, 0.06f);
        }

        public void Play(SfxKind kind)
        {
            if (_disposed || AudioPolicy.ShouldMute || _volume <= 0.001f)
            {
                return;
            }

            AudioClip clip;
            switch (kind)
            {
                case SfxKind.Move: clip = _moveClip; break;
                case SfxKind.Grab: clip = _grabClip; break;
                case SfxKind.Drop: clip = _dropClip; break;
                case SfxKind.Process: clip = _processClip; break;
                case SfxKind.Deliver: clip = _deliverClip; break;
                case SfxKind.Sync: clip = _syncClip; break;
                case SfxKind.Clear: clip = _clearClip; break;
                default: clip = _failClip; break;
            }

            _source.PlayOneShot(clip, _volume);
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            DestroyClip(_moveClip);
            DestroyClip(_grabClip);
            DestroyClip(_dropClip);
            DestroyClip(_processClip);
            DestroyClip(_deliverClip);
            DestroyClip(_syncClip);
            DestroyClip(_clearClip);
            DestroyClip(_failClip);
        }

        private static void DestroyClip(AudioClip clip)
        {
            if (clip != null)
            {
                UnityEngine.Object.Destroy(clip);
            }
        }

        private static AudioClip CreateTone(string name, float[] freqs, float noteSeconds, float amplitude)
        {
            int samplesPerNote = Mathf.Max(1, Mathf.RoundToInt(SampleRate * noteSeconds));
            int total = samplesPerNote * freqs.Length;
            var data = new float[total];

            for (int n = 0; n < freqs.Length; n++)
            {
                float freq = freqs[n];
                for (int i = 0; i < samplesPerNote; i++)
                {
                    float t = (float)i / SampleRate;
                    float env = 1f - ((float)i / samplesPerNote);
                    float wave = Mathf.Sin(2f * Mathf.PI * freq * t) >= 0f ? 1f : -1f;
                    data[(n * samplesPerNote) + i] = wave * amplitude * env;
                }
            }

            var clip = AudioClip.Create(name, total, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
