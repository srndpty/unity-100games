using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>既定値を決める測定（手で流す）。操縦役（人の席）と CPU の通しで、打席の結果の分布と得点を出す。</summary>
    [Explicit("測定用")]
    public sealed class BallProbe
    {
        [Test]
        public void Distribution()
        {
            const int Games = 60;
            var config = new BallConfig();
            var flow = new FlowConfig();
            var tally = new int[(int)PlateResult.HomeRun + 1];
            int wins = 0, losses = 0, draws = 0, runsHuman = 0, runsCpu = 0;
            long frames = 0;
            for (var seed = 1; seed <= Games; seed++)
            {
                var result = Playability.Play(config, flow, seed);
                Assert.That(result.Clean, Is.True, result.ToString());
                Assert.That(result.Finished, Is.True, result.ToString());
                for (var r = 0; r < tally.Length; r++) { tally[r] += result.Tally[r]; }
                runsHuman += result.Runs[0];
                runsCpu += result.Runs[1];
                frames += result.Frames;
                if (result.Winner == GameWinner.Visitors) { wins++; }
                else if (result.Winner == GameWinner.Home) { losses++; }
                else { draws++; }
            }

            var total = tally.Sum();
            for (var r = 0; r < tally.Length; r++) { TestContext.WriteLine($"{(PlateResult)r}: {tally[r]} ({tally[r] * 100.0 / total:F1}%)"); }
            TestContext.WriteLine($"打席 {total}、1 試合の得点 人 {runsHuman / (double)Games:F2} CPU {runsCpu / (double)Games:F2}、勝 {wins} 負 {losses} 分 {draws}、1 試合 {frames / (double)Games / 60:F0} 秒");
        }
    }
}
