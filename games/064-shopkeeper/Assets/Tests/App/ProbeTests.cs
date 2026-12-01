using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>
    /// 既定値と規則を決めるための測定（手で流す）。方針ごとの 7 日の利益を同じシードで比べる。
    /// 総合（値札・交渉・在庫が全て違う）に加え、在庫を相場の方針に固定して値札だけ・交渉だけを変える対照実験と、
    /// 値札と交渉を固定して在庫の方針だけを変える実験を行う（P2-6）。
    /// </summary>
    public sealed class ProbeTests
    {
        public const int Seeds = 40;

        [Test]
        [Explicit("測定")]
        public void StrategyProfits()
        {
            var config = new ShopConfig();
            var fair = Strategy.Fair();

            Section("総合（値札・交渉・在庫が全て違う）");
            foreach (var s in Strategy.Baselines()) { Probe(config, s); }

            Section("A：在庫と交渉は相場、値札だけ変える");
            foreach (var tag in new[] { 70, 90, 110, 130, 150, 190 })
            {
                Probe(config, new Strategy { Name = $"値札 {tag}%", Tag = tag, StockFrom = fair });
            }

            Section("B：在庫と値札は相場、交渉だけ変える");
            Probe(config, new Strategy { Name = "値札で出して言い返しを全て受け入れる", AcceptPercent = 0, MinMarginPercent = 0, Split = 0, StockFrom = fair });
            Probe(config, Strategy.Fair().WithName("相場（間を取る）"));
            Probe(config, new Strategy { Name = "値引きしない", Split = 100, NeverAccept = true, StockFrom = fair });
            Probe(config, new Strategy { Name = "基準の 300% を出してから受け入れる", FirstOffer = ShopConfig.MaxOfferPercent, AcceptPercent = 0, MinMarginPercent = 0, Split = 100, StockFrom = fair });
            Probe(config, new Strategy { Name = "基準の 150% を出してから間を取る", FirstOffer = 150, StockFrom = fair });

            Section("C：値札と交渉は相場、在庫だけ変える");
            foreach (var stock in new[] { 1, 2, 3 })
            {
                Probe(config, new Strategy { Name = $"1 種 {stock} 個・品ごと", Stock = stock });
                Probe(config, new Strategy { Name = $"1 種 {stock} 個・集合で選ぶ", Stock = stock, Assortment = Assortment.BestSet });
            }
        }

        private static void Section(string title) => TestContext.WriteLine("\n## " + title);

        internal static List<long> Probe(ShopConfig config, Strategy s)
        {
            var runs = Enumerable.Range(1, Seeds).Select(seed =>
            {
                var r = Playability.Play(config, seed, s);
                Assert.That(Playability.Executed(r, seed), Is.Empty, string.Join("\n", Playability.Executed(r, seed)));
                return r.Run;
            }).ToList();
            var p = runs.Select(x => x.Profit).OrderBy(x => x).ToList();
            var goal = config.GoalProfit;
            var sold = runs.Select(x => x.Stats.Sum(d => d.Sold)).Average();
            var walked = runs.Select(x => x.Stats.Sum(d => d.Walked)).Average();
            var browsed = runs.Select(x => x.Stats.Sum(d => d.Browsed)).Average();
            var price = runs.Select(x => x.Ledger.Entries.Where(e => e.Kind == EntryKind.Sale).Select(e => (double)e.UnitPrice).DefaultIfEmpty(0).Average()).Average();
            TestContext.WriteLine(
                $"| {s.Name} | {p.Average():F0} | {p[0]} | {p[p.Count / 2]} | {p[p.Count - 1]} | {p.Count(x => x >= goal)}/{p.Count} | {sold:F1} | {walked:F1} | {browsed:F1} | {price:F0} |");
            return p;
        }
    }
}
