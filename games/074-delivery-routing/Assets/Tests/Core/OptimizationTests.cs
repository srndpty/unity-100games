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
        public void LocalSearchLeavesNoImprovingMoveInAnyNeighbourhood()
        {
            // 同じ探索の再実行ではなく、近傍を定義どおり素朴に全列挙する照合で確かめる（探索の走査の漏れも見つかる）。
            for (var seed = 1; seed <= 6; seed++)
            {
                var round = TestKit.Standard(seed);
                var optimized = Optimizer.Run(round, 0).Optimized;
                Assert.That(LocalSearchOracle.FindImprovement(round, optimized), Is.Null, $"シード {seed}");
            }

            var random = new RandomSeries(7404);
            var limited = 0;
            for (var trial = 0; trial < 40; trial++)
            {
                var round = TestKit.RandomRound(random, random.Range(2, 5), 9);
                var optimized = Optimizer.Improve(round, Optimizer.TryConstruct(round)!, null);
                Assert.That(LocalSearchOracle.FindImprovement(round, optimized), Is.Null, $"試行 {trial}");
                if (round.Vehicles[0].Range < RoutingConfig.MaxRange) { limited++; }
            }

            Assert.That(limited, Is.GreaterThan(10), "走行距離の上限がある盤も調べる");
        }

        [Test]
        public void FirstImprovementMatchesTheOracleAndEveryNeighbourhoodIsUsed()
        {
            // 構築法の案で、照合が見つけた最初の改善の近傍（入れ直し → 区間の反転 → 入れ替え の順）と、探索の最初の段の近傍が一致する。
            var used = new HashSet<ImprovementKind>();
            var random = new RandomSeries(7405);
            var checkedRounds = 0;
            for (var trial = 0; trial < 120; trial++)
            {
                var round = trial < 20 ? TestKit.Standard(trial + 1) : TestKit.RandomRound(random, random.Range(2, 5), 9);
                var start = Optimizer.TryConstruct(round)!;
                var trace = new List<Improvement>();
                var improved = Optimizer.Improve(round, start, trace);
                var oracle = LocalSearchOracle.FindImprovement(round, start);
                checkedRounds++;
                if (trace.Count == 0)
                {
                    Assert.That(oracle, Is.Null, $"試行 {trial}：探索が改善しないなら近傍に改善はない");
                    continue;
                }

                Assert.That(oracle, Is.Not.Null, $"試行 {trial}：探索が改善するなら照合も見つける");
                Assert.That(trace[0].Kind, Is.EqualTo(oracle!.Value.Kind), $"試行 {trial}");
                foreach (var step in trace) { used.Add(step.Kind); }
                Assert.That(RouteEvaluator.Evaluate(round, improved).IsComplete, Is.True);
            }

            Assert.That(checkedRounds, Is.EqualTo(120));
            Assert.That(used, Is.EquivalentTo(new[] { ImprovementKind.Relocate, ImprovementKind.TwoOpt, ImprovementKind.Swap }), "3 つの近傍がどれも改善に使われる");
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
            var limited = 0;
            var verified = 0;
            var constructed = 0;
            for (var trial = 0; trial < 100; trial++)
            {
                var round = TestKit.RandomRound(random, random.Range(2, 5), 9);

                // 出発できる案（上限がなければ 1 件ずつ運ぶ自明な案、自明な案が上限を超えるなら構築法）から探索して、
                // 形の不変条件（Plan が作れる）と全注文の配達、容量・走行距離の上限が保たれる。
                var start = TestKit.TrivialPlan(round);
                if (!RouteEvaluator.Evaluate(round, start).IsComplete) { start = Optimizer.TryConstruct(round)!; constructed++; }
                if (round.Vehicles[0].Range < RoutingConfig.MaxRange) { limited++; }
                verified++;
                var improved = Optimizer.Improve(round, start, null);
                var evaluation = RouteEvaluator.Evaluate(round, improved);
                Assert.That(evaluation.IsComplete, Is.True, $"試行 {trial}");
                Assert.That(evaluation.DeliveredCount, Is.EqualTo(round.Orders.Count));
                Assert.That(evaluation.TotalDistance, Is.LessThanOrEqualTo(RouteEvaluator.Evaluate(round, start).TotalDistance));
            }

            Assert.That(verified, Is.EqualTo(100), "生成した盤を全て調べる");
            Assert.That(limited, Is.GreaterThan(25), "走行距離の上限がある盤も調べる");
            Assert.That(constructed, Is.GreaterThan(0), "自明な案が上限を超え、構築法から探す盤もある");
        }
    }
}
