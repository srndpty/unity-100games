using System;
using System.Collections.Generic;
using System.Linq;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：無到達注文を検出。盤の生成は検出に掛かった盤を出さない（全注文が配送可能）。</summary>
    public sealed class FeasibilityTests
    {
        [Test]
        public void ClosedRoadThatCutsCustomerIsDetected()
        {
            var map = TestKit.Small();
            var round = TestKit.Round(map, TestKit.Closed(map, 3), "A-C0:3 A-C1:3 B-C2:3", "A:10 B:10");
            var issues = Feasibility.Check(round);
            Assert.That(TestKit.Issues(issues), Is.EqualTo("注文1:CustomerUnreachable 注文2:CustomerUnreachable"));
            Assert.That(Feasibility.TrivialPlan(round), Is.Null);
        }

        [Test]
        public void DepotThatNoVehicleReachesIsDetected()
        {
            var map = TestKit.Small();

            // B–J を止めると B は孤立する。車両は B にしかいないので、A の荷へ届く車両がない（A から C0 へは届く）。
            var round = TestKit.Round(map, TestKit.Closed(map, 1), "A-C0:3", "B:10");
            Assert.That(TestKit.Issues(Feasibility.Check(round)), Is.EqualTo("注文0:NoVehicleReaches"));
        }

        [Test]
        public void TooHeavyCountsOnlyVehiclesThatReachTheDepot()
        {
            var map = TestKit.Small();
            const string orders = "A-C0:8";

            // 容量 10 の車両は孤立した B にいるので、A の荷を積めるのは容量 5 の車両だけ。
            var cut = TestKit.Round(map, TestKit.Closed(map, 1), orders, "A:5 B:10");
            Assert.That(TestKit.Issues(Feasibility.Check(cut)), Is.EqualTo("注文0:TooHeavy"));

            var open = TestKit.Round(map, TestKit.Open(map), orders, "A:5 B:10");
            Assert.That(Feasibility.Check(open), Is.Empty, "道路が開いていれば B の車両が積める");
            Assert.That(Feasibility.Check(TestKit.Round(map, TestKit.Open(map), orders, "A:7 B:7")).Single().Problem, Is.EqualTo(OrderProblem.TooHeavy));
            Assert.That(Feasibility.Check(TestKit.Round(map, TestKit.Open(map), orders, "A:8")), Is.Empty, "容量ちょうどは積める");
        }

        [Test]
        public void IsolatedDepotReportsBothProblems()
        {
            var map = TestKit.Small();

            // A–J・A–C0 を止めると A は孤立し、A の荷はどこへも届かず、B の車両も A へ届かない。
            var round = TestKit.Round(map, TestKit.Closed(map, 0, 5), "A-C0:3 B-C0:3", "B:10");
            Assert.That(TestKit.Issues(Feasibility.Check(round)), Is.EqualTo("注文0:CustomerUnreachable 注文0:NoVehicleReaches"));
        }

        [Test]
        public void EvaluatorReportsUnreachableLegWhenPlanUsesCutRoad()
        {
            var map = TestKit.Small();
            var round = TestKit.Round(map, TestKit.Closed(map, 3), "A-C1:3", "A:10");
            var plan = Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Deliver(0));
            var evaluation = RouteEvaluator.Evaluate(round, plan);
            Assert.That(evaluation.IsComplete, Is.False);
            Assert.That(evaluation.Issues.Count(i => i.Problem == PlanProblem.Unreachable), Is.EqualTo(2), "行きと帰り");
        }

        [Test]
        public void GeneratedRoundsAreAlwaysFullyDeliverable()
        {
            var map = StandardMap.Create();
            var config = TestKit.Config();
            for (var seed = 1; seed <= 300; seed++)
            {
                var round = RoundGenerator.Generate(config, map, seed);
                Assert.That(Feasibility.Check(round), Is.Empty, $"シード {seed}");
                var trivial = Feasibility.TrivialPlan(round);
                Assert.That(trivial, Is.Not.Null);
                Assert.That(RouteEvaluator.Evaluate(round, trivial!).IsComplete, Is.True, $"シード {seed} の自明な案");

                Assert.That(round.Orders.Count, Is.InRange(config.OrderCountMin, config.OrderCountMax));
                Assert.That(round.Orders.Select(o => o.Customer).Distinct().Count(), Is.EqualTo(map.CustomerCount), "全ての配送先に注文がある");
                Assert.That(round.Closed.Count(c => c), Is.InRange(config.ClosuresMin, config.ClosuresMax));
            }
        }

        [Test]
        public void GeneratorRedrawsBoardsThatTheDetectorRejects()
        {
            // 配送先が孤立する盤は引き直す。最初の試行が検出に掛かったシードでも、生成された盤は配送可能。
            // 製品の道路網で孤立しうるのは道路 2 本の川べりだけで、既定（0〜2 本）では 3000 シードでも引かれないので、4 本にして確かめる。
            var map = StandardMap.Create();
            var config = TestKit.Config();
            config.ClosuresMin = 4;
            config.ClosuresMax = 4;
            var vehicles = TestKit.Standard(1).Vehicles.ToArray();
            var redrawn = 0;
            for (var seed = 1; seed <= 3000; seed++)
            {
                if (Feasibility.Check(RoundGenerator.Draw(config, map, vehicles, seed, 0)).Count == 0) { continue; }
                redrawn++;
                var round = RoundGenerator.Generate(config, map, seed);
                Assert.That(Feasibility.Check(round), Is.Empty, $"シード {seed}");
            }

            Assert.That(redrawn, Is.GreaterThan(0), "検出に掛かる盤が実際に引かれている");
        }

        [Test]
        public void GenerationIsDeterministicAndVariesBySeed()
        {
            var a = TestKit.Standard(5);
            var b = TestKit.Standard(5);
            Assert.That(a.Fingerprint(), Is.EqualTo(b.Fingerprint()));
            var prints = new HashSet<uint>();
            for (var seed = 1; seed <= 30; seed++) { prints.Add(TestKit.Standard(seed).Fingerprint()); }
            Assert.That(prints.Count, Is.EqualTo(30));
        }

        [Test]
        public void GenerationGivesUpWhenEveryDrawIsUndeliverable()
        {
            var map = new RoadMap(
                new[] { new RoadNode("A", NodeKind.Depot, Vec2i.Zero), new RoadNode("C", NodeKind.Customer, Vec2i.Zero) },
                new[] { new Road(0, 1, 5) });
            var config = new RoutingConfig
            {
                VehicleHomes = new[] { 0 },
                VehicleCapacities = new[] { 10 },
                OrderCountMin = 1,
                OrderCountMax = 1,
                ClosuresMin = 1,
                ClosuresMax = 1,
                GenerationAttempts = 5,
            };
            Assert.Throws<InvalidOperationException>(() => RoundGenerator.Generate(config, map, 1));
        }
    }
}
