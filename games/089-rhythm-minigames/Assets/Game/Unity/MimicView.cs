#nullable enable
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>まねっこ：左の先生の鳥が合図で跳ね、右の鳥（プレイヤー）は押すと跳ねる。頭の上の点は、先生が鳴いた位置と自分の判定。</summary>
    public sealed class MimicView : MinigameView
    {
        public const int Dots = Clock.StepsPerBar;
        private static readonly string[] _teacherDots = Numbered("TeacherDot", Dots);
        private static readonly string[] _playerDots = Numbered("PlayerDot", Dots);
        private static readonly string[] _names = Join();

        public override GameKind Kind => GameKind.Mimic;
        public override IReadOnlyList<string> PartNames => _names;

        public override void Show(in StageMoment m)
        {
            var cue = m.Playing ? m.LastCue(m.Position) : -1;
            var teacherHop = cue >= 0 ? Pulse(m.Age(m.Chart.Cues[cue].Sample), 0.18f) : 0f;
            var playerHop = m.LastPress is { } press ? Pulse(m.Age(press.Sample), 0.18f) : 0f;
            Bird("Teacher", teacherHop);
            Bird("Player", playerHop);

            // 先生の点：最後に合図があった小節の、今までに鳴った合図。
            var cueBar = cue >= 0 ? (int)(m.Chart.Cues[cue].Step / Clock.StepsPerBar) : -1;
            for (var i = 0; i < Dots; i++) { P(_teacherDots[i]).Tint(RhythmPalette.Dim); }
            for (var i = cue; i >= 0 && m.Chart.Cues[i].Step / Clock.StepsPerBar == cueBar; i--)
            {
                P(_teacherDots[(int)(m.Chart.Cues[i].Step % Clock.StepsPerBar)]).Tint(RhythmPalette.Accent(Kind));
            }

            // 自分の点：今の小節の対象のうち判定が決まったもの。
            for (var i = 0; i < Dots; i++) { P(_playerDots[i]).Tint(RhythmPalette.Dim); }
            var bar = m.Playing ? m.BeatAt().Beat / (Clock.StepsPerBar / Clock.StepsPerBeat) : -1;
            var t = m.Playing ? m.LastTarget(m.Position + Clock.Ms(200)) : -1;
            for (var i = t; i >= 0 && m.Chart.Targets[i].Step / Clock.StepsPerBar >= bar; i--)
            {
                var target = m.Chart.Targets[i];
                if (target.Step / Clock.StepsPerBar != bar) { continue; }
                P(_playerDots[(int)(target.Step % Clock.StepsPerBar)]).Tint(RhythmPalette.Of(m.GradeOf(i)));
            }
        }

        private void Bird(string name, float hop)
        {
            var squash = 1f + (hop * 0.15f);
            P(name).Place(new Vector2(0, hop * 0.6f), squash, 2f - squash);
        }

        private static string[] Join()
        {
            var names = new List<string> { "Teacher", "Player" };
            names.AddRange(_teacherDots);
            names.AddRange(_playerDots);
            return names.ToArray();
        }
    }
}
