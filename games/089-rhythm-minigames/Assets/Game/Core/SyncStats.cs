using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 同期誤差の計測。打鍵のずれ（取った対象の押した位置 − 対象の位置）と、
    /// イベントの配信の遅れ（配った位置 − イベントの位置）を集計する。値はサンプル。
    /// </summary>
    public sealed class SyncStats
    {
        private SyncStats(int count, long mean, long median, long deviation, int fast, int slow, long maxLag, long p95Lag, int lagCount)
        {
            Count = count;
            Mean = mean;
            Median = median;
            Deviation = deviation;
            Fast = fast;
            Slow = slow;
            MaxLag = maxLag;
            P95Lag = p95Lag;
            LagCount = lagCount;
        }

        /// <summary>取った対象の数（ずれの標本数）。</summary>
        public int Count { get; }

        /// <summary>ずれの平均（0 に向けて切り捨て）。標本がなければ 0。</summary>
        public long Mean { get; }

        /// <summary>ずれの中央値（偶数個なら中央の 2 つの平均を 0 に向けて切り捨て）。</summary>
        public long Median { get; }

        /// <summary>ずれの標準偏差（母集団、切り捨て）。</summary>
        public long Deviation { get; }

        /// <summary>可のうち早かった数・遅かった数。</summary>
        public int Fast { get; }

        public int Slow { get; }

        public long MaxLag { get; }

        /// <summary>配信の遅れの 95 パーセンタイル（最近接順位法）。</summary>
        public long P95Lag { get; }

        public int LagCount { get; }

        public static SyncStats Of(Scorecard score, int targets, IReadOnlyList<long> lags)
        {
            var deltas = new List<long>();
            var fast = 0;
            var slow = 0;
            for (var i = 0; i < targets; i++)
            {
                var grade = score.GradeOf(i);
                if (grade is not (Grade.Good or Grade.Fair)) { continue; }

                var delta = score.DeltaOf(i);
                deltas.Add(delta);
                if (grade == Grade.Fair && delta < 0) { fast++; }
                if (grade == Grade.Fair && delta > 0) { slow++; }
            }

            long mean = 0;
            long median = 0;
            long deviation = 0;
            if (deltas.Count > 0)
            {
                long sum = 0;
                foreach (var d in deltas) { sum += d; }
                mean = sum / deltas.Count;
                deltas.Sort();
                var middle = deltas.Count / 2;
                median = deltas.Count % 2 == 1 ? deltas[middle] : (deltas[middle - 1] + deltas[middle]) / 2;

                // 分散は整数で求めてから平方根を取る（Math.Sqrt は正しく丸めるので両環境で同じ値）。
                long squares = 0;
                var n = deltas.Count;
                foreach (var d in deltas)
                {
                    var x = (d * n) - sum;
                    squares += x * x;
                }

                deviation = (long)Math.Sqrt(squares / ((double)n * n * n));
            }

            var sorted = new List<long>(lags);
            sorted.Sort();
            var maxLag = sorted.Count == 0 ? 0 : sorted[sorted.Count - 1];
            var p95 = sorted.Count == 0 ? 0 : sorted[((sorted.Count * 95) + 99) / 100 - 1];
            return new SyncStats(deltas.Count, mean, median, deviation, fast, slow, maxLag, p95, sorted.Count);
        }
    }
}
