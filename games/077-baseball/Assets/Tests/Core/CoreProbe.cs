using System.Text;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>測定（<see cref="ExplicitAttribute"/>、ふだんは流さない）：乱数の操作で多数の試合を通し、打席の結果と得点の分布を出す。</summary>
    public sealed class CoreProbe
    {
        [Explicit("測定")]
        [TestCase(150, 5)]
        [TestCase(60, 2)]
        public void PlateResultDistribution(int aimNoise, int timingSpread)
        {
            var totals = new long[(int)PlateResult.HomeRun + 1];
            var kinds = new long[3];
            long runs = 0, plates = 0, ticks = 0;
            const int Games = 200;
            for (var seed = 1; seed <= Games; seed++)
            {
                var game = TestKit.Game(seed);
                TestKit.PlayOut(game, seed, aimNoise: aimNoise, timingSpread: timingSpread, check: g =>
                {
                    ticks++;
                    foreach (var e in g.Events)
                    {
                        if (e.Kind == GameEventKind.Contact) { kinds[e.Value]++; }
                    }
                });
                for (var t = 0; t < 2; t++)
                {
                    runs += game.Runs(t);
                    for (var r = PlateResult.Strikeout; r <= PlateResult.HomeRun; r++)
                    {
                        totals[(int)r] += game.Tally(t, r);
                        plates += game.Tally(t, r);
                    }
                }
            }

            var text = new StringBuilder();
            text.AppendLine($"{Games} 試合 打席 {plates} 得点/試合 {runs / (double)Games:F2} Tick/試合 {ticks / Games}");
            for (var r = PlateResult.Strikeout; r <= PlateResult.HomeRun; r++) { text.AppendLine($"{r}: {totals[(int)r]} ({100.0 * totals[(int)r] / plates:F1}%)"); }
            text.AppendLine($"打球 ゴロ {kinds[0]} ライナー {kinds[1]} フライ {kinds[2]}");
            TestContext.WriteLine(text.ToString());
        }
    }
}
