using System.Linq;
using IntGeometry;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>仕様書の題材固有テスト：電力未接続区画に成長がない／建設費負残高を禁止／人口・税収の保存則。</summary>
    public sealed class SubjectTests
    {
        // ---- 電力未接続区画に成長がない ----

        [Test]
        public void ZonesWithoutPlantNeverGrow()
        {
            var run = Starter(Eager(), plant: false);
            Assert.That(run.Demand(Zones.Residential), Is.GreaterThan(0), "需要は正");
            Months(run, 60);
            foreach (var i in ZoneTiles(run))
            {
                Assert.That(run.Connectivity.RoadAccess(i), Is.True, "道路はつながっている");
                Assert.That(run.Connectivity.Powered(i), Is.False);
                Assert.That(run.Tile(i).Level, Is.Zero, $"マス {i} が育った");
            }
        }

        [Test]
        public void SameCityWithPlantGrows()
        {
            var run = Starter(Eager());
            Months(run, 3);
            Assert.That(ZoneTiles(run).All(i => run.Connectivity.Powered(i)), Is.True);
            Assert.That(ZoneTiles(run).Any(i => run.Tile(i).Level > 0), Is.True, "発電所があれば育つ（対照）");
        }

        [Test]
        public void CutLineStopsGrowthAndReconnectingResumes()
        {
            // 発電所を離れた所に置き、電線でつなぐ
            var rules = Eager();
            var run = Starter(rules, plant: false);
            Ok(run.Build(BuildTool.Plant, P(12, 15), P(12, 15)));
            Ok(run.Build(BuildTool.Line, P(4, 13), P(11, 13)));
            Ok(run.Build(BuildTool.Line, P(11, 14), P(11, 15)));
            Assert.That(ZoneTiles(run).All(i => run.Connectivity.Powered(i)), Is.True, "電線でつながる");

            // 電線を 1 マス壊すと停電し、何か月たっても育たない
            Ok(run.Build(BuildTool.Bulldoze, P(8, 13), P(8, 13)));
            Assert.That(ZoneTiles(run).Any(i => run.Connectivity.Powered(i)), Is.False, "停電");
            Months(run, 24);
            Assert.That(ZoneTiles(run).All(i => run.Tile(i).Level == 0), Is.True);

            // つなぎ直すと翌月から育ちうる
            Ok(run.Build(BuildTool.Line, P(8, 13), P(8, 13)));
            Months(run, 2);
            Assert.That(ZoneTiles(run).Any(i => run.Tile(i).Level > 0), Is.True);
        }

        [Test]
        public void CapacityShortageLeavesFarthestZonesUnpoweredAndUngrown()
        {
            // 容量 5、区画 8：発電所からの距離・番号の順に 5 つだけ通電する
            var run = Starter(Eager(c => c.PlantCapacity = 5));
            var c = run.Connectivity;
            Assert.That(c.Zones, Is.EqualTo(8));
            Assert.That(c.PoweredZones, Is.EqualTo(5));
            Assert.That(c.ShortZones, Is.EqualTo(3));
            var order = ZoneTiles(run).OrderBy(i => c.PowerDistance(i)).ThenBy(i => i).ToArray();
            for (var k = 0; k < order.Length; k++) { Assert.That(c.Powered(order[k]), Is.EqualTo(k < 5), $"{k} 番目"); }

            Months(run, 36);
            foreach (var i in order.Skip(5)) { Assert.That(run.Tile(i).Level, Is.Zero, $"停電の区画 {i} が育った"); }
            Assert.That(order.Take(5).Any(i => run.Tile(i).Level > 0), Is.True);
        }

        [Test]
        public void CapacityExactlyEnoughPowersAll()
        {
            var exact = Starter(Eager(c => c.PlantCapacity = 8)).Connectivity;
            Assert.That(exact.PoweredZones, Is.EqualTo(8));
            Assert.That(exact.ShortZones, Is.Zero);
            var oneShort = Starter(Eager(c => c.PlantCapacity = 7)).Connectivity;
            Assert.That(oneShort.PoweredZones, Is.EqualTo(7));
            Assert.That(oneShort.ShortZones, Is.EqualTo(1));
        }

        [Test]
        public void UnpoweredZonesNeverGrowInRandomRuns()
        {
            for (var seed = 1; seed <= 12; seed++)
            {
                var rules = Rules(c =>
                {
                    c.StartFunds = 200_000;
                    c.PlantCapacity = 12;
                    c.GrowthPercent = 60;
                });
                var run = Starter(rules, seed);
                var rng = new SeededRandom(seed * 31);
                for (var step = 0; step < 600 && !run.Finished; step++)
                {
                    var before = run.Clone();
                    RandomStep(run, rng);
                    if (run.Month == before.Month) { continue; }

                    // 月をまたいだ：前の時点で停電していた区画は段階が上がっていない（建設があれば接続は before のまま）
                    foreach (var i in ZoneTiles(before))
                    {
                        if (before.Connectivity.Powered(i) || run.Tile(i).Facility != before.Tile(i).Facility) { continue; }
                        Assert.That(run.Tile(i).Level, Is.LessThanOrEqualTo(before.Tile(i).Level), $"シード {seed}・{run.Month} 月：停電の区画 {i} が育った");
                    }
                }
            }
        }

        // ---- 建設費負残高を禁止 ----

        [Test]
        public void ExactFundsAcceptedOneShortRejected()
        {
            var exact = new CityRun(Rules(c => c.StartFunds = 100), 1);
            Ok(exact.Build(BuildTool.Road, P(1, EntranceY), P(10, EntranceY)), "10 マス × 10 円 ＝ 100 円");
            Assert.That(exact.Funds, Is.Zero);

            var poor = new CityRun(Rules(c => c.StartFunds = 99), 1);
            var hash = poor.StateHash();
            var o = poor.Build(BuildTool.Road, P(1, EntranceY), P(10, EntranceY));
            Assert.That(o, Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
            Assert.That(poor.Funds, Is.EqualTo(99));
            Assert.That(poor.StateHash(), Is.EqualTo(hash), "拒否で何も変わらない（一部だけ建てない）");
            Assert.That(poor.Tile(1, EntranceY).Facility, Is.EqualTo(Facility.None));
        }

        [Test]
        public void HugeRectangleOverFundsIsRejectedAsAWhole()
        {
            var run = new CityRun(Rules(c => c.StartFunds = 1000), 1);
            var hash = run.StateHash();
            var plan = run.Plan(BuildTool.Residential, P(0, 0), P(CityConfig.Width - 1, CityConfig.Height - 1));
            Assert.That(plan.Cost, Is.GreaterThan(1000));
            Assert.That(run.Build(BuildTool.Residential, P(0, 0), P(CityConfig.Width - 1, CityConfig.Height - 1)), Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
            Assert.That(run.StateHash(), Is.EqualTo(hash));
            Assert.That(ZoneTiles(run), Is.Empty);
        }

        [Test]
        public void PlantCostChecksFunds()
        {
            var rules = Rules(c => c.StartFunds = 2999);
            var run = new CityRun(rules, 1);
            Assert.That(run.Build(BuildTool.Plant, P(5, 5), P(5, 5)), Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
            var rich = new CityRun(Rules(c => c.StartFunds = 3000), 1);
            Ok(rich.Build(BuildTool.Plant, P(5, 5), P(5, 5)));
            Assert.That(rich.Funds, Is.Zero);
        }

        [Test]
        public void NegativeFundsFromUpkeepBlockAllPaidBuilding()
        {
            var rules = Rules(c =>
            {
                c.StartFunds = 100;
                c.RoadUpkeep = 5;
            });
            var run = new CityRun(rules, 1);
            Ok(run.Build(BuildTool.Road, P(1, EntranceY), P(10, EntranceY)));
            Months(run, 1);
            Assert.That(run.Funds, Is.EqualTo(-50), "維持費だけが資金を負にする");
            var hash = run.StateHash();
            Assert.That(run.Build(BuildTool.Line, P(3, 3), P(3, 3)), Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
            Assert.That(run.Build(BuildTool.Bulldoze, P(3, EntranceY), P(3, EntranceY)), Is.EqualTo(Outcome.Fail(Reject.NoFunds)));
            Assert.That(run.StateHash(), Is.EqualTo(hash));
        }

        [Test]
        public void BuildingNeverMakesFundsNegativeInRandomRuns()
        {
            for (var seed = 1; seed <= 20; seed++)
            {
                var run = new CityRun(Rules(c => c.StartFunds = 3000 + (seed * 500)), seed);
                var rng = new SeededRandom(seed);
                var accepted = 0;
                for (var step = 0; step < 800 && !run.Finished; step++)
                {
                    RandomStep(run, rng, (tool, a, b, o, before) =>
                    {
                        if (o.Accepted)
                        {
                            accepted++;
                            Assert.That(run.Funds, Is.GreaterThanOrEqualTo(0), $"シード {seed}：{tool} の後の資金");
                            Assert.That(run.Funds, Is.LessThanOrEqualTo(before));
                        }
                        else
                        {
                            Assert.That(run.Funds, Is.EqualTo(before));
                        }
                    });
                }

                Assert.That(accepted, Is.GreaterThan(0), $"シード {seed}");
            }
        }

        // ---- 人口・税収の保存則 ----

        [Test]
        public void ConservationHoldsEveryMonthInRandomRuns()
        {
            for (var seed = 1; seed <= 16; seed++)
            {
                var rules = Rules(c =>
                {
                    c.StartFunds = 100_000;
                    c.GrowthPercent = 70;
                    c.DecayPercent = 40;
                    c.DeclinePercent = 30;
                    c.PlantCapacity = 20;
                });
                var run = Starter(rules, seed);
                var rng = new SeededRandom(seed * 7);
                var grown = 0;
                for (var step = 0; step < 1500 && !run.Finished; step++)
                {
                    var month = run.Month;
                    RandomStep(run, rng);
                    if (run.Month != month) { AssertTotalsAtMonthEnd(run); }
                    grown = run.Counters.Growths;
                }

                AssertConservation(run);
                Assert.That(run.History.Count, Is.GreaterThan(10), $"シード {seed}");
                Assert.That(grown, Is.GreaterThan(0), $"シード {seed}：育った区画がない（保存則の検査が空）");
            }
        }

        [Test]
        public void BulldozedResidentsCountAsOutflow()
        {
            var run = Starter(Eager());
            Months(run, 4);
            var population = run.Population;
            Assert.That(population, Is.GreaterThan(0));
            Ok(run.Build(BuildTool.Bulldoze, P(1, EntranceY + 1), P(4, EntranceY + 1)));
            Assert.That(run.PopulationOut, Is.EqualTo(population), "撤去した住人は減に数える");
            Assert.That(run.Population, Is.Zero);
            Months(run, 1);
            AssertConservation(run);
            AssertTotalsAtMonthEnd(run);
        }

        [Test]
        public void JobTaxOnlyForFilledJobs()
        {
            // 住人より仕事が多いとき、埋まった仕事（＝住人）にだけ税がかかる
            var run = Starter(Eager(c =>
            {
                c.ResidentTax = 3;
                c.JobTax = 2;
            }));
            Months(run, 6);
            AssertTotalsAtMonthEnd(run);
            AssertConservation(run);
        }
    }
}
