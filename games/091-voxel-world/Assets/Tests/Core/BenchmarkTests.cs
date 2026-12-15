using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// メッシュ生成時間の測定（完了判定「メッシュ生成時間を記録」）。
    /// 重いので Explicit。結果は TestContext に出し、README と evidence に転記する。
    /// </summary>
    public sealed class BenchmarkTests
    {
        [Test]
        [Explicit("測定用。CI では走らせない")]
        public void MeshGenerationTime()
        {
            var world = TerrainGenerator.Generate(2026);
            // 温める。
            ChunkMesher.CountAllFaces(world);
            var allTimes = new List<double>();
            for (var i = 0; i < 20; i++)
            {
                var watch = Stopwatch.StartNew();
                var faces = ChunkMesher.CountAllFaces(world);
                watch.Stop();
                allTimes.Add(watch.Elapsed.TotalMilliseconds);
                Assert.That(faces, Is.GreaterThan(0));
            }

            var chunk = new ChunkCoord(1, 0, 1);
            var chunkTimes = new List<double>();
            for (var i = 0; i < 100; i++)
            {
                var watch = Stopwatch.StartNew();
                ChunkMesher.Build(world, chunk);
                watch.Stop();
                chunkTimes.Add(watch.Elapsed.TotalMilliseconds);
            }

            TestContext.Out.WriteLine($"all chunks (32): p50={Percentile(allTimes, 50):F2}ms p95={Percentile(allTimes, 95):F2}ms");
            TestContext.Out.WriteLine($"one chunk: p50={Percentile(chunkTimes, 50):F3}ms p95={Percentile(chunkTimes, 95):F3}ms");
            TestContext.Out.WriteLine($"faces={ChunkMesher.CountAllFaces(world)}");
        }

        private static double Percentile(List<double> values, int percent)
        {
            values.Sort();
            var index = (int)Math.Ceiling((percent / 100.0) * values.Count) - 1;
            return values[Math.Max(0, Math.Min(values.Count - 1, index))];
        }
    }
}
