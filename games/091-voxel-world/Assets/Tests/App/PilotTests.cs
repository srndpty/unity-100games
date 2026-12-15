using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>操縦役と達成可能性：掘る・境界に置く・20 個置く・保存再読込を通す。</summary>
    public sealed class PilotTests
    {
        [Test]
        public void PilotCompletesLoop()
        {
            var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            Assert.That(pilot.RunToEnd(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Run!.PlacedCount, Is.GreaterThanOrEqualTo(20));
            Assert.That(flow.Run.Goal.PlacedAcrossChunk, Is.True);
            Assert.That(flow.Run.Goal.PlacedEnough, Is.True);
            Assert.That(flow.Run.MinedCount, Is.GreaterThanOrEqualTo(3));
        }

        /// <summary>
        /// ルールは整数と Tick だけなので、Mono（Unity）と .NET で通しの結果が一致する。固定値で両環境を照合する。
        /// 規則・地形生成・操縦役を変えたら値を取り直す。
        /// </summary>
        [Test]
        public void PilotEndsWithFixedHashes()
        {
            var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            Assert.That(pilot.RunToEnd(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Run!.WorldHash(), Is.EqualTo(0xA0B032E3u), "世界");
            Assert.That(flow.Run.StateHash(), Is.EqualTo(0x79E96750u), "状態");
        }

        [Test]
        public void PilotWorksForOtherSeeds()
        {
            foreach (var seed in new[] { 1, 42, 777 })
            {
                var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), new MemorySaveStore(), seed);
                flow.Start(0);
                var pilot = new Pilot(flow);
                Assert.That(pilot.RunToEnd(), Is.True, $"seed={seed}: " + string.Join(" / ", pilot.Failures));
            }
        }

        [Test]
        public void GoalIsReachableForManySeeds()
        {
            var failures = Playability.CheckSeeds(1, 30);
            Assert.That(failures, Is.Empty, string.Join(" / ", failures));
        }
    }
}
