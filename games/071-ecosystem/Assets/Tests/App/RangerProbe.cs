using System.Text;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役の勝率と介入の数を測る（既定値と操縦役の閾値を決めるため）。自動では流さない。</summary>
    [Explicit]
    public sealed class RangerProbe
    {
        [Test]
        public void WinRate()
        {
            var sb = new StringBuilder();
            var won = 0;
            var passiveWon = 0;
            const int Seeds = 40;
            for (var seed = 1; seed <= Seeds; seed++)
            {
                var flow = Drive.Start(seed);
                var ranger = new Ranger();
                Drive.ToEnd(flow, ranger);
                var eco = flow.Eco!;
                if (eco.Outcome == Outcome.Won) { won++; }
                sb.AppendLine($"seed {seed,2}: {eco.Outcome} day {eco.Day,2} accepted {ranger.Accepted} clean {ranger.Clean} herb {eco.HerbivoreCount} carn {eco.CarnivoreCount} {string.Join(" / ", ranger.Failures)}");

                var passive = Drive.Start(seed);
                Drive.ToEnd(passive, new Ranger { Passive = true });
                if (passive.Eco!.Outcome == Outcome.Won) { passiveWon++; }
            }

            sb.AppendLine($"ranger won {won}/{Seeds}, passive won {passiveWon}/{Seeds}");
            TestContext.WriteLine(sb.ToString());
        }
    }
}
