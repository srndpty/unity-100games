using System;
using System.Collections.Generic;
using System.Diagnostics;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class BenchmarkTests
    {
        [Test]
        [Explicit("性能計測。evidence に記録するときに手で流す")]
        public void UpdateTiming()
        {
            var run = new SandRun(new SandConfig(), 2026);
            run.Paint(128, 80, 7, Material.Fire);
            run.Paint(60, 110, 7, Material.Water);
            run.Paint(200, 110, 7, Material.Sand);
            for (var i = 0; i < 60; i++)
            {
                run.Step();
            }

            var times = new List<double>();
            for (var i = 0; i < 300; i++)
            {
                var sw = Stopwatch.StartNew();
                run.Step();
                sw.Stop();
                times.Add(sw.Elapsed.TotalMilliseconds);
            }

            times.Sort();
            TestContext.Out.WriteLine(
                $"cells={SandWorld.CellCount} tick ms p50={times[times.Count / 2]:F3} " +
                $"p95={times[(int)(times.Count * 0.95)]:F3} max={times[times.Count - 1]:F3}");
            Assert.That(times[times.Count / 2], Is.LessThan(16.0));
        }
    }
}
