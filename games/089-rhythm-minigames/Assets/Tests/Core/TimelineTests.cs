using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：テンポ変更・休止でも拍がずれない。</summary>
    public sealed class TimelineTests
    {
        private static readonly int[] _bpms = { 60, 80, 90, 96, 100, 120, 125, 144, 150, 160, 180, 200 };

        [Test]
        public void 使えるBPMは1ステップのサンプル数が整数になるものだけ()
        {
            Assert.That(Clock.StepSamples(120), Is.EqualTo(6000));
            Assert.That(Clock.StepSamples(150), Is.EqualTo(4800));
            Assert.That(Clock.StepSamples(130), Is.EqualTo(0));
            Assert.That(Clock.StepSamples(59), Is.EqualTo(0));
            Assert.That(Clock.StepSamples(201), Is.EqualTo(0));
            foreach (var bpm in _bpms) { Assert.That(Clock.StepSamples(bpm) * bpm, Is.EqualTo(Clock.StepNumerator), bpm.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        }

        [Test]
        public void テンポを何十回変えても_全ての拍が1ステップずつ数えた参照と一致する()
        {
            var random = new Random(89);
            for (var round = 0; round < 20; round++)
            {
                var bars = 64;
                var changes = new List<TempoChange> { new(0, _bpms[random.Next(_bpms.Length)]) };
                for (var bar = 1; bar < bars; bar++)
                {
                    if (random.Next(2) == 0) { changes.Add(new TempoChange(bar, _bpms[random.Next(_bpms.Length)])); }
                }

                var map = new TempoMap(changes);

                // 参照：1 ステップずつ、その小節の BPM の秒数を有理数（分子 60、分母 BPM × 4）で足し、最後にだけサンプルへ直す。
                long numerator = 0;
                long denominator = 1;
                for (long step = 0; step <= (long)bars * Clock.StepsPerBar; step++)
                {
                    var expected = numerator * Clock.SampleRate / denominator;
                    Assert.That(numerator * Clock.SampleRate % denominator, Is.EqualTo(0));
                    Assert.That(map.SampleAt(step), Is.EqualTo(expected), $"round {round} step {step}");
                    var bpm = changes.Last(c => c.Bar * Clock.StepsPerBar <= step).Bpm;
                    var (n, d) = (60L, (long)bpm * Clock.StepsPerBeat);
                    numerator = (numerator * d) + (n * denominator);
                    denominator *= d;
                    var g = Gcd(numerator, denominator);
                    numerator /= g;
                    denominator /= g;
                }

                Assert.That(changes.Count, Is.GreaterThan(20));
            }
        }

        [Test]
        public void 休止を入れても拍の位置は休止のない譜面と同じ()
        {
            var plain = Lab.Parse(Lab.OffbeatText.Replace("rest 2 1\n", string.Empty, StringComparison.Ordinal));
            var rested = Lab.Chart(GameKind.Offbeat);
            Assert.That(rested.IsRest(2), Is.True);
            Assert.That(plain.IsRest(2), Is.False);
            Assert.That(Beats(rested), Is.EqualTo(Beats(plain)));
            Assert.That(rested.Targets.Select(t => t.Sample), Is.EqualTo(plain.Targets.Select(t => t.Sample)));
            Assert.That(rested.Length, Is.EqualTo(plain.Length));
            Assert.That(rested.Events.Count(e => e.Kind == TimelineKind.RestBegin), Is.EqualTo(1));
            Assert.That(rested.Events.Single(e => e.Kind == TimelineKind.RestEnd).Value, Is.EqualTo(3));
        }

        [Test]
        public void イベントはサンプル順で_同じ位置ではテンポ_小節_拍_合図の順()
        {
            foreach (var chart in Lab.Book.Charts)
            {
                var events = chart.Events;
                for (var i = 1; i < events.Count; i++)
                {
                    var (a, b) = (events[i - 1], events[i]);
                    Assert.That(a.Sample < b.Sample || (a.Sample == b.Sample && a.Kind <= b.Kind), Is.True, $"{chart.Kind} {a} {b}");
                }

                Assert.That(events[events.Count - 1].Kind, Is.EqualTo(TimelineKind.End));
                Assert.That(events[events.Count - 1].Sample, Is.EqualTo(chart.Length));
                Assert.That(events.Count(e => e.Kind == TimelineKind.Beat), Is.EqualTo(chart.Bars * 4));
                Assert.That(events.Count(e => e.Kind == TimelineKind.Cue), Is.EqualTo(chart.Cues.Count));
            }
        }

        [Test]
        public void 何回に分けて進めても_配る列は同じで重複も欠けもない()
        {
            var random = new Random(7);
            foreach (var chart in Lab.Book.Charts)
            {
                var whole = Deliver(chart, new[] { chart.Length });
                Assert.That(whole.Count, Is.EqualTo(chart.Events.Count));
                Assert.That(Deliver(chart, Split(chart.Length, 7)), Is.EqualTo(whole), $"{chart.Kind} 7 回");
                Assert.That(Deliver(chart, Every(chart.Length, 37)), Is.EqualTo(whole), $"{chart.Kind} 37 サンプルごと");
                Assert.That(Deliver(chart, Random(chart.Length, random)), Is.EqualTo(whole), $"{chart.Kind} 不規則");
            }
        }

        [Test]
        public void 位置を戻す呼び出しと同じ位置の呼び出しは何も配らない()
        {
            var chart = Lab.Chart(GameKind.Mimic);
            var conductor = new Conductor(chart);
            var recorder = new Lab.Recorder();
            conductor.Subscribe(recorder);
            var middle = chart.Length / 2;
            conductor.AdvanceTo(middle);
            var count = recorder.Log.Count;
            Assert.That(conductor.AdvanceTo(middle), Is.EqualTo(0));
            Assert.That(conductor.AdvanceTo(middle - 1000), Is.EqualTo(0));
            Assert.That(conductor.AdvanceTo(0), Is.EqualTo(0));
            Assert.That(recorder.Log.Count, Is.EqualTo(count));
            Assert.That(conductor.Position, Is.EqualTo(middle));
        }

        [Test]
        public void 一時停止で同じ位置に留まっても_再開後の拍の位置は変わらない()
        {
            // 一時停止の間は DSP 時刻が止まり、同じ位置を何度も渡す。止まった時間の長さは拍の位置に影響しない。
            var chart = Lab.Chart(GameKind.Offbeat);
            var paused = new List<long>();
            for (long p = 0; p <= chart.Length; p += 1000)
            {
                paused.Add(p);
                if (p == 96000) { paused.AddRange(Enumerable.Repeat(p, 500)); }
            }

            paused.Add(chart.Length);
            Assert.That(Deliver(chart, paused), Is.EqualTo(Deliver(chart, new[] { chart.Length })));
        }

        [Test]
        public void 配信の遅れは配った位置とイベントの位置の差()
        {
            var chart = Lab.Chart(GameKind.Pose);
            var conductor = new Conductor(chart);
            var step = Clock.StepSamples(96);
            conductor.AdvanceTo(step * 2);
            Assert.That(conductor.Lags, Is.EqualTo(new long[] { step * 2, step * 2, step * 2 }));
            conductor.AdvanceTo(step * 4);
            Assert.That(conductor.Lags[conductor.Lags.Count - 1], Is.EqualTo(0));
        }

        [Test]
        public void 演奏も分け方に依らず同じ判定とハッシュになる()
        {
            var random = new Random(3);
            foreach (var chart in Lab.Book.Charts)
            {
                var inputs = Lab.Perfect(chart, Clock.Ms(25));
                inputs.RemoveAt(1);
                var whole = Run(chart, inputs, new[] { chart.Length });
                Assert.That(Run(chart, inputs, Every(chart.Length, 997)), Is.EqualTo(whole), chart.Kind.ToString());
                Assert.That(Run(chart, inputs, Random(chart.Length, random)), Is.EqualTo(whole), chart.Kind.ToString());
            }
        }

        private static (uint, string) Run(Chart chart, List<Lab.Press> inputs, IEnumerable<long> frames)
        {
            var performance = new Performance(chart, new RhythmRules());
            var recorder = new Lab.Recorder();
            performance.Subscribe(recorder);
            var queue = new Queue<Lab.Press>(inputs.OrderBy(p => p.Sample));
            foreach (var frame in frames)
            {
                while (queue.Count > 0 && queue.Peek().Sample <= frame)
                {
                    var input = queue.Dequeue();
                    performance.Input(input.Key, input.Down, input.Sample);
                }

                performance.AdvanceTo(frame);
            }

            Assert.That(performance.Finished, Is.True);
            return (performance.Hash(), string.Join(",", recorder.Log));
        }

        private static List<string> Deliver(Chart chart, IEnumerable<long> positions)
        {
            var conductor = new Conductor(chart);
            var recorder = new Lab.Recorder();
            conductor.Subscribe(recorder);
            foreach (var position in positions) { conductor.AdvanceTo(position); }
            return recorder.Log;
        }

        private static long[] Beats(Chart chart) =>
            chart.Events.Where(e => e.Kind == TimelineKind.Beat).Select(e => e.Sample).ToArray();

        private static IEnumerable<long> Split(long length, int parts)
        {
            for (var i = 1; i <= parts; i++) { yield return length * i / parts; }
        }

        private static IEnumerable<long> Every(long length, long step)
        {
            for (long p = 0; p < length; p += step) { yield return p; }
            yield return length;
        }

        private static IEnumerable<long> Random(long length, Random random)
        {
            long p = 0;
            while (p < length)
            {
                yield return p;
                p += random.Next(1, 20000);
            }

            yield return length;
        }

        private static long Gcd(long a, long b)
        {
            while (b != 0) { (a, b) = (b, a % b); }
            return Math.Abs(a);
        }
    }
}
