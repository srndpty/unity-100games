#nullable enable
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Unity.EditorTests
{
    /// <summary>グラフの間引き（<see cref="GraphSampling"/>、レビュー P2-4）：描く点が表示の幅に比例し、山と谷を残し、既定の長さでは全点を描く。</summary>
    public sealed class GraphSamplingTests
    {
        private static List<Sample> Series(int ticks, System.Func<int, int> herbivores)
        {
            var list = new List<Sample>();
            for (var t = 0; t <= ticks; t++) { list.Add(new Sample(t, herbivores(t), 0, t * 3L, 0)); }
            return list;
        }

        [Test]
        public void DefaultLengthDrawsEveryPoint()
        {
            var samples = Series(960, t => t % 37);
            var drawn = new List<int>();
            GraphSampling.Select(samples, samples.Count, 960, 520, Species.Herbivore, drawn);
            Assert.That(drawn.Count, Is.EqualTo(samples.Count));
        }

        [Test]
        public void LongSeriesIsBoundedByTheWidthAndKeepsExtremes()
        {
            // 100 万 Tick のうち、1 Tick だけの山と 1 Tick だけの谷
            const int Ticks = 1_000_000;
            var samples = Series(Ticks, t => t == 123_457 ? 900 : t == 876_543 ? 0 : 400 + (t % 7));
            var drawn = new List<int>();
            const int Columns = 500;
            GraphSampling.Select(samples, samples.Count, Ticks, Columns, Species.Herbivore, drawn);
            Assert.That(drawn.Count, Is.LessThanOrEqualTo((4 * Columns) + 1));
            Assert.That(drawn, Does.Contain(123_457), "山を残す");
            Assert.That(drawn, Does.Contain(876_543), "谷を残す");
            Assert.That(drawn[0], Is.Zero);
            Assert.That(drawn[drawn.Count - 1], Is.EqualTo(Ticks), "最後の点");
            for (var i = 1; i < drawn.Count; i++) { Assert.That(drawn[i], Is.GreaterThan(drawn[i - 1]), "時刻の順"); }

            // 草は総量で比べる
            GraphSampling.Select(samples, samples.Count, Ticks, Columns, Species.Grass, drawn);
            Assert.That(drawn.Count, Is.LessThanOrEqualTo((4 * Columns) + 1));
            Assert.That(GraphSampling.ValueOf(samples[10], Species.Grass), Is.EqualTo(30));
        }

        [Test]
        public void OnlyTheRecordedPrefixIsDrawn()
        {
            var samples = Series(960, t => t);
            var drawn = new List<int>();
            GraphSampling.Select(samples, 100, 960, 50, Species.Herbivore, drawn);
            Assert.That(drawn[drawn.Count - 1], Is.EqualTo(99));
            GraphSampling.Select(samples, 0, 960, 50, Species.Herbivore, drawn);
            Assert.That(drawn, Is.Empty);
        }
    }
}
