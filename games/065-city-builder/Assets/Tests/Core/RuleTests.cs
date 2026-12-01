using System.Collections.Generic;
using System.Linq;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>建設の規則・月の更新・需要・勝敗・再現性。</summary>
    public sealed class RuleTests
    {
        // ---- 建設 ----

        [Test]
        public void LinePathGoesHorizontalThenVertical()
        {
            var path = CityRun.LinePath(P(2, 3), P(5, 1)).ToArray();
            var expected = new[] { (2, 3), (3, 3), (4, 3), (5, 3), (5, 2), (5, 1) }.Select(t => CityRules.Index(t.Item1, t.Item2));
            Assert.That(path, Is.EqualTo(expected));
            Assert.That(CityRun.LinePath(P(4, 4), P(4, 4)).ToArray(), Is.EqualTo(new[] { CityRules.Index(4, 4) }));
            Assert.That(CityRun.LinePath(P(4, 4), P(4, 2)).ToArray(), Is.EqualTo(new[] { CityRules.Index(4, 4), CityRules.Index(4, 3), CityRules.Index(4, 2) }));
        }

        [Test]
        public void PlacementRules()
        {
            var run = new CityRun(Rules(), 1);
            Ok(run.Build(BuildTool.Road, P(3, 3), P(6, 3)));
            Ok(run.Build(BuildTool.Line, P(5, 3), P(5, 5)));
            Assert.That(run.Tile(5, 3).Facility, Is.EqualTo(Facility.RoadLine));
            Assert.That(run.Tile(5, 4).Facility, Is.EqualTo(Facility.Line));
            Ok(run.Build(BuildTool.Road, P(5, 4), P(5, 4)));
            Assert.That(run.Tile(5, 4).Facility, Is.EqualTo(Facility.RoadLine), "電線の上に道路を引くと電線つき道路");

            // 区画は空き地にだけ塗る（道路の上は飛ばし、費用も数えない）
            var plan = run.Plan(BuildTool.Residential, P(3, 2), P(6, 4));
            Assert.That(plan.Tiles.Count, Is.EqualTo(12 - 5));
            Assert.That(plan.Cost, Is.EqualTo(7L * run.Rules.ZoneCost));

            // 発電所は 4 マスとも空き地でなければ置けない
            Assert.That(run.Build(BuildTool.Plant, P(5, 5), P(5, 5)), Is.EqualTo(Outcome.Fail(Reject.NothingToBuild)));
            Assert.That(run.Build(BuildTool.Plant, P(CityConfig.Width - 1, 0), P(0, 0)), Is.EqualTo(Outcome.Fail(Reject.NothingToBuild)), "右端では 2 × 2 が入らない");
            Assert.That(run.Build(BuildTool.Plant, P(19, 23), P(19, 23)), Is.EqualTo(Outcome.Fail(Reject.NothingToBuild)), "水の上");
        }

        [Test]
        public void RejectedCommandsChangeNothing()
        {
            var run = Starter(Rules());
            var hash = run.StateHash();
            var cases = new List<(Outcome, Reject)>
            {
                (run.Build(BuildTool.Road, P(-1, 0), P(3, 3)), Reject.OutOfMap),
                (run.Build(BuildTool.Residential, P(0, 0), P(CityConfig.Width, 3)), Reject.OutOfMap),
                (run.Build(BuildTool.Residential, P(int.MaxValue, int.MinValue), P(int.MinValue, int.MaxValue)), Reject.OutOfMap),
                (run.Build((BuildTool)99, P(1, 1), P(1, 1)), Reject.BadTool),
                (run.Build(BuildTool.Road, P(1, EntranceY), P(10, EntranceY)), Reject.NothingToBuild),
                (run.Build(BuildTool.Residential, P(17, 0), P(18, 1)), Reject.NothingToBuild),
                (run.Build(BuildTool.Bulldoze, P(0, 0), P(0, 0)), Reject.NothingToBuild),
                (run.Build(BuildTool.Bulldoze, P(0, EntranceY), P(0, EntranceY)), Reject.NothingToBuild),
            };
            foreach (var (o, reason) in cases) { Assert.That(o, Is.EqualTo(Outcome.Fail(reason))); }
            Assert.That(run.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void BulldozeRemovesWholePlantAndRoadLine()
        {
            var run = new CityRun(Rules(), 1);
            Ok(run.Build(BuildTool.Plant, P(4, 4), P(4, 4)));
            Ok(run.Build(BuildTool.Road, P(8, 4), P(9, 4)));
            Ok(run.Build(BuildTool.Line, P(8, 4), P(8, 4)));
            var funds = run.Funds;
            var plan = run.Plan(BuildTool.Bulldoze, P(5, 5), P(8, 5));
            Assert.That(plan.Tiles.Count, Is.EqualTo(4), "発電所の 1 マスに触れると 4 マスとも");
            Ok(run.Build(BuildTool.Bulldoze, P(5, 5), P(5, 5)));
            Assert.That(CityRun.PlantTiles(CityRules.Index(4, 4)).All(i => run.Tile(i) == CityTile.Empty), Is.True);
            Assert.That(run.Funds, Is.EqualTo(funds - (4 * run.Rules.BulldozeCost)));
            Ok(run.Build(BuildTool.Bulldoze, P(8, 4), P(8, 4)));
            Assert.That(run.Tile(8, 4), Is.EqualTo(CityTile.Empty), "電線つき道路は両方消える");
            Assert.That(run.Tile(run.Rules.Entrance), Is.EqualTo(new CityTile(Facility.Road, 0, -1)), "入口は残る");
        }

        // ---- 月の更新 ----

        [Test]
        public void MonthEndsEveryTicksPerMonth()
        {
            var run = new CityRun(Rules(c => c.TicksPerMonth = 7), 1);
            for (var t = 1; t < 7; t++)
            {
                Ok(run.Tick());
                Assert.That(run.Month, Is.Zero, $"{t} Tick");
            }

            Ok(run.Tick());
            Assert.That(run.Month, Is.EqualTo(1));
            Assert.That(run.TickInMonth, Is.Zero);
            Assert.That(run.History.Count, Is.EqualTo(1));
        }

        [Test]
        public void UpkeepCountsRoadsLinesAndPlants()
        {
            var run = new CityRun(Rules(c =>
            {
                c.RoadUpkeep = 2;
                c.LineUpkeep = 1;
                c.PlantUpkeep = 50;
            }), 1);
            Assert.That(run.Upkeep, Is.Zero, "入口の道路は数えない");
            Ok(run.Build(BuildTool.Road, P(1, EntranceY), P(5, EntranceY)));
            Ok(run.Build(BuildTool.Line, P(4, EntranceY), P(8, EntranceY)));
            Ok(run.Build(BuildTool.Plant, P(10, 2), P(10, 2)));
            Assert.That(run.Upkeep, Is.EqualTo((5 * 2) + (5 * 1) + 50));
            var funds = run.Funds;
            Months(run, 1);
            Assert.That(run.Funds, Is.EqualTo(funds - run.Upkeep));
        }

        [Test]
        public void GrowthIsLimitedByDemandBudget()
        {
            // 需要 1000 ・1 段階ごとに 400 使う：1 か月に育つのは高々 3 段階（1000 → 600 → 200 → −200 で止まる）
            var run = Starter(Eager(c =>
            {
                c.DemandPerGrowth = 400;
                c.BaseIndustry = 0;
                c.CommercePerResident = 0;
            }));
            Assert.That(run.Demand(Zones.Residential), Is.EqualTo(1000));
            var growths = run.Counters.Growths;
            Months(run, 1);
            var residential = ZoneTiles(run).Where(i => run.Tile(i).Facility == Facility.Residential).Sum(i => run.Tile(i).Level);
            Assert.That(residential, Is.EqualTo(3));
            Assert.That(run.Counters.Growths - growths, Is.EqualTo(3), "商業・工業は需要 0 で育たない");
        }

        [Test]
        public void NegativeDemandDeclinesZones()
        {
            var run = Starter(Eager());
            Months(run, 6);
            Assert.That(run.Population, Is.GreaterThan(0));

            // 働き口を減らすと住宅の需要は負になり、衰える（働き口は残すので、住宅は育つ条件を欠かない）
            var declines = Rules(c =>
            {
                c.GrowthPercent = 100;
                c.DeclinePercent = 100;
                c.DecayPercent = 0;
                c.BaseResidents = 0;
                c.EconomyStep = 0;
            });
            var city = new CityRun(declines, 3);
            Ok(city.Build(BuildTool.Road, P(1, EntranceY), P(10, EntranceY)));
            Ok(city.Build(BuildTool.Residential, P(1, EntranceY + 1), P(4, EntranceY + 1)));
            Ok(city.Build(BuildTool.Industrial, P(7, EntranceY + 1), P(8, EntranceY + 1)));
            Ok(city.Build(BuildTool.Plant, P(1, EntranceY + 2), P(1, EntranceY + 2)));
            Ok(city.Build(BuildTool.Line, P(3, EntranceY + 2), P(8, EntranceY + 2)));
            Months(city, 8);
            var before = city.Population;
            Assert.That(before, Is.GreaterThan(0));
            Ok(city.Build(BuildTool.Bulldoze, P(8, EntranceY + 1), P(8, EntranceY + 1)));
            Months(city, 2);
            Assert.That(city.Demand(Zones.Residential), Is.LessThan(0));
            Assert.That(city.Population, Is.LessThan(before));
            Assert.That(city.Counters.Declines, Is.GreaterThan(0));
            AssertConservation(city);
        }

        [Test]
        public void UnpoweredZonesDecay()
        {
            var run = Starter(Eager(c => c.DecayPercent = 100));
            Months(run, 4);
            Assert.That(run.Population, Is.GreaterThan(0));
            Ok(run.Build(BuildTool.Bulldoze, P(1, EntranceY + 2), P(1, EntranceY + 2)));
            Months(run, CityConfig.Levels);
            Assert.That(run.Population, Is.Zero, "発電所を壊すと 1 か月に 1 段階ずつ衰える");
        }

        // ---- 完了判定：無操作でも需要が変動する ----

        [Test]
        public void DemandChangesWithoutAnyAction()
        {
            var finals = new HashSet<string>();
            for (var seed = 1; seed <= 8; seed++)
            {
                var run = new CityRun(Rules(), seed);
                Months(run, 120);
                Assert.That(run.History.Count, Is.EqualTo(120));
                Assert.That(run.History.Select(r => r.Residential).Distinct().Count(), Is.GreaterThan(5), $"シード {seed}：住宅の需要");
                Assert.That(run.History.Select(r => r.Industrial).Distinct().Count(), Is.GreaterThan(5), $"シード {seed}：工業の需要");
                Assert.That(run.Result, Is.EqualTo(CityOutcome.TimeUp));
                finals.Add(string.Join(",", run.History.Select(r => r.Industrial)));
            }

            Assert.That(finals.Count, Is.EqualTo(8), "シードが違えば推移が違う");
        }

        [Test]
        public void EconomyStaysWithinBounds()
        {
            var run = new CityRun(Rules(c =>
            {
                c.EconomyStep = 200;
                c.EconomyMax = 300;
            }), 5);
            Months(run, 120);
            Assert.That(run.History.All(r => r.Economy >= -300 && r.Economy <= 300), Is.True);
            Assert.That(run.History.Any(r => r.Economy == 300 || r.Economy == -300), Is.True, "上下限に届く");
        }

        // ---- 勝敗 ----

        /// <summary>住宅 1 区画・工業 1 区画・発電所の小さな街を建てる（必ず育つ規則なら次の月の境目で住人 8）。</summary>
        private static void OneHouse(CityRun run)
        {
            Ok(run.Build(BuildTool.Road, P(1, EntranceY), P(3, EntranceY)));
            Ok(run.Build(BuildTool.Residential, P(1, EntranceY + 1), P(1, EntranceY + 1)));
            Ok(run.Build(BuildTool.Industrial, P(3, EntranceY + 1), P(3, EntranceY + 1)));
            Ok(run.Build(BuildTool.Plant, P(1, EntranceY + 2), P(1, EntranceY + 2)));
        }

        [Test]
        public void WinsInTheMonthPopulationReachesGoal()
        {
            var exact = new CityRun(Eager(c => c.GoalPopulation = 8), 1);
            OneHouse(exact);
            Months(exact, 1);
            Assert.That(exact.Population, Is.EqualTo(8));
            Assert.That(exact.Result, Is.EqualTo(CityOutcome.Won));
            Assert.That(exact.WinMonth, Is.EqualTo(1));

            var oneMore = new CityRun(Eager(c => c.GoalPopulation = 9), 1);
            OneHouse(oneMore);
            Months(oneMore, 1);
            Assert.That(oneMore.Population, Is.EqualTo(8));
            Assert.That(oneMore.Result, Is.EqualTo(CityOutcome.Playing));
            Assert.That(oneMore.Stars, Is.Zero, "勝つ前は 0");
        }

        [Test]
        public void StarsDependOnWinMonth()
        {
            // 何もせずに k か月待ってから建てると、k + 1 か月目に勝つ。星 3 は 1 か月目まで、星 2 は 2 か月目まで
            foreach (var (wait, stars) in new[] { (0, 3), (1, 2), (2, 1) })
            {
                var run = new CityRun(Eager(c =>
                {
                    c.GoalPopulation = 8;
                    c.ThreeStarMonth = 1;
                    c.TwoStarMonth = 2;
                }), 1);
                Months(run, wait);
                OneHouse(run);
                Months(run, 1);
                Assert.That(run.WinMonth, Is.EqualTo(wait + 1));
                Assert.That(run.Stars, Is.EqualTo(stars), $"{wait + 1} か月目に勝った");
            }
        }

        [Test]
        public void TimeUpExactlyAtDeadline()
        {
            var run = new CityRun(Rules(c =>
            {
                c.Months = 3;
                c.ThreeStarMonth = 1;
                c.TwoStarMonth = 2;
            }), 1);
            Months(run, 2);
            Assert.That(run.Result, Is.EqualTo(CityOutcome.Playing));
            Months(run, 1);
            Assert.That(run.Result, Is.EqualTo(CityOutcome.TimeUp));
            Assert.That(run.Month, Is.EqualTo(3));
        }

        [Test]
        public void BankruptAfterNegativeMonths()
        {
            var run = new CityRun(Rules(c =>
            {
                c.StartFunds = 100;
                c.RoadUpkeep = 1;
                c.BankruptMonths = 3;
            }), 1);
            Ok(run.Build(BuildTool.Road, P(1, EntranceY), P(10, EntranceY)));
            Months(run, 2);
            Assert.That(run.NegativeMonths, Is.EqualTo(2));
            Assert.That(run.Result, Is.EqualTo(CityOutcome.Playing));
            Months(run, 1);
            Assert.That(run.Result, Is.EqualTo(CityOutcome.Bankrupt));
            Assert.That(run.Funds, Is.EqualTo(-30));
        }

        [Test]
        public void BulldozeAlsoNeedsFunds()
        {
            var run = new CityRun(Rules(c =>
            {
                c.StartFunds = 100;
                c.RoadUpkeep = 1;
                c.BankruptMonths = 3;
            }), 1);
            Ok(run.Build(BuildTool.Road, P(1, EntranceY), P(10, EntranceY)));
            Months(run, 2);
            Assert.That(run.NegativeMonths, Is.EqualTo(2));

            // 撤去にも費用がかかるので、資金が負の間は維持費を減らすための撤去もできない
            Assert.That(run.Build(BuildTool.Bulldoze, P(1, EntranceY), P(10, EntranceY)), Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
        }

        [Test]
        public void FinishedRunRejectsEverything()
        {
            var run = new CityRun(Rules(c =>
            {
                c.Months = 1;
                c.ThreeStarMonth = 1;
                c.TwoStarMonth = 1;
            }), 1);
            Months(run, 1);
            Assert.That(run.Finished, Is.True);
            var hash = run.StateHash();
            Assert.That(run.Tick(), Is.EqualTo(Outcome.Fail(Reject.Finished)));
            Assert.That(run.Build(BuildTool.Road, P(1, EntranceY), P(5, EntranceY)), Is.EqualTo(Outcome.Fail(Reject.Finished)));
            Assert.That(run.CanBuild(BuildTool.Road, P(1, EntranceY), P(5, EntranceY)), Is.EqualTo(Outcome.Fail(Reject.Finished)));
            Assert.That(run.StateHash(), Is.EqualTo(hash));
        }

        // ---- 再現性 ----

        [Test]
        public void SameSeedAndCommandsGiveSameHash()
        {
            uint Play(int seed, int commands)
            {
                var run = new CityRun(Rules(c => c.StartFunds = 100_000), seed);
                var rng = new SeededRandom(commands);
                for (var i = 0; i < 1200 && !run.Finished; i++) { RandomStep(run, rng); }
                return run.StateHash();
            }

            Assert.That(Play(4, 9), Is.EqualTo(Play(4, 9)));
            Assert.That(Play(4, 9), Is.Not.EqualTo(Play(5, 9)), "シードが違えば違う");
            Assert.That(Play(4, 9), Is.Not.EqualTo(Play(4, 10)));
        }

        [Test]
        public void CloneIsIndependent()
        {
            var run = Starter(Eager());
            Months(run, 2);
            var copy = run.Clone();
            Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()));
            Months(run, 3);
            Ok(run.Build(BuildTool.Road, P(1, 3), P(5, 3)));
            Assert.That(copy.Month, Is.EqualTo(2));
            Assert.That(copy.Tile(1, 3), Is.EqualTo(CityTile.Empty));
            Months(copy, 3);
            Ok(copy.Build(BuildTool.Road, P(1, 3), P(5, 3)));
            Assert.That(copy.StateHash(), Is.EqualTo(run.StateHash()), "同じ手順を追えば同じ");
            Assert.That(copy.Connectivity.PoweredZones, Is.EqualTo(run.Connectivity.PoweredZones));
        }

        [Test]
        public void HashSeesStateThatDecidesTheFuture()
        {
            var a = Starter(Eager());
            var b = Starter(Eager());
            Assert.That(a.StateHash(), Is.EqualTo(b.StateHash()));
            a.Tick();
            Assert.That(a.StateHash(), Is.Not.EqualTo(b.StateHash()), "月の中の Tick");
            var c = Starter(Eager(cfg => cfg.GrowthPercent = 99));
            Assert.That(c.StateHash(), Is.Not.EqualTo(b.StateHash()), "規則の指紋");
            var d = Starter(Eager(), seed: 8);
            Assert.That(d.StateHash(), Is.Not.EqualTo(b.StateHash()), "シード");
        }
    }
}
