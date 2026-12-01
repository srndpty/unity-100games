using System;
using System.Collections.Generic;
using System.Linq;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る道具と、乱択の通し・不変条件の検査。</summary>
    internal static class Lab
    {
        /// <summary>入口の行（固定マップの 13 行目）。</summary>
        public const int EntranceY = 11;

        public static CityRules Rules(Action<CityConfig>? tweak = null)
        {
            var c = new CityConfig();
            tweak?.Invoke(c);
            return CityRules.Create(c);
        }

        /// <summary>必ず育つ規則（成長 100%、衰退なし、需要が大きい）。</summary>
        public static CityRules Eager(Action<CityConfig>? tweak = null) => Rules(c =>
        {
            c.GrowthPercent = 100;
            c.DecayPercent = 0;
            c.DeclinePercent = 0;
            c.BaseResidents = 100_000;
            c.BaseIndustry = 100_000;
            c.EconomyStep = 0;
            c.StartFunds = 1_000_000;
            tweak?.Invoke(c);
        });

        public static Vec2i P(int x, int y) => new(x, y);

        public static void Ok(Outcome o, string what = "")
        {
            Assert.That(o.Accepted, Is.True, $"{what}：{o}");
        }

        /// <summary>
        /// 入口から右へ道路（x 0〜10、入口の行）、その上の行に住宅 x 1〜4・商業 x 5〜6・工業 x 7〜8、住宅の上に発電所（x 1〜2）。
        /// 区画は並んで電気を伝える。<paramref name="plant"/> が false なら発電所を置かない。
        /// </summary>
        public static CityRun Starter(CityRules rules, int seed = 7, bool plant = true)
        {
            var run = new CityRun(rules, seed);
            Ok(run.Build(BuildTool.Road, P(1, EntranceY), P(10, EntranceY)), "道路");
            Ok(run.Build(BuildTool.Residential, P(1, EntranceY + 1), P(4, EntranceY + 1)), "住宅");
            Ok(run.Build(BuildTool.Commercial, P(5, EntranceY + 1), P(6, EntranceY + 1)), "商業");
            Ok(run.Build(BuildTool.Industrial, P(7, EntranceY + 1), P(8, EntranceY + 1)), "工業");
            if (plant) { Ok(run.Build(BuildTool.Plant, P(1, EntranceY + 2), P(1, EntranceY + 2)), "発電所"); }
            return run;
        }

        /// <summary>月の境目まで進める（<paramref name="months"/> か月、終わったら止める）。</summary>
        public static void Months(CityRun run, int months)
        {
            for (var m = 0; m < months && !run.Finished; m++)
            {
                var target = run.Month + 1;
                while (run.Month < target && !run.Finished) { Ok(run.Tick(), "Tick"); }
            }
        }

        public static IEnumerable<int> ZoneTiles(CityRun run) =>
            Enumerable.Range(0, CityConfig.Width * CityConfig.Height).Where(i => run.Tile(i).IsZone);

        /// <summary>乱択の 1 命令（建設・撤去・Tick の混ぜ方）。</summary>
        public static void RandomStep(CityRun run, SeededRandom rng, Action<BuildTool, Vec2i, Vec2i, Outcome, long>? onBuild = null)
        {
            var roll = rng.Next(100);
            if (roll < 70)
            {
                for (var i = 0; i < 1 + rng.Next(20); i++) { run.Tick(); }
                return;
            }

            var tool = (BuildTool)rng.Next(7);
            var a = P(rng.Next(CityConfig.Width), rng.Next(CityConfig.Height));
            var size = tool is BuildTool.Road or BuildTool.Line ? 12 : 4;
            var b = P(Math.Max(0, Math.Min(CityConfig.Width - 1, a.X + rng.Range(-size, size))), Math.Max(0, Math.Min(CityConfig.Height - 1, a.Y + rng.Range(-size, size))));

            // 道路は入口から伸ばすことが多い（街がつながる）
            if (tool == BuildTool.Road && rng.Next(3) == 0) { a = P(0, EntranceY); }
            var before = run.Funds;
            var o = run.Build(tool, a, b);
            onBuild?.Invoke(tool, a, b, o, before);
        }

        /// <summary>月報の保存則と、直前の月との連続性。</summary>
        public static void AssertConservation(CityRun run)
        {
            MonthReport? prev = null;
            foreach (var r in run.History)
            {
                Assert.That(r.PopulationEnd, Is.EqualTo(r.PopulationStart + r.PopulationIn - r.PopulationOut), $"{r.Month} 月：人口 ＝ 月初 ＋ 増 − 減");
                Assert.That(r.FundsEnd, Is.EqualTo(r.FundsStart + r.Tax - r.Upkeep - r.Construction), $"{r.Month} 月：資金 ＝ 月初 ＋ 税 − 維持費 − 建設費");
                if (prev is { } p)
                {
                    Assert.That(r.FundsStart, Is.EqualTo(p.FundsEnd), $"{r.Month} 月：月初の資金 ＝ 前月末");
                    Assert.That(r.PopulationStart, Is.EqualTo(p.PopulationEnd), $"{r.Month} 月：月初の人口 ＝ 前月末");
                    Assert.That(r.Month, Is.EqualTo(p.Month + 1));
                }

                prev = r;
            }
        }

        /// <summary>今の人口・税が区画ごとの値の和（最後の月の境目の直後に呼ぶ）。</summary>
        public static void AssertTotalsAtMonthEnd(CityRun run)
        {
            var r = run.History[run.History.Count - 1];
            var residents = ZoneTiles(run).Where(i => run.Tile(i).Facility == Facility.Residential).Sum(i => run.Rules.Residents(run.Tile(i).Level));
            Assert.That(r.PopulationEnd, Is.EqualTo(residents), "人口 ＝ 住宅の住人の和");
            Assert.That(run.Population, Is.EqualTo(residents));
            var perTile = Enumerable.Range(0, CityConfig.Width * CityConfig.Height).Sum(i => run.TaxOf(i));
            Assert.That(r.Tax, Is.EqualTo(perTile), "税収 ＝ 区画ごとの税の和");
            var jobs = run.Jobs;
            var expected = (residents * run.Rules.ResidentTax) + (Math.Min(residents, jobs) * run.Rules.JobTax);
            Assert.That(r.Tax, Is.EqualTo(expected), "税収 ＝ 住人 × 住宅の税 ＋ 埋まった仕事 × 商工の税");
        }
    }
}
