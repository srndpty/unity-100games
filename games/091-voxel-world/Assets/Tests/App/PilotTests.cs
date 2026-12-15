using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// 操縦役と達成可能性：石まで掘る・境界に置く・20 個置く・保存再読込・6 種を掘る・自動保存・結果・続けて建築、を
    /// 実際の入力の経路で通す。操縦役の照合（外で進んだ Tick・送っていない入力・変わった保存）が働くことも確かめる。
    /// </summary>
    public sealed class PilotTests
    {
        private static bool Mentions(Pilot pilot, string text)
        {
            foreach (var failure in pilot.Failures)
            {
                if (failure.Contains(text, System.StringComparison.Ordinal)) { return true; }
            }

            return false;
        }

        [Test]
        public void PilotCompletesLoop()
        {
            var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            Assert.That(pilot.RunToEnd(), Is.True, string.Join(" / ", pilot.Failures));
            var run = flow.Run!;
            Assert.That(run.PlacedCount, Is.GreaterThanOrEqualTo(20));
            Assert.That(run.Goal.PlacedAcrossChunk, Is.True);
            Assert.That(run.Goal.PlacedEnough, Is.True);
            Assert.That(run.Goal.MinedAllKinds, Is.True, "6 種すべてを実際の入力で掘った");
            Assert.That(run.GoalTick, Is.GreaterThanOrEqualTo(0));
            Assert.That(flow.HasSave, Is.True, "達成で自動保存した");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "結果の画面から続けて建築する");
            Assert.That(flow.Records.Count, Is.GreaterThan(0));
        }

        /// <summary>操縦役の外で 1 Tick 進めると、照合で失敗になる。</summary>
        [Test]
        public void PilotDetectsTickOutsideIt()
        {
            var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            while (pilot.Phase != PilotPhase.PlaceLine) { pilot.Step(); }
            flow.StepOneTick();
            pilot.RunToEnd();
            Assert.That(Mentions(pilot, "操縦役の外で Flow が進んだ"), Is.True, string.Join(" / ", pilot.Failures));
        }

        /// <summary>操縦役の送っていない入力が Tick に当たると、記録の照合で失敗になる。</summary>
        [Test]
        public void PilotDetectsForeignInput()
        {
            var flow = new VoxelFlow(new VoxelConfig(), new FlowSettings(), new MemorySaveStore(), 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            while (pilot.Phase != PilotPhase.PlaceLine) { pilot.Step(); }
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Right, true);
            pilot.Step();
            Assert.That(Mentions(pilot, "入力が送った操作と違う"), Is.True, string.Join(" / ", pilot.Failures));
        }

        /// <summary>保存してから読み込むまでに保存の中身が別の進行に変わると、保存再読込の照合で失敗になる。</summary>
        [Test]
        public void PilotDetectsChangedReload()
        {
            var config = new VoxelConfig();
            var store = new MemorySaveStore();
            var flow = new VoxelFlow(config, new FlowSettings(), store, 2026);
            flow.Start(0);
            var pilot = new Pilot(flow);
            while (!(pilot.Phase == PilotPhase.SaveAndReload && flow.Screen == FlowScreen.Title)) { pilot.Step(); }
            Assert.That(SaveCodec.TryDecode(store.Content, config, out var saved, out var error), Is.True, error);
            saved!.Step(new VoxelInput(0, 0, false, false, false, false, false, false, 0, 512, 0, false));
            store.Content = SaveCodec.Encode(saved, config);
            while (pilot.Phase == PilotPhase.SaveAndReload) { pilot.Step(); }
            Assert.That(Mentions(pilot, "保存再読込で変わった"), Is.True, string.Join(" / ", pilot.Failures));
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
            Assert.That(flow.Run!.WorldHash(), Is.EqualTo(0x3C75CFA3u), "世界");
            Assert.That(flow.Run.StateHash(), Is.EqualTo(0x626AAB3Bu), "状態");
        }

        [Test]
        public void PilotWorksForOtherSeeds()
        {
            for (var seed = 1; seed <= 20; seed++)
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
