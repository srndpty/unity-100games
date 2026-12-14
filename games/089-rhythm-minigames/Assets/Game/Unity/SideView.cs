#nullable enable
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>みぎ ひだり：合図の 1 拍で球が上から左右の手元へ落ちてくる。打てば外へはね返り、取り逃すと下へ落ちる。</summary>
    public sealed class SideView : MinigameView
    {
        public const int Balls = 8;
        private const float Linger = 0.5f;
        private static readonly Vector2 _spawn = new(0f, 4.2f);
        private static readonly string[] _balls = Numbered("Ball", Balls);
        private static readonly string[] _names = Join();

        public override GameKind Kind => GameKind.Side;
        public override IReadOnlyList<string> PartNames => _names;

        public override void Show(in StageMoment m)
        {
            var leftSwing = 0f;
            var rightSwing = 0f;
            if (m.LastPress is { } press)
            {
                var swing = Pulse(m.Age(press.Sample), 0.15f);
                if (press.Key == GameKey.F) { leftSwing = swing; }
                else { rightSwing = swing; }
            }

            P("LeftHand").Place(new Vector2(0, leftSwing * 0.5f), 1f, 1f, leftSwing * 35f);
            P("RightHand").Place(new Vector2(0, rightSwing * 0.5f), 1f, 1f, -rightSwing * 35f);

            var used = 0;
            var last = m.Playing ? m.LastTarget(m.Position + (long)(Clock.SampleRate * 2)) : -1;
            for (var i = last; i >= 0 && used < Balls; i--)
            {
                var target = m.Chart.Targets[i];
                var from = m.Chart.SampleAt(target.Step - Clock.StepsPerBeat);
                if (m.Position < from) { continue; }
                var age = m.Age(target.Sample);
                if (age > Linger) { break; }

                var side = target.Kind == TargetKind.Left ? -1f : 1f;
                var hand = (Vector2)P(side < 0 ? "LeftHand" : "RightHand").BasePosition + new Vector2(0, 0.6f);
                Vector2 at;
                if (age <= 0f)
                {
                    var t = (float)(m.Position - from) / (target.Sample - from);
                    at = Vector2.Lerp(_spawn, hand, t) + new Vector2(0, Mathf.Sin(t * Mathf.PI) * 1.2f);
                }
                else
                {
                    var grade = m.GradeOf(i);
                    var hit = grade is Grade.Good or Grade.Fair;
                    at = hit ? hand + new Vector2(side * age * 12f, age * 6f) : hand + new Vector2(side * age * 2f, -age * 10f);
                }

                var ball = P(_balls[used++]);
                ball.Visible(true);
                ball.Transform.localPosition = new Vector3(at.x, at.y, 0);
                ball.Tint(age > 0f ? RhythmPalette.Of(m.GradeOf(i)) : RhythmPalette.Light);
            }

            for (var i = used; i < Balls; i++) { P(_balls[i]).Visible(false); }
        }

        private static string[] Join()
        {
            var names = new List<string> { "Kid", "LeftHand", "RightHand" };
            names.AddRange(_balls);
            return names.ToArray();
        }
    }
}
