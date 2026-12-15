using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>同期誤差の計測・音ずれ補正・音の合成・再現性。</summary>
    public sealed class SyncTests
    {
        [Test]
        public void 打鍵のずれの平均_中央値_標準偏差_早い遅いを数える()
        {
            var chart = Lab.Chart(GameKind.Mimic);
            var offsets = new[] { 10, -20, 30, 50, -60 };
            var inputs = chart.Targets.Take(5).Select((t, i) => new Lab.Press(GameKey.Space, true, t.Sample + Clock.Ms(offsets[i])));
            var stats = Lab.Play(chart, inputs).Stats();

            var deltas = offsets.Select(o => (double)Clock.Ms(o)).ToArray();
            var mean = deltas.Average();
            var deviation = Math.Sqrt(deltas.Select(d => (d - mean) * (d - mean)).Average());
            Assert.That(stats.Count, Is.EqualTo(5));
            Assert.That(stats.Mean, Is.EqualTo(96));
            Assert.That(stats.Median, Is.EqualTo(480));
            Assert.That(stats.Deviation, Is.EqualTo((long)Math.Floor(deviation)));
            Assert.That(stats.Fast, Is.EqualTo(1));
            Assert.That(stats.Slow, Is.EqualTo(1));
        }

        [Test]
        public void 中央値は偶数個なら中央の2つの平均_標本がなければ0()
        {
            var chart = Lab.Chart(GameKind.Pose);
            var offsets = new[] { 1, 3, -2, 8 };
            var stats = Lab.Play(chart, chart.Targets.Select((t, i) => new Lab.Press(Lab.KeyOf(t.Kind), true, t.Sample + Clock.Ms(offsets[i])))).Stats();
            Assert.That(stats.Median, Is.EqualTo(Clock.Ms(2)));
            var none = Lab.Play(chart, Array.Empty<Lab.Press>()).Stats();
            Assert.That((none.Count, none.Mean, none.Median, none.Deviation), Is.EqualTo((0, 0L, 0L, 0L)));
        }

        [Test]
        public void 配信の遅れの最大と95パーセンタイル()
        {
            var chart = Lab.Chart(GameKind.Pose);
            var performance = new Performance(chart, new RhythmRules());
            for (long p = 0; p <= chart.Length; p += 800) { performance.AdvanceTo(p); }
            performance.AdvanceTo(chart.Length);
            var stats = performance.Stats();
            Assert.That(stats.LagCount, Is.EqualTo(chart.Events.Count));
            Assert.That(stats.MaxLag, Is.LessThan(800));
            Assert.That(stats.P95Lag, Is.LessThanOrEqualTo(stats.MaxLag));
            var sorted = performance.Conductor.Lags.OrderBy(l => l).ToArray();
            Assert.That(stats.P95Lag, Is.EqualTo(sorted[(int)Math.Ceiling(sorted.Length * 0.95) - 1]));
        }

        [Test]
        public void 補正値は1ms単位で範囲に収め_測った中央値を5ms刻みで足す()
        {
            Assert.That(Calibration.ValidOffset(-200) && Calibration.ValidOffset(300) && Calibration.ValidOffset(0) && Calibration.ValidOffset(3), Is.True);
            Assert.That(Calibration.ValidOffset(-201) || Calibration.ValidOffset(301), Is.False);
            Assert.That(Calibration.Suggest(47, Clock.Ms(10)), Is.EqualTo(57));
            Assert.That(Calibration.Suggest(0, Clock.Ms(10)), Is.EqualTo(10));
            Assert.That(Calibration.Suggest(0, 120), Is.EqualTo(5), "2.5 ms は 0 から遠い方へ丸める");
            Assert.That(Calibration.Suggest(0, -120), Is.EqualTo(-5));
            Assert.That(Calibration.Suggest(0, 119), Is.EqualTo(0));
            Assert.That(Calibration.Suggest(20, Clock.Ms(-37)), Is.EqualTo(-15));
            Assert.That(Calibration.Suggest(290, Clock.Ms(100)), Is.EqualTo(300));
            Assert.That(Calibration.Suggest(-150, long.MinValue / 2), Is.EqualTo(-200));
            Assert.Throws<ArgumentOutOfRangeException>(() => Calibration.Suggest(301, 0));
        }

        [Test]
        public void 合成した音は曲の長さで_休止の小節は無音_1を超えない()
        {
            foreach (var chart in Lab.Book.Charts)
            {
                var pcm = Synth.Render(chart);
                Assert.That(pcm.LongLength, Is.EqualTo(chart.Length), chart.Kind.ToString());
                Assert.That(pcm.Max(v => Math.Abs(v)), Is.LessThan(1f));
                Assert.That(pcm.Skip(10).Take(100).Any(v => v != 0f), Is.True, "最初の拍が鳴る");
            }

            var offbeat = Lab.Chart(GameKind.Offbeat);
            var audio = Synth.Render(offbeat);
            var (from, to) = (offbeat.SampleAt(2 * 16), offbeat.SampleAt(3 * 16));
            Assert.That(audio.Skip((int)from).Take((int)(to - from)).All(v => v == 0f), Is.True, "休止の小節は無音");
            Assert.That(audio.Skip((int)to).Take(100).Any(v => v != 0f), Is.True, "休止の後の拍は鳴る");
        }

        [Test]
        public void 合図の高さは左右と向きで違う()
        {
            Assert.That(Synth.CuePitch(GameKind.Side, TargetKind.Left), Is.LessThan(Synth.CuePitch(GameKind.Side, TargetKind.Right)));
            var poses = new[] { TargetKind.Up, TargetKind.Down, TargetKind.PoseLeft, TargetKind.PoseRight }.Select(k => Synth.CuePitch(GameKind.Pose, k));
            Assert.That(poses.Distinct().Count(), Is.EqualTo(4));
        }

        [Test]
        public void 決まった入力の演奏のハッシュは固定値で_MonoとNETで一致する()
        {
            // 譜面に乱数はない。ずれを含む決まった入力の 5 種の演奏のハッシュをまとめ、両環境で同じ値になることを照合する。
            var hash = TileMotion.StateHash.Start();
            foreach (var chart in Lab.Book.Charts)
            {
                var inputs = Lab.Perfect(chart).Select((p, i) => new Lab.Press(p.Key, p.Down, p.Sample + Clock.Ms(((i * 37) % 120) - 60))).ToList();
                var performance = Lab.Play(chart, inputs);
                hash.Mix(performance.Hash());
                hash.Mix(performance.Score.Percent);
            }

            Assert.That(hash.Value, Is.EqualTo(0x4B473C36u));
        }
        [Test]
        public void 譜面どおりの打鍵音は対象の時刻からだけ足され_ほかは変わらない()
        {
            foreach (var kind in new[] { GameKind.Mimic, GameKind.Hold, GameKind.Side, GameKind.Pose, GameKind.Offbeat })
            {
                var chart = Lab.Chart(kind);
                var plain = Synth.Render(chart);
                var hits = Synth.Render(chart, hits: true);
                Assert.That(hits.Length, Is.EqualTo(plain.Length));
                var inHit = new bool[plain.Length];
                foreach (var target in chart.Targets)
                {
                    for (var i = target.Sample; i < Math.Min(plain.Length, target.Sample + Clock.Ms(40)); i++) { inHit[i] = true; }
                    var energy = 0.0;
                    for (var i = target.Sample; i < target.Sample + Clock.Ms(10); i++) { energy += Math.Abs(hits[i] - plain[i]); }
                    Assert.That(energy, Is.GreaterThan(1.0), $"{kind} の {target.Index} 番目の対象の時刻に鳴る");
                }

                for (var i = 0; i < plain.Length; i++)
                {
                    if (!inHit[i]) { Assert.That(hits[i], Is.EqualTo(plain[i]), $"{kind} の {i}"); }
                }

                Assert.That(hits.Max(Math.Abs), Is.LessThan(1f), "重なっても割れない");
            }

            Assert.That(Synth.HitPitch(TargetKind.Left), Is.LessThan(Synth.HitPitch(TargetKind.Right)));
        }
    }
}
