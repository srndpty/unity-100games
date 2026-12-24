using System;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存せずに離れる確認が、最後に残した所から後に達成した目標だけを名前で示すこと。</summary>
    public sealed class LostGoalTests
    {
        private const string Full = "容量が足りません";
        private const string Water = "水をためる";
        private const string Wood = "木を燃やす";
        private const string Sand = "砂山を積む";

        /// <summary>初めの地形が水と砂山の目標を満たしている設定。判定は塗るか Tick が進むまで行われない。</summary>
        private static SandConfig Easy(bool sand = true) => new() { WaterGoalCount = 1, SandGoalHeight = sand ? 1 : 42 };

        private static SandFlow New(SandConfig config, ISaveStore store)
        {
            var flow = new SandFlow(config, new FlowSettings(), store, 7);
            flow.Start(0);
            return flow;
        }

        /// <summary>時間を止めて初期化し、まだ何も判定していない世界にする。</summary>
        private static SandFlow Frozen(SandConfig config, ProbeStore store)
        {
            var flow = New(config, store);
            StartNew(flow);
            Tap(flow, FlowKey.PauseToggle);
            Press(flow, FlowKey.Digit5);
            Tap(flow, FlowKey.Reset);
            Assert.That((flow.Run!.World.Tick, flow.HasUnsaved), Is.EqualTo((0L, false)));
            Assert.That(flow.Run.Goal, Is.EqualTo(new GoalState(false, false, false)));
            return flow;
        }

        /// <summary>何も塗り替えないブラシ（石の上に石）。</summary>
        private static void PaintNothing(SandFlow flow)
        {
            var before = (flow.Run!.World.Tick, flow.Run.World.EditedCells, flow.Run.World.Hash());
            Press(flow, FlowKey.Digit5);
            Brush(flow, 0, 0);
            flow.StepOneTick();
            Assert.That((flow.Run.World.Tick, flow.Run.World.EditedCells, flow.Run.World.Hash()), Is.EqualTo(before));
        }

        /// <summary>保存に失敗させてから「保存せずにタイトルへ」を選び、確認の文を返す。</summary>
        private static string Leave(SandFlow flow, ProbeStore store)
        {
            store.Memory.WriteFailure = Full;
            Assert.That(flow.SaveNow(), Is.False);
            if (flow.Screen == FlowScreen.Result) { Pick(flow, Texts.LeaveWithoutSaving); }
            else { Pause(flow, Texts.LeaveWithoutSaving); }
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Leave));
            return flow.ConfirmMessage;
        }

        /// <summary>失うと書いてある目標が、ちょうどこれだけであること。</summary>
        private static void AssertLost(string message, params string[] goals)
        {
            var line = $"\n失う目標の達成：{string.Join("・", goals)}\n";
            Assert.That(message.Contains(line, StringComparison.Ordinal), Is.EqualTo(goals.Length > 0), message);
            Assert.That(message.Contains("失う目標の達成", StringComparison.Ordinal), Is.EqualTo(goals.Length > 0), message);
        }

        /// <summary>時間も編集の数も変わらず、目標だけを達成したとき。</summary>
        [Test]
        public void GoalsReachedWithoutAnyOtherChangeAreNamed([Values(false, true)] bool both)
        {
            var store = new ProbeStore();
            var flow = Frozen(Easy(both), store);
            PaintNothing(flow);
            Assert.That(flow.HasUnsaved, Is.True);
            var message = Leave(flow, store);
            Assert.That(message.Contains("失う分：0.0 秒、編集 0 セル\n", StringComparison.Ordinal), Is.True, message);
            AssertLost(message, both ? new[] { Water, Sand } : new[] { Water });
            No(flow);
            Pick(flow, Texts.LeaveWithoutSaving);
            Assert.That(flow.ConfirmMessage, Is.EqualTo(message));
            Yes(flow);
            Assert.That((flow.Screen, store.Memory.Content), Is.EqualTo((FlowScreen.Title, default(string))));
        }

        /// <summary>始めた世界で達成した目標は、全て失う。</summary>
        [Test]
        public void NewWorldLosesEveryGoalItReached()
        {
            var store = new ProbeStore();
            var flow = New(Easy(), store);
            StartNew(flow);
            AssertLost(Leave(flow, store), Water, Sand);
        }

        /// <summary>続きからの世界では、セーブにある目標は失わない。その後に達成した分だけを示す。</summary>
        [Test]
        public void ContinuedWorldLosesOnlyTheGoalsReachedSince([Values(false, true)] bool more)
        {
            var config = Easy(more);
            var start = new SandRun(config, 7);
            var saved = SaveCodec.Encode(SandRun.Restore(start.World, start.InitialWood, new GoalState(true, false, false), -1), config);
            var store = new ProbeStore(saved);
            var flow = New(config, store);
            Pick(flow, Texts.Continue);
            Wait(flow, 3);
            Assert.That(flow.Run!.Goal.WaterPooled, Is.True);
            AssertLost(Leave(flow, store), more ? new[] { Sand } : Array.Empty<string>());
        }

        /// <summary>一度保存した目標は、その後に離れても失わない。</summary>
        [Test]
        public void SavedGoalsAreNotLost()
        {
            var store = new ProbeStore();
            var flow = Frozen(Easy(), store);
            PaintNothing(flow);
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That(flow.HasUnsaved, Is.False);
            Tap(flow, FlowKey.StepOnce);
            AssertLost(Leave(flow, store));
        }

        /// <summary>失う時間は、始めからではなく、続きから始めたセーブの後だけを数える。</summary>
        [Test]
        public void LostTimeIsCountedFromTheSave()
        {
            var store = new ProbeStore(AlmostDone());
            var flow = Continue(store);
            Tap(flow, FlowKey.PauseToggle);
            while (flow.Run!.World.Tick < 160) { Tap(flow, FlowKey.StepOnce); }
            var message = Leave(flow, store);
            Assert.That(message.Contains("失う分：1.0 秒、編集 0 セル\n", StringComparison.Ordinal), Is.True, message);
        }

        /// <summary>初期化すると、前の盤面で達成した目標は数えない。</summary>
        [Test]
        public void GoalsBeforeAResetAreNotCounted()
        {
            var store = new ProbeStore();
            var flow = Frozen(Easy(sand: false), store);
            PaintNothing(flow);
            Tap(flow, FlowKey.Reset);
            Assert.That(flow.HasUnsaved, Is.False);
            store.Memory.WriteFailure = Full;
            Assert.That(flow.SaveNow(), Is.False);
            Pause(flow, Texts.LeaveWithoutSaving);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "失う物がなければ確かめない");
        }

        /// <summary>保存したはずの世界を確かめられなくなったら（印が既定値）、始めからの全てを失う。</summary>
        [Test]
        public void EverythingIsLostWhenTheSavedWorldIsGone()
        {
            var store = new ProbeStore(AlmostDone());
            var flow = Finished(store);
            store.AfterWrite = () => store.Memory.Content = World(8);
            Pick(flow, Texts.NewWorld);
            Assert.That((flow.Screen, flow.HasUnsaved), Is.EqualTo((FlowScreen.Result, true)));
            Pick(flow, Texts.LeaveWithoutSaving);
            AssertLost(flow.ConfirmMessage, Water, Wood, Sand);
            Assert.That(flow.ConfirmMessage.Contains("編集 529 セル", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
        }
    }
}
