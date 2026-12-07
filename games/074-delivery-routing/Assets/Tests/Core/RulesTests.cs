using System;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>採点・設定の検証・距離の数え方・再現性。</summary>
    public sealed class RulesTests
    {
        private static readonly int[] _homeNotDepot = { 0, 0, 2 };
        private static readonly int[] _twoCapacities = { 10, 10 };
        private static readonly int[] _zeroCapacity = { 10, 0, 14 };
        private static readonly int[] _fiveHomes = { 0, 0, 0, 0, 0 };

        [TestCase(100, 3)]
        [TestCase(105, 3)]
        [TestCase(106, 2)]
        [TestCase(115, 2)]
        [TestCase(116, 1)]
        [TestCase(130, 1)]
        [TestCase(131, 0)]
        public void StarsFollowThePercentThresholds(long total, int stars)
        {
            var grade = Grade.Of(total, 100, TestKit.Config());
            Assert.That(grade.Stars, Is.EqualTo(stars));
            Assert.That(grade.Lost, Is.EqualTo(stars == 0));
        }

        [Test]
        public void OverPermilleRoundsUpAndLimitsMatchThresholds()
        {
            var config = TestKit.Config();
            Assert.That(Grade.Of(100, 100, config).OverPermille, Is.Zero);
            Assert.That(Grade.Of(101, 100, config).OverPermille, Is.EqualTo(10));
            Assert.That(Grade.Of(301, 300, config).OverPermille, Is.EqualTo(4), "1/300 = 3.33‰ → 4");
            for (var optimum = 1L; optimum < 400; optimum += 7)
            {
                foreach (var percent in new[] { config.StarThreePercent, config.StarTwoPercent, config.StarOnePercent })
                {
                    var limit = Grade.Limit(optimum, percent);
                    Assert.That(limit * 100, Is.LessThanOrEqualTo(optimum * (100 + percent)));
                    Assert.That((limit + 1) * 100, Is.GreaterThan(optimum * (100 + percent)), "上限の 1 つ上は届かない");
                }
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => Grade.Of(99, 100, config), "最適値より短い");
            Assert.Throws<ArgumentOutOfRangeException>(() => Grade.Of(5, 0, config));
        }

        [Test]
        public void DefaultConfigIsValidAndBrokenValuesAreRejected()
        {
            var map = StandardMap.Create();
            TestKit.Config().Validate(map);

            void Rejects(Action<RoutingConfig> change, string label)
            {
                var config = TestKit.Config();
                change(config);
                Assert.That(() => config.Validate(map), Throws.InstanceOf<ArgumentException>(), label);
            }

            Rejects(c => c.VehicleHomes = _homeNotDepot, "所属が倉庫でない");
            Rejects(c => c.VehicleCapacities = _twoCapacities, "配列の長さが違う");
            Rejects(c => c.VehicleCapacities = _zeroCapacity, "容量 0");
            Rejects(c => c.OrderCountMax = RoutingConfig.MaxOrders + 1, "注文が多すぎる");
            Rejects(c => c.OrderCountMin = 9, "最小 > 最大");
            Rejects(c => c.AmountMax = 15, "どの車両にも積めない量");
            Rejects(c => c.StarTwoPercent = 4, "星 2 の閾値が星 3 より厳しい");
            Rejects(c => c.ClosuresMax = 5, "通行止めが多すぎる");
            Rejects(c => c.PlaybackSpeed = 0, "再生の速さ 0");
            Rejects(c => c.GenerationAttempts = 0, "引き直し 0 回");
            Rejects(c => c.VehicleHomes = _fiveHomes, "車両が多すぎる");
        }

        [Test]
        public void SameSiteJobsShareOneStopAndCostNothingExtra()
        {
            var map = TestKit.Small();
            var round = TestKit.Round(map, TestKit.Open(map), "A-C0:2 A-C0:2", "A:10");
            var plan = Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Pickup(1)).Append(0, Job.Deliver(0)).Append(0, Job.Deliver(1));
            var evaluation = RouteEvaluator.Evaluate(round, plan);

            // A で 2 件を積み（出発地なので距離 0）、C0 で 2 件を届けて戻る：15 + 15。
            Assert.That(evaluation.TotalDistance, Is.EqualTo(30));
            Assert.That(evaluation.Vehicles[0].Stops.Count, Is.EqualTo(2));
            Assert.That(evaluation.Vehicles[0].Stops[0].Site, Is.EqualTo(0));
            Assert.That(evaluation.Vehicles[0].Stops[1].JobCount, Is.EqualTo(2));
            Assert.That(RouteEvaluator.Evaluate(round, Plan.Empty(1).Append(0, Job.Pickup(0)).Append(0, Job.Deliver(0)).Append(0, Job.Pickup(1)).Append(0, Job.Deliver(1))).TotalDistance, Is.EqualTo(60), "2 往復");
        }

        [Test]
        public void FixedHashMatchesOnDotNetAndMono()
        {
            // 盤の指紋・最適化後の案・各総距離をまとめたハッシュ。整数だけなので両環境で同じ値になる。
            var round = TestKit.Standard(2026);
            var result = Optimizer.Run(round, TestKit.Config().Restarts);
            var exact = ExactSolver.Solve(round);
            var hash = TileMotion.StateHash.Start();
            hash.Mix(round.Fingerprint());
            hash.Mix(result.Initial.Hash());
            hash.Mix(result.Optimized.Hash());
            hash.Mix(exact.Plan.Hash());
            hash.Mix(result.InitialTotal);
            hash.Mix(result.OptimizedTotal);
            hash.Mix(exact.Total);
            Assert.That(hash.Value, Is.EqualTo(2663060707u), $"初期 {result.InitialTotal} 最適化 {result.OptimizedTotal} 最適 {exact.Total}");
        }
    }
}
