#nullable enable
using System.Collections.Generic;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 伴奏（譜面から <see cref="Synth"/> で合成した 1 曲）と効果音。伴奏は DSP 時刻に予約して鳴らし、一時停止で止め、
    /// 再開では Flow がずらした開始時刻に合わせて途中から予約し直す。バッチ実行・撮影では消音する（<see cref="AudioPolicy"/>）。
    /// 作った AudioClip は破棄時に解放する。
    /// </summary>
    public sealed class RhythmAudio : MonoBehaviour
    {
        /// <summary>再開のとき、今から予約するまでの余裕（秒）。</summary>
        public const double ResumeLead = 0.1;

        private const int EffectRate = 32000;

        private readonly Dictionary<FlowEvent, AudioClip> _effects = new();
        private readonly HashSet<FlowEvent> _played = new();
        private AudioSource? _music;
        private AudioSource? _effect;
        private AudioClip? _song;
        private Chart? _songChart;
        private bool _songHits;

        /// <summary>今の伴奏の譜面（テスト用）。</summary>
        public Chart? SongChart => _songChart;

        /// <summary>今の伴奏に譜面どおりの打鍵音を書き込んだか（テスト用）。</summary>
        public bool SongHits => _songHits;

        public bool MusicPlaying => _music != null && _music.isPlaying;

        public void Initialize(float musicVolume, float effectVolume)
        {
            if (_music == null)
            {
                _music = gameObject.AddComponent<AudioSource>();
                _music.playOnAwake = false;
                _music.loop = false;
                _music.spatialBlend = 0f;
                _effect = gameObject.AddComponent<AudioSource>();
                _effect.playOnAwake = false;
                _effect.spatialBlend = 0f;
            }

            _music.volume = Mathf.Clamp01(musicVolume);
            _effect!.volume = Mathf.Clamp01(effectVolume);
            _music.mute = AudioPolicy.ShouldMute;
            _effect.mute = AudioPolicy.ShouldMute;
            if (_effects.Count > 0) { return; }
            _effects[FlowEvent.MenuMove] = Tone("Move", 0.04f, 880f, 880f);
            _effects[FlowEvent.MenuConfirm] = Tone("Confirm", 0.08f, 660f, 990f);
            _effects[FlowEvent.MenuBack] = Tone("Back", 0.08f, 660f, 440f);
            _effects[FlowEvent.OffsetChanged] = Tone("Offset", 0.03f, 1320f, 1320f);
            _effects[FlowEvent.Tapped] = Tone("Tap", 0.03f, 520f, 400f);
            _effects[FlowEvent.Stray] = Tone("Stray", 0.06f, 200f, 160f);
            _effects[FlowEvent.Finished] = Tone("Finish", 0.25f, 523f, 1046f);
        }

        /// <summary>
        /// 譜面の伴奏を DSP 時刻 <paramref name="startDsp"/> から鳴らす。<paramref name="hits"/> なら対象の時刻に打鍵音を書き込む。
        /// 同じ譜面・同じ書き込みなら作った音を使い回す。
        /// </summary>
        public void Schedule(Chart chart, bool hits, double startDsp)
        {
            if (_music == null) { return; }
            if (!ReferenceEquals(chart, _songChart) || hits != _songHits)
            {
                _music.Stop();
                _music.clip = null;
                if (_song != null) { Destroy(_song); }
                var pcm = Synth.Render(chart, hits);
                _song = AudioClip.Create(chart.Title, pcm.Length, 1, Clock.SampleRate, false);
                _song.SetData(pcm, 0);
                _songChart = chart;
                _songHits = hits;
            }

            _music.Stop();
            _music.clip = _song;
            _music.timeSamples = 0;
            _music.PlayScheduled(startDsp);
        }

        /// <summary>止めていた伴奏を、開始時刻 <paramref name="startDsp"/> の曲として今（<paramref name="now"/>）から鳴らし直す。</summary>
        public void Resume(double now, double startDsp)
        {
            if (_music == null || _song == null) { return; }
            _music.Stop();
            var at = now + ResumeLead;
            var offset = (long)System.Math.Round((at - startDsp) * Clock.SampleRate);
            if (offset >= _song.samples) { return; }
            if (offset <= 0)
            {
                _music.timeSamples = 0;
                _music.PlayScheduled(startDsp);
                return;
            }

            _music.timeSamples = (int)offset;
            _music.PlayScheduled(at);
        }

        public void StopMusic()
        {
            if (_music != null) { _music.Stop(); }
        }

        /// <summary>出来事の効果音。1 フレームに同じ音が重なったら 1 回だけ鳴らす。</summary>
        public void Play(IReadOnlyList<FlowEvent> events)
        {
            if (_effect == null || events.Count == 0) { return; }
            _played.Clear();
            foreach (var e in events)
            {
                if (_played.Add(e) && _effects.TryGetValue(e, out var clip)) { _effect.PlayOneShot(clip); }
            }
        }

        private void OnDestroy()
        {
            if (_music != null) { _music.Stop(); }
            if (_song != null) { Destroy(_song); }
            foreach (var clip in _effects.Values) { Destroy(clip); }
            _effects.Clear();
        }

        // 矩形波を振幅 0.05 で。終わりは線形に消す。
        private static AudioClip Tone(string name, float seconds, float from, float to)
        {
            var n = Mathf.CeilToInt(seconds * EffectRate);
            var data = new float[n];
            double phase = 0;
            for (var i = 0; i < n; i++)
            {
                var t = i / (float)n;
                phase += Mathf.Lerp(from, to, t) / EffectRate;
                data[i] = ((phase % 1.0) < 0.5 ? 0.05f : -0.05f) * (1f - t);
            }

            var clip = AudioClip.Create(name, n, 1, EffectRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
