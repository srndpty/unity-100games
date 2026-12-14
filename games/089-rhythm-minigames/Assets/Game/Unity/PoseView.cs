#nullable enable
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>ポーズ：左のロボットが合図の向きを矢印で見せ、右のロボット（プレイヤー）は押した向きを返す。</summary>
    public sealed class PoseView : MinigameView
    {
        private const float Hold = 0.35f;
        private static readonly string[] _names = { "Caller", "Caller/Arrow", "Player", "Player/Arrow" };

        public override GameKind Kind => GameKind.Pose;
        public override IReadOnlyList<string> PartNames => _names;

        public override void Show(in StageMoment m)
        {
            var cue = m.Playing ? m.LastCue(m.Position) : -1;
            if (cue >= 0) { Robot("Caller", m.Chart.Cues[cue].Kind, m.Age(m.Chart.Cues[cue].Sample)); }
            else { Robot("Caller", null, 1f); }

            if (m.LastPress is { } press) { Robot("Player", KindOf(press.Key), m.Age(press.Sample)); }
            else { Robot("Player", null, 1f); }
        }

        private void Robot(string name, TargetKind? kind, float age)
        {
            var pose = kind != null ? Pulse(age, Hold) : 0f;
            var arrow = P(name + "/Arrow");
            arrow.Visible(pose > 0f);
            var lean = Direction(kind) * pose * 0.35f;
            P(name).Place(lean, 1f, 1f + (pose * 0.06f), -lean.x * 20f);
            arrow.Place(Vector2.zero, 1f + (pose * 0.2f), 1f + (pose * 0.2f), Angle(kind));
        }

        private static TargetKind KindOf(GameKey key) => key switch
        {
            GameKey.Up => TargetKind.Up,
            GameKey.Down => TargetKind.Down,
            GameKey.Left => TargetKind.PoseLeft,
            _ => TargetKind.PoseRight,
        };

        private static Vector2 Direction(TargetKind? kind) => kind switch
        {
            TargetKind.Up => Vector2.up,
            TargetKind.Down => Vector2.down,
            TargetKind.PoseLeft => Vector2.left,
            TargetKind.PoseRight => Vector2.right,
            _ => Vector2.zero,
        };

        // 矢印の絵は上向き。
        private static float Angle(TargetKind? kind) => kind switch
        {
            TargetKind.Down => 180f,
            TargetKind.PoseLeft => 90f,
            TargetKind.PoseRight => -90f,
            _ => 0f,
        };
    }
}
