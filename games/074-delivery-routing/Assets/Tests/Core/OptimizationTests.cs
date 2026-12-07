using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>重点：ヒューリスティック経路最適化。厳密解を総当たりと照合し、構築法 ≥ 局所探索 ≥ 最適値を確かめる。</summary>
    public sealed class OptimizationTests
    {
        [Test]
        public void ExactSolverMatchesBruteForceOnSmallRounds()
        {
            var random = new RandomSeries(7402);
            for (var trial = 0; trial < 120; trial++)
            {
                var round = TestKit.RandomRound(random, random.Range(1, 4), 9);
                var exact = ExactSolver.Solve(round);
                Assert.That(exact.Total, Is.EqualTo(TestKit.BruteForceOptimum(round)), $"試行 {trial}");
                var evaluation = RouteEvaluator.Evaluate(round, exact.Plan);
                Assert.That(evaluation.IsComplete, Is.True);
                Assert.That(evaluation.TotalDistance, Is.EqualTo(exact.Total), "復元した案の評価が最適値と一致");
            }
        }

        [Test]
        public void HeuristicsAreBetweenConstructionAndOptimumOnStandardRounds()
        {
            var config = TestKit.Config();
            var improvedSomewhere = false;
            for (var seed = 1; seed <= 40; seed++)
            {
                var round = TestKit.Standard(seed);
                var result = Optimizer.Run(round, config.Restarts);
                var exact = ExactSolver.Solve(round);
                Assert.That(result.InitialTotal, Is.EqualTo(RouteEvaluator.Evaluate(round, result.Initial).TotalDistance));
                Assert.That(result.OptimizedTotal, Is.EqualTo(RouteEvaluator.Evaluate(round, result.Optimized).TotalDistance));
                Assert.That(result.Initial.SameAs(Optimizer.Construct(round)), Is.True, "初期ルートは構築法そのもの");
                Assert.That(result.OptimizedTotal, Is.LessThanOrEqualTo(result.InitialTotal), $"シード {seed}");
                Assert.That(exact.Total, Is.LessThanOrEqualTo(result.OptimizedTotal), $"シード {seed}");
                improvedSomewhere |= result.OptimizedTotal < result.InitialTotal;
            }

            Assert.That(improvedSomewhere, Is.True, "最適化で短くなる盤がある");
        }

        [Test]
        public void TraceStartsAtInitialDecreasesStrictlyAndEndsAtOptimized()
        {
            for (var seed = 1; seed <= 20; seed++)
            {
                var result = Optimizer.Run(TestKit.Standard(seed), 8);
                var trace = result.Trace;
                Assert.That(trace[0].Kind, Is.EqualTo(ImprovementKind.Initial));
                Assert.That(trace[0].Total, Is.EqualTo(result.InitialTotal));
                for (var i = 1; i < trace.Count; i++)
                {
                    Assert.That(trace[i].Total, Is.LessThan(trace[i - 1].Total), $"シード {seed} 段 {i}");
                    Assert.That(trace[i].Kind, Is.Not.EqualTo(ImprovementKind.Initial));
                }

                Assert.That(trace[trace.Count - 1].Total, Is.EqualTo(result.OptimizedTotal));
            }
        }

        [Test]
        public void LocalSearchResultIsALocalOptimumForEachNeighbourhood()
        {
            // 局所探索の結果からもう一度探索しても変わらない（どの近傍にも改善の手が残っていない）。
            for (var seed = 1; seed <= 10; seed++)
            {
                var round = TestKit.Standard(seed);
                var optimized = Optimizer.Run(round, 0).Optimized;
                var trace = new List<Improvement>();
                var again = Optimizer.Improve(round, optimized, trace);
                Assert.That(again.SameAs(optimized), Is.True);
                Assert.That(trace, Is.Empty);
            }
        }

        [Test]
        public void OptimizerIsDeterministicAndMoreRestartsNeverHurt()
        {
            var round = TestKit.Standard(11);
            var a = Optimizer.Run(round, 8);
            var b = Optimizer.Run(round, 8);
            Assert.That(a.Optimized.SameAs(b.Optimized), Is.True);
            Assert.That(a.Trace, Is.EqualTo(b.Trace));
            Assert.That(a.OptimizedTotal, Is.LessThanOrEqualTo(Optimizer.Run(round, 0).OptimizedTotal));
        }

        [Test]
        public void NeighbourhoodMovesKeepEveryOrderOnExactlyOneVehicle()
        {
            var random = new RandomSeries(7403);
            for (var trial = 0; trial < 100; trial++)
            {
                var round = TestKit.RandomRound(random, random.Range(2, 5), 9);
                if (round.Vehicles[0].Range < RoutingConfig.MaxRange) { continue; }

                // 自明な案（1 件ずつ運ぶ）から探索して、形の不変条件（Plan が作れる）と全注文の配達が保たれる。
                var start = TestKit.TrivialPlan(round);
                var improved = Optimizer.Improve(round, start, null);
                var evaluation = RouteEvaluator.Evaluate(round, improved);
                Assert.That(evaluation.IsComplete, Is.True, $"試行 {trial}");
                Assert.That(evaluation.DeliveredCount, Is.EqualTo(round.Orders.Count));
                Assert.That(evaluation.TotalDistance, Is.LessThanOrEqualTo(RouteEvaluator.Evaluate(round, start).TotalDistance));
            }
        }
    }
}
