#nullable enable
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>うらはく：振り子が拍で振れ、表拍で太鼓が光る。押すと手を打つ。休止の小節は暗くなり、振り子も太鼓も止まる。</summary>
    public sealed class OffbeatView : MinigameView
    {
        private static readonly string[] _names = { "Pendulum", "Drum", "LeftPalm", "RightPalm", "Shade" };

        public override GameKind Kind => GameKind.Offbeat;
        public override IReadOnlyList<string> PartNames => _names;

        public override void Show(in StageMoment m)
        {
            var (beat, from, to) = m.Playing ? m.BeatAt() : (-1, 0L, 1L);
            var bar = beat >= 0 ? beat / (Clock.StepsPerBar / Clock.StepsPerBeat) : -1;
            var resting = m.Chart.IsRest(bar);
            P("Shade").Visible(resting);

            var swing = 0f;
            var drum = 0f;
            if (beat >= 0 && !resting)
            {
                var t = Mathf.Clamp01((float)(m.Position - from) / Mathf.Max(1, to - from));
                var sign = beat % 2 == 0 ? 1f : -1f;
                swing = sign * Mathf.Cos(t * Mathf.PI) * 28f;
                drum = Pulse(m.Age(from), 0.12f);
            }

            P("Pendulum").Place(Vector2.zero, 1f, 1f, swing);
            P("Drum").Place(Vector2.zero, 1f + (drum * 0.12f), 1f + (drum * 0.12f));
            P("Drum").Tint(Color.Lerp(P("Drum").BaseColor, RhythmPalette.Light, drum * 0.6f));

            var clap = m.LastPress is { } press ? Pulse(m.Age(press.Sample), 0.12f) : 0f;
            P("LeftPalm").Place(new Vector2(clap * 0.45f, 0), 1f, 1f, -clap * 15f);
            P("RightPalm").Place(new Vector2(-clap * 0.45f, 0), 1f, 1f, clap * 15f);
        }
    }
}
