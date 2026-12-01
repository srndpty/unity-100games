using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>既定値を決めるための測定（手で流す）。方針ごとの 7 日の利益を 20 シードで比べる。</summary>
    public sealed class ProbeTests
    {
        [Test]
        [Explicit("測定")]
        public void StrategyProfits()
        {
            Probe(new ShopConfig());
        }

        internal static void Probe(ShopConfig config)
        {
            foreach (var s in new[] { Strategy.Fair(), Strategy.Greedy(), Strategy.Cheap() })
            {
                var profits = Enumerable.Range(1, 20).Select(seed =>
                {
                    var r = Playability.Play(config, seed, s);
                    Assert.That(r.Failures, Is.Empty, string.Join("\n", r.Failures.Take(5)));
                    return r.Run;
                }).ToList();
                var p = profits.Select(x => x.Profit).ToList();
                var sold = profits.Select(x => x.Stats.Sum(d => d.Sold)).Average();
                var walked = profits.Select(x => x.Stats.Sum(d => d.Walked)).Average();
                var browsed = profits.Select(x => x.Stats.Sum(d => d.Browsed)).Average();
                var visitors = profits.Select(x => x.Stats.Sum(d => d.Visitors)).Average();
                TestContext.WriteLine($"{s.Name}: " + string.Join(" ", p));
                TestContext.WriteLine($"{s.Name}: 平均 {p.Average():F0} 最小 {p.Min()} 最大 {p.Max()} ／ 客 {visitors:F1} 売れた {sold:F1} 決まらず {walked:F1} 見るだけ {browsed:F1}");
            }
        }
    }
}
