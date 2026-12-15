#nullable enable
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>ためて はなす：合図で頭上のランプが光り、押している間カエルが縮んでゲージが溜まり、離すと跳ぶ。</summary>
    public sealed class HoldView : MinigameView
    {
        private const float ChargeSeconds = 1.2f;
        private const float JumpSeconds = 0.4f;
        private static readonly string[] _names = { "Frog", "Lamp", "Gauge", "GaugeFill" };

        public override GameKind Kind => GameKind.Hold;
        public override IReadOnlyList<string> PartNames => _names;

        public override void Show(in StageMoment m)
        {
            var cue = m.Playing ? m.LastCue(m.Position) : -1;
            var lamp = cue >= 0 ? Pulse(m.Age(m.Chart.Cues[cue].Sample), 0.3f) : 0f;
            P("Lamp").Tint(Color.Lerp(RhythmPalette.Dim, RhythmPalette.Accent(Kind), lamp));
            P("Lamp").Place(Vector2.zero, 1f + (lamp * 0.3f), 1f + (lamp * 0.3f));

            var press = m.LastPress;
            var release = m.LastRelease;
            var holding = press is { } p && (release is not { } r || r.Sample < p.Sample);
            var held = holding ? Mathf.Clamp01(m.Age(press!.Value.Sample) / ChargeSeconds) : 0f;
            var jump = !holding && release is { } up ? m.Age(up.Sample) / JumpSeconds : 1f;
            var height = jump is >= 0f and < 1f ? 4f * 1.6f * jump * (1f - jump) : 0f;
            var crouch = holding ? 0.72f : 1f;
            P("Frog").Place(new Vector2(0, height), 2f - crouch, crouch);
            P("GaugeFill").Place(Vector2.zero, held, 1f);
            P("GaugeFill").Tint(holding ? RhythmPalette.Accent(Kind) : RhythmPalette.Dim);
        }
    }
}
