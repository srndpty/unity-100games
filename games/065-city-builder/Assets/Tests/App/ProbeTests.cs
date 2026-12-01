using System;
using System.Linq;
using System.Text;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 既定値を決めるための測定（明示実行だけ）。操縦役の方針ごとに、人口・資金・税収の推移と勝った月を出す。
    /// 実行：<c>dev test 065 -- --filter "FullyQualifiedName~ProbeTests"</c>（Explicit は名前で選ぶと走る）。
    /// </summary>
    [Explicit("測定")]
    public sealed class ProbeTests
    {
        [Test]
        public void StrategyTimeline()
        {
            var config = new CityConfig();
            var rules = CityRules.Create(config);
            var sb = new StringBuilder();
            foreach (var strategy in new[] { MayorStrategy.Balanced, MayorStrategy.NoPlant, MayorStrategy.ResidentialOnly })
            {
                sb.AppendLine($"== {strategy}");
                for (var seed = 1; seed <= 10; seed++)
                {
                    var line = new StringBuilder();
                    long minFunds = long.MaxValue;
                    var run = Mayor.PlayCore(rules, seed, strategy, onMonth: r =>
                    {
                        minFunds = Math.Min(minFunds, r.Funds);
                        if (r.Month % 12 == 0) { line.Append($" {r.Month / 12}年:人口{r.Population}/資金{r.Funds}/税{r.History[r.History.Count - 1].Tax}/発電{r.Connectivity.Plants}"); }
                    });
                    sb.AppendLine($"シード {seed}：{run.Result} {run.Month} か月 人口 {run.Population} 最低資金 {minFunds} 区画 {run.Connectivity.Zones}{line}");
                }
            }

            TestContext.Out.WriteLine(sb.ToString());
        }

        [Test]
        public void FirstYearsDetail()
        {
            var rules = CityRules.Create(new CityConfig());
            var sb = new StringBuilder();
            Mayor.PlayCore(rules, 1, MayorStrategy.Balanced, onMonth: r =>
            {
                var h = r.History[r.History.Count - 1];
                if (r.Month <= 36 || r.Month % 6 == 0)
                {
                    sb.AppendLine($"{r.Month,3} 月 人口 {r.Population,5} 仕事 {r.Jobs,5} 資金 {r.Funds,7} 税 {h.Tax,5} 維持 {h.Upkeep,4} 建設 {h.Construction,5} 需要 R{h.Residential,5} C{h.Commercial,5} I{h.Industrial,5} 景気 {h.Economy,4} 区画 {h.ZoneCount,3} 通電 {h.PoweredZones,3}");
                }
            });
            TestContext.Out.WriteLine(sb.ToString());
        }
    }
}
