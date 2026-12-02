using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>操縦役（人と同じ入力で組む）と、遊べるかの検証。</summary>
    public sealed class ForemanTests
    {
        /// <summary>操縦役で比を合わせた配置を組んで決着まで進める（毎回の判断の後に入力を当ててから 1 刻み）。</summary>
        private static (FactoryFlow Flow, Foreman Foreman) PlayThrough(Blueprints.Plan plan, double fps = 0)
        {
            var flow = new FactoryFlow(new FactoryConfig());
            flow.StartNew();
            var foreman = new Foreman(Blueprints.Commands(flow.Rules.Map, plan));
            if (fps <= 0)
            {
                for (var i = 0; i < 20_000 && flow.Screen == FlowScreen.Playing; i++)
                {
                    foreman.Act(flow);
                    flow.Step(1);
                }
            }
            else
            {
                // 実時間のフレームで回す（入力に時刻を付けて、その時刻を含む刻みに効かせる）
                var t = 0.0;
                for (var i = 0; i < 200_000 && flow.Screen == FlowScreen.Playing; i++)
                {
                    t += 1.0 / fps;
                    foreman.Act(flow, t);
                    flow.Advance(t);
                }
            }

            return (flow, foreman);
        }

        [Test]
        public void ForemanBuildsWithTheSameInputsAsAPlayerAndWins()
        {
            var (flow, foreman) = PlayThrough(Blueprints.Plan.Balanced);
            Assert.That(foreman.Failures, Is.Empty);
            Assert.That(foreman.Rejected + foreman.Mismatched + foreman.Lost, Is.Zero);
            Assert.That(foreman.Finished, Is.True);
            Assert.That(foreman.Succeeded, Is.True);
            Assert.That(foreman.Resumed, Is.True);
            Assert.That((foreman.Processed, foreman.Accepted), Is.EqualTo((flow.Executed, flow.Executed)));
            var run = flow.Run!;
            Assert.That(run.Result, Is.EqualTo(FactoryOutcome.Won));
            Assert.That(run.Stars, Is.EqualTo(3));
            Assert.That(flow.Executed, Is.EqualTo(Blueprints.Commands(flow.Rules.Map, Blueprints.Plan.Balanced).Count), "命令の数は計画と同じ（余分な命令を送らない）");

            // 時間を止めて組んだので、組み終えるまで Core は進んでいない。結果は Core に直接組んだときと同じ
            var direct = Playability.Simulate(flow.Rules, Blueprints.Plan.Balanced);
            Assert.That(run.WonAt, Is.EqualTo(direct.Ticks));
            Assert.That(flow.Cues.Win, Is.EqualTo(1));
            Assert.That(flow.Cues.Deliver, Is.EqualTo(run.Rules.Target));
        }

        [Test]
        public void ForemanResultIsTheSameAtAnyFrameRate()
        {
            var hashes = new List<uint>();
            foreach (var fps in new[] { 30.0, 60.0, 144.0, 240.0 })
            {
                var (flow, foreman) = PlayThrough(Blueprints.Plan.Balanced, fps);
                Assert.That(foreman.Failures, Is.Empty, $"{fps} fps");
                Assert.That(flow.Run!.Result, Is.EqualTo(FactoryOutcome.Won), $"{fps} fps");
                hashes.Add(flow.Run.StateHash());
            }

            Assert.That(hashes, Is.All.EqualTo(hashes[0]));
            Assert.That(hashes[0], Is.EqualTo(BalancedHash), $"0x{hashes[0]:X8}（.NET と Mono で同じ固定値）");
        }

        private const uint BalancedHash = 0xD3DCBB42;

        [Test]
        public void ForemanRestartsInANewGame()
        {
            var flow = new FactoryFlow(new FactoryConfig());
            flow.StartNew();
            var foreman = new Foreman(Blueprints.Commands(flow.Rules.Map, Blueprints.Plan.Balanced));
            for (var i = 0; i < 20; i++)
            {
                foreman.Act(flow);
                flow.Step(1);
            }

            // 途中でタイトルへ戻って始め直しても、最初から組み直して同じ結果になる
            foreach (var key in new[] { InputKey.Cancel, InputKey.Down, InputKey.Confirm, InputKey.Confirm })
            {
                flow.Enqueue(Intent.Press(key));
                flow.FlushIntents();
            }
            Assert.That(flow.Serial, Is.EqualTo(2));
            for (var i = 0; i < 20_000 && flow.Screen == FlowScreen.Playing; i++)
            {
                foreman.Act(flow);
                flow.Step(1);
            }

            Assert.That(foreman.Failures, Is.Empty);
            Assert.That(foreman.Succeeded, Is.True);
            Assert.That(flow.Run!.WonAt, Is.EqualTo(Playability.Simulate(flow.Rules, Blueprints.Plan.Balanced).Ticks));
        }

        [Test]
        public void ForemanFinishesOnlyAfterTheTimeActuallyMoves()
        {
            var flow = new FactoryFlow(new FactoryConfig());
            flow.StartNew();
            var plan = Blueprints.Commands(flow.Rules.Map, Blueprints.Plan.Balanced);
            var foreman = new Foreman(plan);
            for (var i = 0; i < 20_000; i++)
            {
                foreman.Act(flow);
                if (foreman.Processed == plan.Count) { break; }
                flow.Step(1);
            }

            // 最後の命令を照合した判断で Space をためる。ためただけではまだ終わりにしない
            Assert.That(foreman.Processed, Is.EqualTo(plan.Count));
            Assert.That(flow.Speed, Is.EqualTo(GameSpeed.Stopped));
            Assert.That(foreman.Finished, Is.False, "Space をためただけ");
            Assert.That(foreman.Resumed, Is.False);
            flow.Step(1);
            Assert.That(flow.Speed, Is.Not.EqualTo(GameSpeed.Stopped));
            foreman.Act(flow);
            Assert.That(foreman.Resumed, Is.True, "時間が動いたのを見てから");
            Assert.That(foreman.Finished && foreman.Succeeded, Is.True);
        }

        [Test]
        public void ForemanGivesUpResumingWhenTheTimeNeverMoves()
        {
            // 時間を動かす Space を毎回止める（同じ判断の後に Space をもう一度ためる）と、送り直しの上限で失敗に数えて終える
            var flow = new FactoryFlow(new FactoryConfig());
            flow.StartNew();
            var foreman = new Foreman(System.Array.Empty<FactoryCommand>());
            for (var i = 0; i < 20 && !foreman.Finished; i++)
            {
                foreman.Act(flow);
                if (flow.Speed == GameSpeed.Stopped) { flow.Enqueue(Intent.Press(InputKey.Stop)); }
                flow.Step(1);
            }

            Assert.That(foreman.Finished, Is.True);
            Assert.That(foreman.Resumed, Is.False);
            Assert.That(foreman.Succeeded, Is.False);
            Assert.That(foreman.Failures, Has.Count.EqualTo(1));
        }

        [Test]
        public void ForemanCountsRejectedCommands()
        {
            var flow = new FactoryFlow(new FactoryConfig());
            flow.StartNew();
            var cell = flow.Rules.Map.CellOf(8, 4);
            var plan = new[] { FactoryCommand.Place(BuildingKind.Miner, cell, Dir.Up), FactoryCommand.PlaceBelts(cell, cell, true, Dir.Left) };
            var foreman = new Foreman(plan);
            for (var i = 0; i < 20; i++)
            {
                foreman.Act(flow);
                flow.Step(1);
            }

            Assert.That(foreman.Rejected, Is.EqualTo(1), "鉱床でない所の採掘機");
            Assert.That(foreman.Failures.Count, Is.EqualTo(1));
            Assert.That(foreman.Finished, Is.True, "処理は終えた");
            Assert.That(foreman.Succeeded, Is.False, "が、狙いどおりではない");
            Assert.That((foreman.Processed, foreman.Accepted), Is.EqualTo((2, 1)));
            Assert.That(flow.Run!.BuildingAt(cell)!.Dir, Is.EqualTo(Dir.Left));

            // 数は試合ごと：始め直した試合で同じ拒否が起きても 1 のまま（前の試合の分を足さない）
            foreach (var key in new[] { InputKey.Cancel, InputKey.Down, InputKey.Confirm, InputKey.Confirm })
            {
                flow.Enqueue(Intent.Press(key));
                flow.FlushIntents();
            }

            Assert.That(flow.Serial, Is.EqualTo(2));
            for (var i = 0; i < 20; i++)
            {
                foreman.Act(flow);
                flow.Step(1);
            }

            Assert.That((foreman.Rejected, foreman.Failures.Count, foreman.Processed, foreman.Accepted), Is.EqualTo((1, 1, 2, 1)));
        }

        // ---- 遊べるかの検証 ----

        [Test]
        public void DefaultConfigIsPlayable()
        {
            Assert.That(Playability.Check(new FactoryConfig()), Is.Empty);
        }

        [Test]
        public void PlansMeetTheirIntent()
        {
            var rules = FactoryRules.Default;
            var balanced = Playability.Simulate(rules, Blueprints.Plan.Balanced);
            var iron = Playability.Simulate(rules, Blueprints.Plan.IronShort);
            var one = Playability.Simulate(rules, Blueprints.Plan.OneAssembler);
            Assert.That((iron.Bottleneck, iron.Reason), Is.EqualTo(((Stage?)Stage.SmeltIron, BottleneckReason.CapacityLimited)), "鉄の精錬が 1 台ならそこがボトルネック");
            Assert.That((one.Bottleneck, one.Reason), Is.EqualTo(((Stage?)Stage.Assemble, BottleneckReason.CapacityLimited)), "組立機が 1 台ならそこがボトルネック");
            Assert.That(iron.Rejected + one.Rejected, Is.Zero);
            Assert.That(iron.Ticks, Is.GreaterThan(balanced.Ticks));
            Assert.That(one.Ticks, Is.GreaterThan(balanced.Ticks));
            Assert.That(Playability.Simulate(rules, Blueprints.Plan.Nothing).Outcome, Is.EqualTo(FactoryOutcome.TimeUp));
        }

        [Test]
        public void BrokenProductSettingsAreCaught()
        {
            Assert.That(Playability.Check(new FactoryConfig { ThreeStarTicks = 500, TwoStarTicks = 1900 }), Is.Not.Empty, "星 3 に届かない");
            Assert.That(Playability.Check(new FactoryConfig { MaxAssemblers = 1 }), Is.Not.Empty, "配置が置けない");
            Assert.That(Playability.Check(new FactoryConfig { AssembleTicks = 2000 }), Is.Not.Empty, "勝てない");
            Assert.That(Playability.Check(new FactoryConfig { Target = 0 }), Is.Not.Empty, "Core の検証も通す");

            // 採掘が遅いと、鉄の精錬を 1 台にしてもボトルネックは採掘のまま（比較の配置が狙いの工程を律速にしない）
            var slowMine = Playability.Check(new FactoryConfig { MineTicks = 300 });
            Assert.That(slowMine.Any(e => e.Contains("鉄の精錬が 1 台の配置のボトルネックが精錬（鉄）にならない", StringComparison.Ordinal)), Is.True, string.Join("\n", slowMine));
            Assert.That(slowMine.Any(e => e.Contains("組立機が 1 台の配置のボトルネックが組立にならない", StringComparison.Ordinal)), Is.True, string.Join("\n", slowMine));
        }
    }
}
