using System;
using System.Linq;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：車両容量を超えない。</summary>
    public sealed class CapacityTests
    {
        [Test]
        public void LoadExactlyAtCapacityIsAcceptedAndOneMoreIsRejected()
        {
            var map = TestKit.Small();
            var fits = TestKit.Round(map, TestKit.Open(map), "A-C0:3 A-C1:3", "A:6");
            var together = Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Pickup(1)).Append(0, Job.Deliver(0)).Append(0, Job.Deliver(1));
            var ok = RouteEvaluator.Evaluate(fits, together);
            Assert.That(ok.IsComplete, Is.True);
            Assert.That(string.Join(",", ok.Vehicles[0].Loads), Is.EqualTo("3,6,3,0"));

            var heavy = TestKit.Round(map, TestKit.Open(map), "A-C0:3 A-C1:4", "A:6");
            var over = RouteEvaluator.Evaluate(heavy, together);
            Assert.That(over.IsComplete, Is.False);
            var issue = over.Issues.Single();
            Assert.That((issue.Problem, issue.Vehicle, issue.JobIndex, issue.Value), Is.EqualTo((PlanProblem.OverCapacity, 0, 1, 7L)));

            var twoTrips = Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Deliver(0)).Append(0, Job.Pickup(1)).Append(0, Job.Deliver(1));
            Assert.That(RouteEvaluator.Evaluate(heavy, twoTrips).IsComplete, Is.True, "2 便に分ければ収まる");
            Assert.That(RouteEvaluator.RouteCost(heavy, 0, together.Route(0)), Is.EqualTo(RouteEvaluator.Infeasible));
        }

        [Test]
        public void HeuristicsAndExactSolutionNeverExceedCapacityOnTightRandomRounds()
        {
            var random = new RandomSeries(7401);
            for (var trial = 0; trial < 150; trial++)
            {
                var round = TestKit.RandomRound(random, random.Range(2, 5), 6);
                var initial = Optimizer.Construct(round);
                var optimized = Optimizer.Run(round, 2).Optimized;
                var exact = ExactSolver.Solve(round).Plan;
                foreach (var plan in new[] { initial, optimized, exact })
                {
                    Assert.That(RouteEvaluator.Evaluate(round, plan).IsComplete, Is.True, $"試行 {trial}: {plan}");
                    Assert.That(TestKit.WithinCapacity(round, plan), Is.True, $"試行 {trial}: {plan}");
                }
            }
        }

        [Test]
        public void StandardRoundsStayWithinCapacityThroughEveryPlaybackTick()
        {
            var config = TestKit.Config();
            for (var seed = 1; seed <= 20; seed++)
            {
                var round = TestKit.Standard(seed);
                var result = Optimizer.Run(round, config.Restarts);
                foreach (var plan in new[] { result.Initial, result.Optimized, ExactSolver.Solve(round).Plan })
                {
                    Assert.That(TestKit.WithinCapacity(round, plan), Is.True, $"シード {seed}");
                    var playback = new Playback(round, plan, config);
                    do
                    {
                        for (var v = 0; v < round.Vehicles.Count; v++)
                        {
                            Assert.That(playback.Load(v), Is.InRange(0, round.Vehicles[v].Capacity), $"シード {seed} Tick {playback.Tick}");
                        }
                    }
                    while (playback.Step());
                }
            }
        }

        [Test]
        public void LocalSearchRefusesStartThatAlreadyOverflows()
        {
            var map = TestKit.Small();
            var round = TestKit.Round(map, TestKit.Open(map), "A-C0:3 A-C1:4", "A:6");
            var together = Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Pickup(1)).Append(0, Job.Deliver(0)).Append(0, Job.Deliver(1));
            Assert.Throws<ArgumentException>(() => Optimizer.Improve(round, together, null));
        }
    }
}
