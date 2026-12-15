using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>目標の達成から結果の画面まで：一時停止・フォーカス喪失をはさんでも移る、自動保存の失敗を伝える。</summary>
    public sealed class GoalFlowTests
    {
        private const int Seed = 42;

        private static void Tap(VoxelFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true);
            flow.Key(time, key, false);
            flow.StepOneTick();
        }

        /// <summary>足元の 1 種だけを掘れば全ての目標がそろう保存データ。読み込んで足元を向いた所まで進める。</summary>
        private static VoxelFlow OneMineFromGoal(MemorySaveStore store)
        {
            var config = new VoxelConfig();
            var world = TerrainGenerator.Generate(Seed);
            Assert.That(TerrainGenerator.TryFindSafeSpawn(world, out var x, out var y, out var z), Is.True);
            var unit = VoxelConfig.UnitsPerBlock;
            var below = world.Get(x / unit, (y / unit) - 1, z / unit);
            var kinds = new bool[BlockTiles.KindCount + 1];
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                kinds[kind] = kind != (int)below;
            }

            var run = VoxelRun.Restore(
                config, Seed, new Dictionary<int, BlockKind>(), x, y, z, 0, 0, BlockKind.Grass,
                BlockTiles.KindCount, config.PlaceGoalCount, true, kinds, 100, -1);
            store.Content = SaveCodec.Encode(run, config);
            var flow = new VoxelFlow(config, new FlowSettings(), store, Seed);
            flow.Start(0);
            Tap(flow, FlowKey.Confirm); // つづきから
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            flow.Look(flow.TimeOf(flow.Tick) + 0.001, 0, -600); // 真下を向く
            flow.StepOneTick();
            Assert.That(flow.Run!.Goal.All, Is.False);
            return flow;
        }

        private static void MineToGoal(VoxelFlow flow)
        {
            Tap(flow, FlowKey.Mine);
            Assert.That(flow.Run!.Goal.All, Is.True);
            Assert.That(flow.ResultPending, Is.True);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void GoalLeadsToResultAfterDelay()
        {
            var store = new MemorySaveStore();
            var flow = OneMineFromGoal(store);
            var writes = store.Writes;
            MineToGoal(flow);
            Assert.That(store.Writes, Is.EqualTo(writes + 1), "達成で自動保存する");
            Assert.That(flow.Notice, Is.EqualTo(Texts.GoalAchieved));
            // 待ちは達成した Tick から数える（達成した Tick を含めて GoalDelayTicks）。
            for (var i = 1; i < flow.Settings.GoalDelayTicks - 1; i++)
            {
                flow.StepOneTick();
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), $"{i}");
            }

            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.ResultPending, Is.False);
        }

        /// <summary>達成の直後に Esc で止め、待ちより長く止めてから戻っても、残りを数えて結果へ移る。</summary>
        [Test]
        public void PauseRightAfterGoalStillLeadsToResult()
        {
            var flow = OneMineFromGoal(new MemorySaveStore());
            MineToGoal(flow);
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            for (var i = 0; i < flow.Settings.GoalDelayTicks * 3; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused), "止めている間に結果へ移らない");
            Assert.That(flow.ResultPending, Is.True, "待ちは消えない");
            Tap(flow, FlowKey.Confirm); // つづける
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            for (var i = 0; i < flow.Settings.GoalDelayTicks && flow.Screen == FlowScreen.Play; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>達成の直後にフォーカスを失っても同じ。</summary>
        [Test]
        public void FocusLossRightAfterGoalStillLeadsToResult()
        {
            var flow = OneMineFromGoal(new MemorySaveStore());
            MineToGoal(flow);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            for (var i = 0; i < flow.Settings.GoalDelayTicks * 3; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.ResultPending, Is.True);
            Tap(flow, FlowKey.Confirm);
            for (var i = 0; i < flow.Settings.GoalDelayTicks && flow.Screen == FlowScreen.Play; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>自動保存に失敗したら、その理由の案内を残す（達成の案内で上書きしない）。結果の画面へは移る。</summary>
        [Test]
        public void AutosaveFailureNoticeIsKept()
        {
            var store = new MemorySaveStore();
            var flow = OneMineFromGoal(store);
            store.WriteFailure = "disk full";
            var events = new List<FlowEvent>();
            flow.TakeEvents();
            MineToGoal(flow);
            events.AddRange(flow.TakeEvents());
            Assert.That(events, Has.Member(FlowEvent.SaveFailed));
            Assert.That(flow.NoticeShown, Is.True);
            Assert.That(flow.Notice.Contains("disk full", System.StringComparison.Ordinal), Is.True, flow.Notice);
            for (var i = 0; i < flow.Settings.GoalDelayTicks && flow.Screen == FlowScreen.Play; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Notice.Contains("disk full", System.StringComparison.Ordinal), Is.True, "結果の画面でも理由が読める");
        }
    }
}
