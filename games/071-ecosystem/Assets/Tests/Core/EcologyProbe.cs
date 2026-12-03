using System;
using System.Text;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// 既定値を決めるための測定（061 の型）。介入なしで多数のシードを回し、日ごとの個体数・極大の数・絶滅の日を出す。
    /// 自動では流さない（<c>dotnet test --filter EcologyProbe</c>）。
    /// </summary>
    [Explicit]
    public sealed class EcologyProbe
    {
        [Test]
        public void DailySeries()
        {
            var config = new EcoConfig();
            var eco = Ecosystem.Create(config, EcoSetup.Default(config, 1).WithSeed(1));
            var sb = new StringBuilder();
            while (!eco.IsFinished)
            {
                eco.Step();
                if (eco.Tick % config.DayTicks == 0)
                {
                    var s = eco.Log.Last;
                    sb.AppendLine($"day {eco.Tick / config.DayTicks,3}: herb {s.Herbivores,4} carn {s.Carnivores,3} grass {s.GrassTotal,6} cells {s.GrassCells,4}");
                }
            }

            sb.AppendLine($"outcome {eco.Outcome} at {eco.FinishedAt}");
            TestContext.WriteLine(sb.ToString());
        }

        [Test]
        public void Summary()
        {
            var config = new EcoConfig();
            var sb = new StringBuilder();
            var won = 0;
            for (var seed = 1; seed <= 40; seed++)
            {
                var eco = Ecosystem.Create(config, EcoSetup.Default(config, seed));
                Lab.Run(eco, (int)eco.EndTick);
                var peaks = Peaks(eco, Species.Herbivore);
                var carnPeaks = Peaks(eco, Species.Carnivore);
                if (eco.Outcome == Outcome.Won) { won++; }
                sb.AppendLine($"seed {seed,2}: {eco.Outcome} day {eco.Day,3} herbPeaks {peaks} carnPeaks {carnPeaks} herb {eco.HerbivoreCount} carn {eco.CarnivoreCount}");
            }

            sb.AppendLine($"won {won}/40");
            TestContext.WriteLine(sb.ToString());
        }

        [Test]
        public void Sweep()
        {
            var sb = new StringBuilder();
            foreach (var metab in new[] { 3, 4, 5 })
            {
                foreach (var flee in new[] { 500, 700, 850 })
                {
                    foreach (var hunt in new[] { 200, 300, 400 })
                    {
                        var config = new EcoConfig { FleePermille = flee, HuntPermille = hunt };
                        config.Carnivore.Metabolism = metab;
                        var won = 0;
                        var days = 0;
                        var peaks = 0;
                        const int Seeds = 16;
                        for (var seed = 1; seed <= Seeds; seed++)
                        {
                            var eco = Ecosystem.Create(config, EcoSetup.Default(config, seed));
                            Lab.Run(eco, (int)eco.EndTick);
                            if (eco.Outcome == Outcome.Won) { won++; }
                            days += eco.Day;
                            peaks += Peaks(eco, Species.Herbivore);
                        }

                        sb.AppendLine($"metab {metab} flee {flee} hunt {hunt}: won {won}/{Seeds} days {days / (double)Seeds:F1} herbPeaks {peaks / (double)Seeds:F1}");
                    }
                }
            }

            TestContext.WriteLine(sb.ToString());
        }

        /// <summary>日ごとの平均の系列の極大の数（前後 2 日より大きく、振幅が平均の 2 割以上）。Playability と同じ数え方にする。</summary>
        internal static int Peaks(Ecosystem eco, Species species)
        {
            var day = eco.Config.DayTicks;
            var samples = eco.Log.Samples;
            var days = (samples.Count - 1) / day;
            var avg = new double[days];
            for (var d = 0; d < days; d++)
            {
                double sum = 0;
                for (var i = 1; i <= day; i++) { sum += samples[(d * day) + i].CountOf(species); }
                avg[d] = sum / day;
            }

            var peaks = 0;
            for (var d = 2; d < days - 2; d++)
            {
                var v = avg[d];
                if (v > avg[d - 1] && v >= avg[d + 1] && v > avg[d - 2] && v >= avg[d + 2])
                {
                    var low = Math.Min(Min(avg, d - 6, d), Min(avg, d, d + 6));
                    if (v - low >= v * 0.2) { peaks++; }
                }
            }

            return peaks;
        }

        private static double Min(double[] a, int from, int to)
        {
            var m = double.MaxValue;
            for (var i = Math.Max(0, from); i <= Math.Min(a.Length - 1, to); i++) { m = Math.Min(m, a[i]); }
            return m;
        }
    }
}
