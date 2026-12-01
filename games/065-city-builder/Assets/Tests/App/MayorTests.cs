using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役（人と同じドラッグの意図で遊ぶ）と、ビルド前の検証（遊べる設定か）。</summary>
    public sealed class MayorTests
    {
        [Test]
        public void DefaultSettingsArePlayable()
        {
            Assert.That(Playability.Check(new CityConfig()), Is.Empty);
        }

        [Test]
        public void MayorWinsThroughFlowWithEveryBuildAccepted()
        {
            var (run, mayor) = Playability.PlayFlow(new CityConfig(), 1, MayorStrategy.Balanced);
            Assert.That(run.Result, Is.EqualTo(CityOutcome.Won));
            Assert.That(mayor.Failures, Is.Empty);
            Assert.That(mayor.Sent, Is.GreaterThan(30));
            Assert.That(mayor.Dropped, Is.Zero);
            Assert.That(run.Population, Is.GreaterThanOrEqualTo(run.Rules.GoalPopulation));
        }

        [Test]
        public void FlowAndCoreGiveTheSameGame()
        {
            // Flow を通した操縦役と、Core を直接動かした操縦役は同じ試合になる（入力の経路が手を変えない）
            var config = new CityConfig();
            var (viaFlow, _) = Playability.PlayFlow(config, 2, MayorStrategy.Balanced);
            var direct = Mayor.PlayCore(CityRules.Create(config), viaFlow.Seed, MayorStrategy.Balanced);
            Assert.That(viaFlow.StateHash(), Is.EqualTo(direct.StateHash()));
        }

        [Test]
        public void FinalHashIsFixedOnMonoAndDotNet()
        {
            // 整数と Tick だけの規則なので、Mono（Unity）と .NET で同じ最終ハッシュになる（013）
            var run = Mayor.PlayCore(CityRules.Default, 12345, MayorStrategy.Balanced);
            TestContext.Out.WriteLine($"0x{run.StateHash():X8} {run.Result} {run.WinMonth}");
            Assert.That(run.StateHash(), Is.EqualTo(Expected.FinalHash));
        }

        [Test]
        public void BalancedWinsManySeedsOthersNever()
        {
            var rules = CityRules.Default;
            var months = Enumerable.Range(1, 20).Select(seed => Mayor.PlayCore(rules, seed, MayorStrategy.Balanced)).ToArray();
            foreach (var run in months) { Assert.That(run.Result, Is.EqualTo(CityOutcome.Won), $"シード {run.Seed}"); }
            TestContext.Out.WriteLine("勝った月：" + string.Join(", ", months.Select(r => r.WinMonth)));
            for (var seed = 1; seed <= 10; seed++)
            {
                Assert.That(Mayor.PlayCore(rules, seed, MayorStrategy.NoPlant).Result, Is.Not.EqualTo(CityOutcome.Won), $"発電所なし・シード {seed}");
                Assert.That(Mayor.PlayCore(rules, seed, MayorStrategy.ResidentialOnly).Result, Is.Not.EqualTo(CityOutcome.Won), $"住宅だけ・シード {seed}");
            }
        }

        [Test]
        public void MayorDecisionsDependOnlyOnState()
        {
            // 判断は試合の状態だけで決まる：複製に聞いても同じ手
            var run = Mayor.PlayCore(CityRules.Default, 4, MayorStrategy.Balanced);
            var mid = new CityRun(CityRules.Default, 4);
            for (var i = 0; i < 600; i++)
            {
                if (mid.Ticks % 5 == 0 && Mayor.Decide(mid, MayorStrategy.Balanced) is { } cmd)
                {
                    var copy = mid.Clone();
                    Assert.That(Mayor.Decide(copy, MayorStrategy.Balanced)?.ToString(), Is.EqualTo(cmd.ToString()));
                    Assert.That(mid.Build(cmd.Tool, cmd.From, cmd.To).Accepted, Is.True);
                }

                mid.Tick();
            }

            Assert.That(run.Finished, Is.True);
        }

        [Test]
        public void DroppedBuildIsCountedNotFailed()
        {
            var flow = new CityFlow(new CityConfig(), 5);
            var mayor = new Mayor();
            foreach (var i in mayor.Next(flow)) { flow.Enqueue(i); }
            flow.FlushIntents();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));
            var sent = mayor.Next(flow);
            Assert.That(sent.Count, Is.EqualTo(1), "最初の建設");
            Assert.That(mayor.Pending, Is.True);

            // 送った建設が当たる前に一時停止した：捨てられた建設は失敗ではなく届かずに数える
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            foreach (var i in sent) { flow.Enqueue(i); }
            flow.FlushIntents();
            mayor.Verify(flow);
            Assert.That(mayor.Pending, Is.False);
            Assert.That(mayor.Dropped, Is.EqualTo(1));
            Assert.That(mayor.Failures, Is.Empty);
        }

        private static class Expected
        {
            public const uint FinalHash = 0x83BE9270u;
        }
    }
}
