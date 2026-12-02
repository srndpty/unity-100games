using System;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役（計画・Flow を通した照合・方針の比較）と、ビルド前の検証。</summary>
    public sealed class DispatcherTests
    {
        private static readonly string[] _networkStops = { "0-1-2-3", "5-4-3", "0-5" };
        private static readonly int[] _growDays = { 0, 1, 2 };
        private static readonly DispatchStrategy[] _strategies = { DispatchStrategy.Idle, DispatchStrategy.OneLine, DispatchStrategy.Network, DispatchStrategy.Grow };

        [Test]
        public void PlansCoverEveryShapeForDefaultMap()
        {
            var rules = MetroRules.Default;
            var network = Dispatcher.PlanFor(rules, DispatchStrategy.Network);
            Assert.That(network.Select(p => string.Join("-", p.Stops)), Is.EqualTo(_networkStops));
            var single = Dispatcher.PlanFor(rules, DispatchStrategy.OneLine).Single();
            Assert.That(single.Stops.OrderBy(s => s), Is.EqualTo(Enumerable.Range(0, 6)), "1 本は全ての駅を通る");
            Assert.That(Dispatcher.PlanFor(rules, DispatchStrategy.Idle), Is.Empty);
            Assert.That(Dispatcher.PlanFor(rules, DispatchStrategy.Grow).Select(p => p.Day), Is.EqualTo(_growDays));
        }

        [Test]
        public void FlowPilotBuildsPlannedLines([Values(1, 2)] int seed)
        {
            // 人と同じクリックとドラッグの意図で送った編集が全て狙いどおりに受理され、計画どおりの路線になる
            var config = new MetroConfig();
            var (run, pilot) = Playability.PlayFlow(config, seed, DispatchStrategy.Grow);
            Assert.That(pilot.Failures, Is.Empty);
            Assert.That(pilot.Sent, Is.EqualTo(pilot.Accepted));
            Assert.That(pilot.Done, Is.True);
            Assert.That(run.Counters.Edits, Is.EqualTo(pilot.Accepted));
            foreach (var plan in pilot.Plan) { Assert.That(run.Lines[plan.Slot]!.Stops, Is.EqualTo(plan.Stops), plan.ToString()); }
        }

        [Test]
        public void PilotResendsAfterPauseDropsItsEdit()
        {
            var flow = new MetroFlow(new MetroConfig(), 4);
            var pilot = new Dispatcher(flow.Rules, DispatchStrategy.Network);
            for (var i = 0; i < 3; i++)
            {
                foreach (var intent in pilot.Next(flow)) { flow.Enqueue(intent); }
                flow.FlushIntents();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Playing));

            // 送った直後に一時停止すると、その編集は届かない。再開した後に送り直して全て受理される
            foreach (var intent in pilot.Next(flow)) { flow.Enqueue(intent); }
            flow.Enqueue(Intent.Press(InputKey.Cancel));
            var sentBefore = pilot.Sent;
            for (var i = 0; i < 400 && !(pilot.Done && !pilot.Pending); i++)
            {
                if (i == 0)
                {
                    // 一時停止のキーを編集の前に当てる
                    var queued = flow.PickVersion;
                    flow.OnFocusChanged(false);
                    flow.OnFocusChanged(true);
                    Assert.That(flow.PickVersion, Is.Not.EqualTo(queued));
                }

                foreach (var intent in pilot.Next(flow)) { flow.Enqueue(intent); }
                flow.StepTicks(1);
            }

            pilot.Verify(flow);
            Assert.That(pilot.Sent, Is.GreaterThan(sentBefore));
            Assert.That(pilot.Dropped, Is.EqualTo(1));
            Assert.That(pilot.Accepted, Is.EqualTo(pilot.Sent - 1));
            Assert.That(pilot.Failures, Is.Empty);
            Assert.That(flow.Run!.Lines.All(l => l != null), Is.True, "3 本とも引けた");
        }

        [Test]
        public void PilotRefusesFlowWithAnotherMap()
        {
            var pilot = new Dispatcher(MetroRules.Default, DispatchStrategy.Network);
            var other = new MetroConfig();
            other.StationX[5] += 500;
            var flow = new MetroFlow(other, 1);
            Assert.Throws<ArgumentException>(() => pilot.Next(flow));
            Assert.That(pilot.Next(new MetroFlow(new MetroConfig(), 1)), Is.Not.Empty, "同じ地図の Flow には使える");
        }

        [Test]
        public void RecordsAreNotWritableByCasting()
        {
            // 操縦役の照合に使う命令の記録と失敗の一覧は、キャストしても書き換えられない
            var (_, pilot) = Playability.PlayFlow(new MetroConfig(), 1, DispatchStrategy.Network);
            var flow = new MetroFlow(new MetroConfig(), 1);
            Assert.That(flow.Log, Is.Not.InstanceOf<System.Collections.Generic.List<CommandRecord>>());
            Assert.That(pilot.Failures, Is.Not.InstanceOf<System.Collections.Generic.List<string>>());
            Assert.That(((System.Collections.Generic.IList<CommandRecord>)flow.Log).IsReadOnly, Is.True);
            Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IList<string>)pilot.Failures).Add("x"));
        }

        [Test]
        public void PlayCoreStopsExactlyAtTickLimit()
        {
            var idle = Dispatcher.PlayCore(MetroRules.Default, 3, DispatchStrategy.Idle);
            Assert.That(Dispatcher.PlayCore(MetroRules.Default, 3, DispatchStrategy.Idle, idle.Ticks).Ticks, Is.EqualTo(idle.Ticks), "ちょうど上限で終わる");
            Assert.Throws<InvalidOperationException>(() => Dispatcher.PlayCore(MetroRules.Default, 3, DispatchStrategy.Idle, idle.Ticks - 1));
        }

        [Test]
        public void NetworkBeatsSingleAndIdleOnEverySeed()
        {
            var rules = MetroRules.Default;
            foreach (var seed in Enumerable.Range(1, 10))
            {
                var network = Dispatcher.PlayCore(rules, seed, DispatchStrategy.Network);
                var grow = Dispatcher.PlayCore(rules, seed, DispatchStrategy.Grow);
                var single = Dispatcher.PlayCore(rules, seed, DispatchStrategy.OneLine);
                var idle = Dispatcher.PlayCore(rules, seed, DispatchStrategy.Idle);
                Assert.That(network.Delivered, Is.GreaterThan(single.Delivered), $"シード {seed}");
                Assert.That(network.Ticks, Is.GreaterThan(single.Ticks), $"シード {seed}");
                Assert.That(grow.Ticks, Is.GreaterThan(single.Ticks), $"シード {seed}：途中で足しても 1 本より長い");
                Assert.That(single.Ticks, Is.GreaterThan(idle.Ticks), $"シード {seed}");
                Assert.That(idle.Delivered, Is.Zero);
            }
        }

        [Test]
        public void DefaultConfigIsPlayable()
        {
            Assert.That(Playability.Check(new MetroConfig()), Is.Empty);
        }

        [Test]
        public void BrokenConfigIsNotPlayable()
        {
            Assert.That(Playability.Check(new MetroConfig { TrainCapacity = 1 }), Is.Not.Empty, "定員が少なすぎる");
            Assert.That(Playability.Check(new MetroConfig { SpawnInterval = 20 }), Is.Not.Empty, "はじめから発生が速すぎる");
        }

        [Test]
        public void FixedPilotHashMatchesOnDotNetAndMono()
        {
            var (run, _) = Playability.PlayFlow(new MetroConfig(), 20261202, DispatchStrategy.Network);
            TestContext.WriteLine($"運んだ {run.Delivered}・{run.Day + 1} 日目・ハッシュ 0x{run.StateHash():X8}");
            Assert.That(run.StateHash(), Is.EqualTo(Expected));
        }

        private const uint Expected = 0x3B15EF33u;

        [Test]
        [Explicit("方針ごとの測定（既定値の決定に使う）")]
        public void Probe()
        {
            var rules = MetroRules.Default;
            foreach (var strategy in _strategies)
            {
                var runs = Enumerable.Range(1, 20).Select(s => Dispatcher.PlayCore(rules, s, strategy)).ToArray();
                var days = runs.Select(r => (double)r.Ticks / rules.TicksPerDay).ToArray();
                TestContext.WriteLine($"{strategy}：運んだ 平均 {runs.Average(r => r.Delivered):F0}（{runs.Min(r => r.Delivered)}〜{runs.Max(r => r.Delivered)}）・日数 平均 {days.Average():F1}（{days.Min():F1}〜{days.Max():F1}）");
            }
        }
    }
}
