#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.Unity
{
    /// <summary>
    /// 個体数のグラフに描く点を、表示の列（ほぼ 1 ピクセル）ごとに最初・最小・最大・最後の 4 点まで減らす（M4 の間引き）。
    /// Core の統計は全点を持ったまま（再現の照合に使う）、描画だけが表示の幅に比例する。列ごとの最小・最大を残すので、
    /// 単純な間引きと違って山や急な減少が消えない。1 列に 4 点以下なら全点を描く（既定の 40 日 × 24 Tick では間引かない）。
    /// </summary>
    public static class GraphSampling
    {
        /// <summary>
        /// 系列の先頭 <paramref name="count"/> 点のうち描く点の番号を時刻の順に <paramref name="into"/> へ入れる。
        /// 列は Tick 0〜<paramref name="endTick"/> を <paramref name="columns"/> 等分したもの。
        /// </summary>
        public static void Select(IReadOnlyList<Sample> samples, int count, long endTick, int columns, Species species, List<int> into)
        {
            if (samples == null) { throw new ArgumentNullException(nameof(samples)); }
            if (into == null) { throw new ArgumentNullException(nameof(into)); }
            into.Clear();
            count = Math.Min(count, samples.Count);
            if (count <= 0) { return; }
            columns = Math.Max(1, columns);
            var end = Math.Max(1, endTick);
            var start = 0;
            while (start < count)
            {
                var column = Column(samples[start].Tick, end, columns);
                var stop = start + 1;
                var lo = start;
                var hi = start;
                while (stop < count && Column(samples[stop].Tick, end, columns) == column)
                {
                    var v = ValueOf(samples[stop], species);
                    if (v < ValueOf(samples[lo], species)) { lo = stop; }
                    if (v > ValueOf(samples[hi], species)) { hi = stop; }
                    stop++;
                }

                if (stop - start <= 4)
                {
                    for (var i = start; i < stop; i++) { into.Add(i); }
                }
                else
                {
                    Add(into, start);
                    Add(into, Math.Min(lo, hi));
                    Add(into, Math.Max(lo, hi));
                    Add(into, stop - 1);
                }

                start = stop;
            }
        }

        /// <summary>グラフに描く値（草は総量、動物は頭数）。</summary>
        public static long ValueOf(Sample s, Species species) => species == Species.Grass ? s.GrassTotal : s.CountOf(species);

        private static long Column(long tick, long end, int columns) => Math.Min(columns - 1, Math.Max(0, tick) * columns / end);

        private static void Add(List<int> into, int index)
        {
            if (into.Count == 0 || into[into.Count - 1] != index) { into.Add(index); }
        }
    }
}
