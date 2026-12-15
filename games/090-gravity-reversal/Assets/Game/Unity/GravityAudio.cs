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
    public sealed class GravityAudio : MonoBehaviour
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
            Add(FlowEvent.Jumped, Tone("Jump", 0.07f, 330f, 620f, 0.5f));
            Add(FlowEvent.Landed, Tone("Land", 0.03f, 180f, 140f, 0.5f));
            Add(FlowEvent.Turned, Sweep("Turn", 0.22f, 260f, 780f));
            Add(FlowEvent.TurnRefused, Tone("Refuse", 0.10f, 150f, 150f, 0.3f));
            Add(FlowEvent.Fell, Tone("Fell", 0.35f, 300f, 90f, 0.5f));
            Add(FlowEvent.Respawned, Tone("Respawn", 0.10f, 440f, 660f, 0.5f));
            Add(FlowEvent.Restarted, Tone("Restart", 0.16f, 330f, 660f, 0.5f));
            Add(FlowEvent.Cleared, Chord("Clear", 0.5f, 523f, 1046f));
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
            var n = Mathf.CeilToInt(seconds * SampleRate);
            var data = new float[n];
            double phase = 0;
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)n;
                phase += Mathf.Lerp(from, to, t) / SampleRate;
                data[i] = ((phase % 1.0) < duty ? 0.05f : -0.05f) * (1f - t);
            }

            return Clip(name, data);
        }

        // 正弦波を上へ掃く（重力の切り替え：画面が回る音）。
        private static AudioClip Sweep(string name, float seconds, float from, float to)
        {
            var n = Mathf.CeilToInt(seconds * SampleRate);
            var data = new float[n];
            double phase = 0;
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)n;
                phase += Mathf.Lerp(from, to, t * t) / SampleRate;
                data[i] = Mathf.Sin((float)(2.0 * System.Math.PI * phase)) * 0.07f * Mathf.Sin(Mathf.PI * t);
            }

            return Clip(name, data);
        }

        private static AudioClip Chord(string name, float seconds, float low, float high)
        {
            var n = Mathf.CeilToInt(seconds * SampleRate);
            var data = new float[n];
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)n;
                var s = i / (float)SampleRate;
                var f = t < 0.5f ? low : high;
                data[i] = Mathf.Sin(2f * Mathf.PI * f * s) * 0.08f * (1f - t);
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
