#nullable enable
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// まねっこ：左の先生の鳥が合図で跳ね、右の鳥（プレイヤー）は押すと跳ねる。頭の上の点は、先生が鳴いた位置と自分の判定。
    /// 点は 1 小節 16 個の段で、今の手本の組の小節数だけ段を出す（2 小節の手本は 2 段）。
    /// </summary>
    public sealed class MimicView : MinigameView
    {
        public const int Dots = Clock.StepsPerBar;
        public const int Rows = ChartBook.MaxPhraseBars;
        private static readonly string[] _teacherDots = Numbered("TeacherDot", Dots * Rows);
        private static readonly string[] _playerDots = Numbered("PlayerDot", Dots * Rows);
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

            // 今の小節までに始まった手本の組。段の数はその組の小節数。
            var phraseIndex = m.Playing ? m.Chart.PhraseAt(m.Chart.BarAt(m.Position)) : -1;
            var phrase = phraseIndex >= 0 ? m.Chart.Phrases[phraseIndex] : new Phrase(-Rows, 1);
            for (var i = 0; i < Dots * Rows; i++)
            {
                var visible = i / Dots < phrase.Bars;
                P(_teacherDots[i]).Visible(visible);
                P(_playerDots[i]).Visible(visible);
                P(_teacherDots[i]).Tint(RhythmPalette.Dim);
                P(_playerDots[i]).Tint(RhythmPalette.Dim);
            }

            // 先生の点：組の手本のうち、今までに鳴った合図。
            for (var i = cue; i >= 0; i--)
            {
                var row = (int)(m.Chart.Cues[i].Step / Clock.StepsPerBar) - phrase.CueBar;
                if (row < 0) { break; }
                if (row < phrase.Bars) { P(_teacherDots[Dot(row, m.Chart.Cues[i].Step)]).Tint(RhythmPalette.Accent(Kind)); }
            }

            // 自分の点：組の真似る小節の対象のうち判定が決まったもの。
            var t = m.Playing ? m.LastTarget(m.Position + Clock.Ms(200)) : -1;
            for (var i = t; i >= 0; i--)
            {
                var target = m.Chart.Targets[i];
                var row = (int)(target.Step / Clock.StepsPerBar) - phrase.HitBar;
                if (row < 0) { break; }
                if (row < phrase.Bars) { P(_playerDots[Dot(row, target.Step)]).Tint(RhythmPalette.Of(m.GradeOf(i))); }
            }
        }

        /// <summary>段 <paramref name="row"/> の、ステップ <paramref name="step"/> の点の番号。</summary>
        public static int Dot(int row, long step) => (row * Dots) + (int)(step % Clock.StepsPerBar);

        /// <summary>点の名前（テスト用）。</summary>
        public static string TeacherDot(int index) => _teacherDots[index];

        public static string PlayerDot(int index) => _playerDots[index];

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
