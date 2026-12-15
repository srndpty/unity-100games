using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：拍判定の境界が一貫。5 種とも共通の判定を通る。</summary>
    public sealed class JudgeTests
    {
        private static readonly RhythmRules _rules = new();
        private static readonly string[] _bothMissed = { "J0:Miss:0:False", "J1:Miss:0:False" };
        private static readonly long _good = Clock.Ms(_rules.GoodMs);
        private static readonly long _fair = Clock.Ms(_rules.FairMs);

        private static IEnumerable<GameKind> Kinds => Lab.Book.Charts.Select(c => c.Kind);

        [Test]
        public void 判定は窓の両端を含む()
        {
            Assert.That(Judge.Of(0, _rules), Is.EqualTo(Grade.Good));
            Assert.That(Judge.Of(_good, _rules), Is.EqualTo(Grade.Good));
            Assert.That(Judge.Of(-_good, _rules), Is.EqualTo(Grade.Good));
            Assert.That(Judge.Of(_good + 1, _rules), Is.EqualTo(Grade.Fair));
            Assert.That(Judge.Of(-_good - 1, _rules), Is.EqualTo(Grade.Fair));
            Assert.That(Judge.Of(_fair, _rules), Is.EqualTo(Grade.Fair));
            Assert.That(Judge.Of(-_fair, _rules), Is.EqualTo(Grade.Fair));
            Assert.That(Judge.Of(_fair + 1, _rules), Is.EqualTo(Grade.None));
            Assert.That(Judge.Of(-_fair - 1, _rules), Is.EqualTo(Grade.None));
        }

        [TestCaseSource(nameof(Kinds))]
        public void 五種とも全ての対象で_窓の端と1サンプル外が同じ判定になる(GameKind kind)
        {
            var chart = Lab.Chart(kind);
            var offsets = new[] { 0, _good, -_good, _good + 1, -_good - 1, _fair, -_fair, _fair + 1, -_fair - 1 };
            foreach (var offset in offsets)
            {
                var expected = Judge.Of(offset, _rules);
                foreach (var target in chart.Targets)
                {
                    var performance = new Performance(chart, _rules);
                    PressPartnerFirst(performance, target);
                    var result = performance.Input(Lab.KeyOf(target.Kind), target.Kind != TargetKind.Release, target.Sample + offset);
                    var grade = performance.Score.GradeOf(target.Index);
                    if (expected == Grade.None)
                    {
                        // 早すぎる押下は空打ち・離しは早離しのミス。遅すぎると先にミスが決まり、押下は空打ち・離しは無視。
                        var release = target.Kind == TargetKind.Release;
                        var expectedResult = release ? offset < 0 ? InputResult.Judged : InputResult.Ignored : InputResult.Stray;
                        var expectedGrade = offset < 0 && !release ? Grade.None : Grade.Miss;
                        Assert.That(result, Is.EqualTo(expectedResult), $"{kind} {target.Index} {offset}");
                        Assert.That(grade, Is.EqualTo(expectedGrade), $"{kind} {target.Index} {offset}");
                    }
                    else
                    {
                        Assert.That(grade, Is.EqualTo(expected), $"{kind} {target.Index} {offset}");
                        Assert.That(performance.Score.DeltaOf(target.Index), Is.EqualTo(offset));
                    }
                }
            }
        }

        [TestCaseSource(nameof(Kinds))]
        public void 窓の外の押下は空打ちで_対象は窓を過ぎてミスになる(GameKind kind)
        {
            var chart = Lab.Chart(kind);
            var target = chart.Targets.First(t => t.Kind != TargetKind.Release);
            var performance = new Performance(chart, _rules);
            Assert.That(performance.Input(Lab.KeyOf(target.Kind), true, target.Sample - _fair - 1), Is.EqualTo(InputResult.Stray));
            performance.AdvanceTo(target.Sample + _fair);
            Assert.That(performance.Score.GradeOf(target.Index), Is.EqualTo(Grade.None), "窓の終わりちょうどはまだ取れる");
            performance.AdvanceTo(target.Sample + _fair + 1);
            Assert.That(performance.Score.GradeOf(target.Index), Is.EqualTo(Grade.Miss));
            Assert.That(performance.Input(Lab.KeyOf(target.Kind), true, target.Sample + _fair + 1), Is.EqualTo(InputResult.Stray));
            Assert.That(performance.Score.Strays, Is.EqualTo(2));
        }

        [Test]
        public void 二つの対象の真ん中では早い方を取り_1つの対象は2回取れない()
        {
            var chart = Lab.Parse("game mimic\ntitle 近い\nbars 4\ntempo 0 160\ncue 1 xx..............\nhit 2 xx..............\nend\n");
            var (first, second) = (chart.Targets[0], chart.Targets[1]);
            var middle = (first.Sample + second.Sample) / 2;
            Assert.That(middle - first.Sample, Is.EqualTo(second.Sample - middle));
            var performance = new Performance(chart, _rules);
            Assert.That(performance.Input(GameKey.Space, true, middle), Is.EqualTo(InputResult.Judged));
            Assert.That(performance.Score.GradeOf(0), Is.EqualTo(Grade.Fair));
            Assert.That(performance.Score.GradeOf(1), Is.EqualTo(Grade.None));
            Assert.That(performance.Input(GameKey.Space, true, middle), Is.EqualTo(InputResult.Judged), "同じ位置の 2 回目は残りの対象を取る");
            Assert.That(performance.Score.GradeOf(1), Is.EqualTo(Grade.Fair));
            Assert.That(performance.Input(GameKey.Space, true, second.Sample), Is.EqualTo(InputResult.Stray), "取り終えた対象への押下は空打ち");
        }

        [Test]
        public void 溜める_押すを逃すと離すも同時にミス()
        {
            var chart = Lab.Chart(GameKind.Hold);
            var performance = new Performance(chart, _rules);
            var recorder = new Lab.Recorder();
            performance.Subscribe(recorder);
            performance.AdvanceTo(chart.Targets[0].Sample + _fair + 1);
            Assert.That(performance.Score.GradeOf(0), Is.EqualTo(Grade.Miss));
            Assert.That(performance.Score.GradeOf(1), Is.EqualTo(Grade.Miss));
            Assert.That(recorder.Log.Where(l => l[0] == 'J'), Is.EqualTo(_bothMissed));
            Assert.That(performance.Input(GameKey.Space, false, chart.Targets[1].Sample), Is.EqualTo(InputResult.Ignored), "押していないときの離しは無視");
            Assert.That(performance.Score.Strays, Is.EqualTo(0));
        }

        [Test]
        public void 溜める_窓より早く離すと離すはミスで空打ちにはしない()
        {
            var chart = Lab.Chart(GameKind.Hold);
            var (press, release) = (chart.Targets[0], chart.Targets[1]);
            var performance = new Performance(chart, _rules);
            var game = (HoldGame)performance.Game;
            performance.AdvanceTo(press.Sample - Clock.Ms(200));
            Assert.That(game.Ready, Is.True, "合図を聞いた");
            performance.Input(GameKey.Space, true, press.Sample);
            Assert.That(game.Holding, Is.True);
            Assert.That(performance.Input(GameKey.Space, false, release.Sample - _fair - 1), Is.EqualTo(InputResult.Judged));
            Assert.That(performance.Score.GradeOf(1), Is.EqualTo(Grade.Miss));
            Assert.That(performance.Score.DeltaOf(1), Is.EqualTo(-_fair - 1));
            Assert.That(game.Holding, Is.False);
            Assert.That(performance.Score.Strays, Is.EqualTo(0));
        }

        [Test]
        public void 溜める_離さずに押し続けると離すの窓を過ぎてミス()
        {
            var chart = Lab.Chart(GameKind.Hold);
            var performance = new Performance(chart, _rules);
            performance.Input(GameKey.Space, true, chart.Targets[0].Sample);
            performance.AdvanceTo(chart.Targets[1].Sample + _fair + 1);
            Assert.That(performance.Score.GradeOf(0), Is.EqualTo(Grade.Good));
            Assert.That(performance.Score.GradeOf(1), Is.EqualTo(Grade.Miss));
            Assert.That(((HoldGame)performance.Game).Holding, Is.False);
        }

        [Test]
        public void 左右_逆のキーは対象を取らず空打ち()
        {
            var chart = Lab.Chart(GameKind.Side);
            var left = chart.Targets[0];
            var performance = new Performance(chart, _rules);
            Assert.That(performance.Input(GameKey.J, true, left.Sample), Is.EqualTo(InputResult.Stray));
            Assert.That(performance.Score.GradeOf(0), Is.EqualTo(Grade.None));
            Assert.That(performance.Input(GameKey.F, true, left.Sample), Is.EqualTo(InputResult.Judged));
            Assert.That(((SideGame)performance.Game).Returned, Is.EqualTo(TargetKind.Left));
        }

        [Test]
        public void 点数は空打ちを引いて切り捨て_評価の閾値は含む()
        {
            var chart = Lab.Chart(GameKind.Mimic);
            var perfect = Lab.Play(chart, Lab.Perfect(chart));
            Assert.That(perfect.Score.Percent, Is.EqualTo(100));
            Assert.That(perfect.Score.Rank, Is.EqualTo(Rank.Superb));
            Assert.That(perfect.Score.MaxCombo, Is.EqualTo(6));

            // 5 つ良・1 つミス：500 / 600 = 83 点。
            var oneMiss = Lab.Perfect(chart);
            oneMiss.RemoveAt(2);
            Assert.That(Lab.Play(chart, oneMiss).Score.Percent, Is.EqualTo(83));
            Assert.That(Lab.Play(chart, oneMiss).Score.Rank, Is.EqualTo(Rank.Pass));
            Assert.That(Lab.Play(chart, oneMiss, new RhythmRules { SuperbPercent = 83 }).Score.Rank, Is.EqualTo(Rank.Superb));
            Assert.That(Lab.Play(chart, oneMiss, new RhythmRules { PassPercent = 84, SuperbPercent = 90 }).Score.Rank, Is.EqualTo(Rank.Retry));
            Assert.That(Lab.Play(chart, oneMiss).Score.MaxCombo, Is.EqualTo(3));

            // 空打ち 1 回：(600 − 50) / 600 = 91 点。
            var stray = Lab.Perfect(chart);
            stray.Add(new Lab.Press(GameKey.Space, true, chart.Targets[0].Sample + Clock.Ms(200)));
            Assert.That(Lab.Play(chart, stray).Score.Percent, Is.EqualTo(91));

            // 減点で 0 未満にならない。
            var spam = Enumerable.Range(0, 200).Select(i => new Lab.Press(GameKey.Space, true, 1000 + (i * 1000L)));
            var spammed = Lab.Play(chart, spam);
            Assert.That(spammed.Score.Net, Is.EqualTo(0));
            Assert.That(spammed.Score.Percent, Is.EqualTo(0));
            Assert.That(spammed.Score.Rank, Is.EqualTo(Rank.Retry));
        }

        [TestCaseSource(nameof(Kinds))]
        public void 連打や全ての拍を押す入力ではギミックを無視して合格できない(GameKind kind)
        {
            var chart = Lab.Chart(kind);
            var keys = Lab.AllKeys.Where(k => chart.Targets.Any(t => Lab.KeyOf(t.Kind) == k)).ToArray();
            foreach (var every in new[] { 1, 2, 4 })
            {
                var inputs = new List<Lab.Press>();
                for (long step = Clock.StepsPerBar; step < (chart.Bars - 1) * (long)Clock.StepsPerBar; step += every)
                {
                    foreach (var key in keys)
                    {
                        inputs.Add(new Lab.Press(key, true, chart.SampleAt(step)));
                        if (kind == GameKind.Hold) { inputs.Add(new Lab.Press(key, false, chart.SampleAt(step) + 1)); }
                    }
                }

                var performance = Lab.Play(chart, inputs);
                Assert.That(performance.Score.Rank, Is.EqualTo(Rank.Retry), $"{kind} {every} ステップごと：{performance.Score.Percent} 点");
            }
        }

        [Test]
        public void コンボは判定が決まった順ではなく譜面の順に数える()
        {
            var chart = Lab.Parse("game mimic\ntitle 近い\nbars 4\ntempo 0 160\ncue 1 xx..............\nhit 2 xx..............\nend\n");
            var performance = new Performance(chart, _rules);
            performance.Input(GameKey.Space, true, chart.Targets[1].Sample - _good);
            Assert.That(performance.Score.Combo, Is.EqualTo(0), "前の対象が決まるまで後ろは数えない");
            performance.AdvanceTo(chart.Length);
            Assert.That(performance.Score.GradeOf(0), Is.EqualTo(Grade.Miss));
            Assert.That(performance.Score.Combo, Is.EqualTo(1));
            Assert.That(performance.Score.MaxCombo, Is.EqualTo(1));
        }

        [Test]
        public void 位置より前_曲の外_演奏の後の入力は状態を変えない()
        {
            var chart = Lab.Chart(GameKind.Pose);
            var performance = new Performance(chart, _rules);
            performance.AdvanceTo(chart.Targets[0].Sample + 10);
            var hash = performance.Hash();
            Assert.That(performance.Input(GameKey.Up, true, chart.Targets[0].Sample), Is.EqualTo(InputResult.Rejected));
            Assert.That(performance.Input(GameKey.Up, true, chart.Length), Is.EqualTo(InputResult.Rejected));
            Assert.That(performance.Hash(), Is.EqualTo(hash));

            var done = Lab.Play(chart, Lab.Perfect(chart));
            Assert.That(done.Finished, Is.True);
            var finished = done.Hash();
            Assert.That(done.Input(GameKey.Up, true, chart.Length - 1), Is.EqualTo(InputResult.Rejected));
            done.AdvanceTo(chart.Length + 100000);
            Assert.That(done.Score.Strays, Is.EqualTo(0));
            Assert.That(done.Conductor.Delivered, Is.EqualTo(chart.Events.Count), "終わりの後に配るものはない");
            Assert.That(finished, Is.Not.EqualTo(0));
        }

        [Test]
        public void 設定の範囲外を拒否する()
        {
            Assert.DoesNotThrow(() => new RhythmRules().Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { GoodMs = 90 }.Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { FairMs = 201 }.Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { GoodMs = 0 }.Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { FairPoints = 100 }.Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { StrayPenalty = -1 }.Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { StrayPenalty = 101 }.Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { PassPercent = 85 }.Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { SuperbPercent = 101 }.Validate());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new RhythmRules { PassPercent = 0 }.Validate());
        }

        /// <summary>離す対象を試すときは、先に組の押す対象をちょうどで取っておく。</summary>
        private static void PressPartnerFirst(Performance performance, Target target)
        {
            if (target.Kind != TargetKind.Release) { return; }

            var press = performance.Chart.Targets[target.Partner];
            performance.Input(GameKey.Space, true, press.Sample);
        }

        [Test]
        public void 状態のハッシュは譜面と規則の指紋を含み_表示だけの違いは含めない()
        {
            var chart = Lab.Chart(GameKind.Pose);
            var looser = _rules.Clone();
            looser.GoodMs++;
            Assert.That(new Performance(chart, looser).Hash(), Is.Not.EqualTo(new Performance(chart, _rules).Hash()), "判定窓の違い");

            // 同じ種類・同じ対象の数で、対象の位置だけが違う譜面。
            var moved = Lab.Parse(Lab.PoseText.Replace("^...v...", "^.....v.", System.StringComparison.Ordinal));
            Assert.That(moved.Targets.Count, Is.EqualTo(chart.Targets.Count));
            Assert.That(new Performance(moved, _rules).Hash(), Is.Not.EqualTo(new Performance(chart, _rules).Hash()), "対象の位置の違い");

            // 題名は表示だけなので指紋に含めない。
            var renamed = Lab.Parse(Lab.PoseText.Replace("title 型", "title 別の名前", System.StringComparison.Ordinal));
            Assert.That(renamed.Fingerprint, Is.EqualTo(chart.Fingerprint));
            Assert.That(new Performance(renamed, _rules).Hash(), Is.EqualTo(new Performance(chart, _rules).Hash()));
        }

        [Test]
        public void 配信の遅れの一覧は書き換えられない()
        {
            var chart = Lab.Chart(GameKind.Pose);
            var performance = Lab.Play(chart, Lab.Perfect(chart));
            var lags = performance.Conductor.Lags;
            Assert.That(lags.Count, Is.EqualTo(chart.Events.Count));
            Assert.That(lags, Is.Not.InstanceOf<List<long>>());
            Assert.Throws<System.NotSupportedException>(() => ((IList<long>)lags).Clear());
            Assert.That(performance.Stats().LagCount, Is.EqualTo(chart.Events.Count));
        }
    }
}
