using System;
using System.Linq;
using NUnit.Framework;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>仕様書の完了判定：路線改善が輸送効率に反映／敗北まで連続稼働。</summary>
    public sealed class CompletionTests
    {
        private static readonly int[] _seeds = Enumerable.Range(1, 10).ToArray();

        [Test]
        public void BetterNetworkDeliversMoreAndSurvivesLonger()
        {
            // 同じシードで「1 本だけ」と「全ての形を結ぶ 3 本」を比べる：3 本は全てのシードで多く運び、長く生き延びる
            foreach (var seed in _seeds)
            {
                var one = Play(OneLine, seed);
                var three = Play(ThreeLines, seed);
                Assert.That(three.Delivered, Is.GreaterThan(one.Delivered), $"シード {seed}：運んだ人数 1 本 {one.Delivered}・3 本 {three.Delivered}");
                Assert.That(three.Ticks, Is.GreaterThan(one.Ticks), $"シード {seed}：生き延びた Tick 1 本 {one.Ticks}・3 本 {three.Ticks}");
            }
        }

        [Test]
        public void ImprovingMidGameExtendsSurvival()
        {
            // 1 本で始め、2 日目に 2 本を足すと、1 本のままより長く生き延びる（途中の改善が効く）
            foreach (var seed in _seeds)
            {
                var plain = Play(OneLine, seed);
                var run = new MetroRun(MetroRules.Default, seed);
                Build(run, OneLine);
                Ticks(run, run.Rules.TicksPerDay);
                Assert.That(run.Finished, Is.False);
                Build(run, ThreeLines[1]);
                Build(run, ThreeLines[2]);
                ToEnd(run);
                Assert.That(run.Ticks, Is.GreaterThan(plain.Ticks), $"シード {seed}");
                Assert.That(run.Delivered, Is.GreaterThan(plain.Delivered), $"シード {seed}");
            }
        }

        [Test]
        public void ExtendingToNewShapeLetsWaitingRidersBoard()
        {
            var run = new MetroRun(Rules(c => c.CrowdLimit = 100_000), 5);
            Build(run, new[] { C0, T1 });
            Ticks(run, 1500);
            var waitingForSquare = run.Waiting(T1).Count(r => r.Target == StationShape.Square);
            Assert.That(waitingForSquare, Is.GreaterThan(0), "□ へ行きたい乗客がたまる");
            var boarded = run.Counters.Boarded;

            Ok(run.Apply(MetroCommand.Extend(0, T1, S3)));
            Until(run, r => r.Waiting(T1).Count(x => x.Target == StationShape.Square) < waitingForSquare);
            Assert.That(run.Counters.Boarded, Is.GreaterThan(boarded));
        }

        [Test]
        public void EveryPolicyEndsInOvercrowdingWithoutViolations([Values(0, 1, 3)] int policy)
        {
            // 何もしない・1 本・3 本のどれも、このシードで上限の Tick 内に混雑で終わる（発生が日ごとに速くなる）。終わるまで不変条件を検査する
            var plans = new[] { Array.Empty<int[]>(), OneLine, Array.Empty<int[]>(), ThreeLines };
            foreach (var seed in new[] { 2, 7 })
            {
                var run = new MetroRun(MetroRules.Default, seed);
                Build(run, plans[policy]);
                ToEnd(run, 120 * run.Rules.TicksPerDay, check: true);
                Assert.That(run.Result, Is.EqualTo(MetroOutcome.Overcrowded));
                Assert.That(run.Crowd(run.LostStation), Is.EqualTo(run.Rules.CrowdLimit));
            }
        }

        [Test]
        public void FixedHashMatchesOnDotNetAndMono()
        {
            // 整数だけの規則なので、Mono と .NET で同じ最終ハッシュになる
            var run = new MetroRun(MetroRules.Default, 20261202);
            Build(run, ThreeLines);
            ToEnd(run);
            TestContext.WriteLine($"運んだ {run.Delivered}・Tick {run.Ticks}・ハッシュ 0x{run.StateHash():X8}");
            Assert.That(run.StateHash(), Is.EqualTo(Expected));
        }

        private const uint Expected = 0xFEF3740Eu;

        [Test]
        [Explicit("方針ごとの測定（既定値の決定に使う）")]
        public void Probe()
        {
            var plans = new (string Name, int[][] Plan)[] { ("何もしない", Array.Empty<int[]>()), ("1 本", OneLine), ("3 本", ThreeLines) };
            foreach (var (name, plan) in plans)
            {
                var results = Enumerable.Range(1, 20).Select(s => Play(plan, s)).ToArray();
                var days = results.Select(r => (double)r.Ticks / MetroRules.Default.TicksPerDay).ToArray();
                TestContext.WriteLine($"{name}：運んだ 平均 {results.Average(r => r.Delivered):F0}（{results.Min(r => r.Delivered)}〜{results.Max(r => r.Delivered)}）・日数 平均 {days.Average():F1}（{days.Min():F1}〜{days.Max():F1}）");
            }
        }
    }
}
