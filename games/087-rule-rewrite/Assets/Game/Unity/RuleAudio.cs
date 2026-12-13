#nullable enable
using System.Collections.Generic;
using Game.App;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 手続きで作る効果音。控えめな音量で、バッチ実行・撮影では鳴らさない（<see cref="AudioPolicy"/>）。
    /// 1 フレームに同じ音が重なったら 1 回だけ鳴らす。作った AudioClip は破棄時に解放する。
    /// </summary>
    public sealed class RuleAudio : MonoBehaviour
    {
        private const int SampleRate = 32000;

        private readonly Dictionary<FlowEvent, AudioClip> _clips = new();
        private readonly HashSet<FlowEvent> _played = new();
        private AudioSource? _source;
        private float _volume;

        public void Initialize(float volume)
        {
            _volume = Mathf.Clamp01(volume);
            if (_source == null)
            {
                _source = gameObject.AddComponent<AudioSource>();
                _source.playOnAwake = false;
                _source.spatialBlend = 0f;
            }

            if (_clips.Count > 0) { return; }
            Add(FlowEvent.MenuMove, Tone("Menu", 0.04f, 880f, 880f, 0.5f));
            Add(FlowEvent.MenuConfirm, Tone("Confirm", 0.09f, 660f, 990f, 0.6f));
            Add(FlowEvent.MenuBack, Tone("Back", 0.08f, 660f, 440f, 0.5f));
            Add(FlowEvent.Moved, Tone("Step", 0.035f, 300f, 260f, 0.45f));
            Add(FlowEvent.Blocked, Tone("Bump", 0.06f, 130f, 110f, 0.6f));
            Add(FlowEvent.Undo, Tone("Undo", 0.06f, 520f, 330f, 0.45f));
            Add(FlowEvent.Restart, Tone("Restart", 0.16f, 330f, 660f, 0.5f));
            Add(FlowEvent.RulesChanged, Chord("Rule", 0.22f, 523f, 784f));
            Add(FlowEvent.Destroyed, Noise("Destroy", 0.14f));
            Add(FlowEvent.Transformed, Chord("Change", 0.18f, 698f, 1046f));
            Add(FlowEvent.Won, Chord("Win", 0.5f, 523f, 1046f));
            Add(FlowEvent.Stuck, Tone("Stuck", 0.3f, 220f, 150f, 0.6f));
        }

        public void Play(IReadOnlyList<FlowEvent> events)
        {
            if (AudioPolicy.ShouldMute || _source == null || _volume <= 0f || events.Count == 0) { return; }
            _played.Clear();
            foreach (var e in events)
            {
                if (_played.Add(e) && _clips.TryGetValue(e, out var clip)) { _source.PlayOneShot(clip, _volume); }
            }
        }

        private void OnDestroy()
        {
            foreach (var clip in _clips.Values) { Destroy(clip); }
            _clips.Clear();
        }

        private void Add(FlowEvent e, AudioClip clip) => _clips[e] = clip;

        // 矩形波を振幅 0.05 程度で。終わりは線形に消す。
        private static AudioClip Tone(string name, float seconds, float from, float to, float duty)
        {
            int n = Mathf.CeilToInt(seconds * SampleRate);
            var data = new float[n];
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                phase += Mathf.Lerp(from, to, t) / SampleRate;
                data[i] = ((phase % 1.0) < duty ? 0.05f : -0.05f) * (1f - t);
            }

            return Clip(name, data);
        }

        private static AudioClip Chord(string name, float seconds, float low, float high)
        {
            int n = Mathf.CeilToInt(seconds * SampleRate);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                float s = i / (float)SampleRate;
                float f = t < 0.5f ? low : high;
                data[i] = Mathf.Sin(2f * Mathf.PI * f * s) * 0.08f * (1f - t);
            }

            return Clip(name, data);
        }

        private static AudioClip Noise(string name, float seconds)
        {
            int n = Mathf.CeilToInt(seconds * SampleRate);
            var data = new float[n];
            uint x = 2463534242u;
            for (int i = 0; i < n; i++)
            {
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                data[i] = ((x / (float)uint.MaxValue) - 0.5f) * 0.09f * (1f - (i / (float)n));
            }

            return Clip(name, data);
        }

        private static AudioClip Clip(string name, float[] data)
        {
            var clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
