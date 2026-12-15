using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>ずれ測定：単調なクリックの譜面と、押した位置から補正値を求める規則。</summary>
    public sealed class MeasureTests
    {
        private static readonly int[] _invalidClicks = { 0, 12, 15, 18, 30, 36, -4 };

        [TestCase(16)]
        [TestCase(24)]
        [TestCase(32)]
        public void 測定の譜面は1小節のカウントの後に4分音符が並び_最後の小節は休止(int clicks)
        {
            var chart = Calibration.MeasureChart(clicks);
            Assert.That(chart.Targets.Count, Is.EqualTo(clicks));
            Assert.That(chart.Bars, Is.EqualTo((clicks / 4) + 2));
            Assert.That(chart.Title, Is.EqualTo(Calibration.MeasureTitle));
            Assert.That(chart.Cues, Is.Empty);
            var step = Clock.StepSamples(Calibration.MeasureBpm) * (long)Clock.StepsPerBeat;
            for (var i = 0; i < clicks; i++)
            {
                Assert.That(chart.Targets[i].Kind, Is.EqualTo(TargetKind.Tap));
                Assert.That(chart.Targets[i].Step, Is.EqualTo(Clock.StepsPerBar + (i * Clock.StepsPerBeat)));
                Assert.That(chart.Targets[i].Sample, Is.EqualTo(chart.SampleAt(Clock.StepsPerBar) + (i * step)), "等間隔");
            }

            Assert.That(chart.IsRest(0), Is.False, "カウントの小節はクリックが鳴る");
            Assert.That(chart.IsRest(chart.Bars - 1), Is.True);
            Assert.That(Enumerable.Range(0, chart.Bars - 1).Any(chart.IsRest), Is.False);
        }

        [Test]
        public void クリックの数は16から32の4の倍数だけ()
        {
            foreach (var clicks in _invalidClicks)
            {
                Assert.That(Calibration.ValidClicks(clicks), Is.False, clicks.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Assert.Throws<ArgumentOutOfRangeException>(() => Calibration.MeasureChart(clicks));
            }
        }

        [TestCase(0, 0)]
        [TestCase(60, 60)]
        [TestCase(-37, -35)]
        [TestCase(62, 60)]
        [TestCase(63, 65)]
        [TestCase(-200, -200)]
        [TestCase(290, 290)]
        public void 一定に遅れて押すと_その遅れを5msに丸めた値が補正値になる(int lateMs, int expected)
        {
            var chart = Calibration.MeasureChart(24);
            var taps = chart.Targets.Select(t => t.Sample + Clock.Ms(lateMs)).ToList();
            var m = Calibration.Measure(chart, taps);
            Assert.That(m.Offset, Is.EqualTo(expected));
            Assert.That(m.Matched, Is.EqualTo(24));
            Assert.That(m.Clicks, Is.EqualTo(24));
            Assert.That(m.Taps, Is.EqualTo(24));
            Assert.That(m.Median, Is.EqualTo(Clock.Ms(lateMs)));
        }

        [Test]
        public void 範囲を超える遅れは範囲の端に収める()
        {
            // 1 拍は 600 ms なので、届く範囲（±300 ms 未満）の端の近くで押す。
            var chart = Calibration.MeasureChart(16);
            var taps = chart.Targets.Select(t => t.Sample + Clock.Ms(299)).ToList();
            Assert.That(Calibration.Measure(chart, taps).Offset, Is.EqualTo(Calibration.MaxOffsetMs));
            taps = chart.Targets.Select(t => t.Sample - Clock.Ms(299)).ToList();
            Assert.That(Calibration.Measure(chart, taps).Offset, Is.EqualTo(Calibration.MinOffsetMs));
        }

        [Test]
        public void クリックの間隔の半分ちょうど以上離れた押下は対応させない()
        {
            var chart = Calibration.MeasureChart(16);
            var half = (chart.Targets[1].Sample - chart.Targets[0].Sample + 1) / 2;
            var inside = chart.Targets.Select(t => t.Sample + half - 1).ToList();
            Assert.That(Calibration.Measure(chart, inside).Matched, Is.EqualTo(16));
            var outside = chart.Targets.Select(t => t.Sample + half).ToList();
            var m = Calibration.Measure(chart, outside);
            Assert.That(m.Matched, Is.EqualTo(0), "半分ちょうどはどちらのクリックにも対応させない");
            Assert.That(m.Offset, Is.Null);
        }

        [Test]
        public void 対応した押下が半数に満たなければ測れない()
        {
            var chart = Calibration.MeasureChart(16);
            var half = chart.Targets.Take(8).Select(t => t.Sample + Clock.Ms(40)).ToList();
            Assert.That(Calibration.Measure(chart, half).Offset, Is.EqualTo(40), "ちょうど半数なら測る");
            var fewer = half.Take(7).ToList();
            var m = Calibration.Measure(chart, fewer);
            Assert.That(m.Offset, Is.Null);
            Assert.That(m.Matched, Is.EqualTo(7));
            Assert.That(Calibration.Measure(chart, new List<long>()).Offset, Is.Null);
        }

        [Test]
        public void 余分な押下とカウントの小節の押下は_近い方だけが使われる()
        {
            var chart = Calibration.MeasureChart(16);
            var taps = new List<long>();
            foreach (var t in chart.Targets)
            {
                taps.Add(t.Sample + Clock.Ms(30));
                taps.Add(t.Sample + Clock.Ms(200));
            }

            for (var beat = 0; beat < 4; beat++) { taps.Add(chart.SampleAt(beat * Clock.StepsPerBeat)); }
            var m = Calibration.Measure(chart, taps);
            Assert.That(m.Offset, Is.EqualTo(30));
            Assert.That(m.Matched, Is.EqualTo(16));
            Assert.That(m.Taps, Is.EqualTo(36));
        }

        [Test]
        public void 偶数個の中央値は真ん中の2つの平均で_ばらついても中央値で決まる()
        {
            var chart = Calibration.MeasureChart(16);
            var lates = new[] { 80, 10, 70, 20, 60, 30, 50, 40 };
            var m = Calibration.Measure(chart, chart.Targets.Take(8).Select((t, i) => t.Sample + Clock.Ms(lates[i])).ToList());
            Assert.That(m.Median, Is.EqualTo(Clock.Ms(45)), "40 と 50 の平均");
            var outliers = new[] { -250, 250, 45, 45, 45, 45, 45, 45, 45, 45, 45, 45, 45, 45, 45, 45 };
            m = Calibration.Measure(chart, chart.Targets.Select((t, i) => t.Sample + Clock.Ms(outliers[i])).ToList());
            Assert.That(m.Median, Is.EqualTo(Clock.Ms(45)));
            Assert.That(m.Offset, Is.EqualTo(45));
        }
    }
}
