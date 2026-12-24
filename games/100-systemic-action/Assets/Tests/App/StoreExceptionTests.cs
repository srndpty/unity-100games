using System;
using Game.App;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>保存領域の例外。進行は変えず、例外は伝え、クリアは失わず二重に数えない。</summary>
    public sealed class StoreExceptionTests
    {
        /// <summary>
        /// 保存の結末が違っても、同じ入力と観測なら、Tick・画面・世界のハッシュ・経路・反応・ゴールがフレームごとに一致する。
        /// </summary>
        [Test]
        public void SaveNeverChangesTheRun([Values("書けない", "読めない", "破損", "読む例外", "書く例外")] string kind)
        {
            var expected = RunTrace.Of(SaveSteps.NewFlow(new ProbeStore()), out _);
            var store = new ProbeStore(kind == "破損" ? SaveSteps.Broken : SaveSteps.Saved(7, SaveSteps.Bridge));
            if (kind == "書けない") { store.Memory.WriteFailure = "書き込み不可"; }
            if (kind is "読めない" or "読む例外") { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.ReadThrows = kind == "読む例外";
            store.WriteThrows = kind == "書く例外";
            Assert.That(RunTrace.Of(flow, out var errors), Is.EqualTo(expected));
            Assert.That(errors, Is.EqualTo(kind.EndsWith("例外", StringComparison.Ordinal) ? 1 : 0));
            Assert.That(flow.Clears, Is.EqualTo(kind is "書けない" or "書く例外" ? 8 : 1));
        }

        /// <summary>保存を呼ぶ時には、画面・経路・ゴールがもう決まっている。</summary>
        [Test]
        public void TheRunIsSettledBeforeSaving()
        {
            var store = new ProbeStore();
            var flow = SaveSteps.NewFlow(store);
            store.BeforeWrite = () =>
            {
                Assert.That((flow.Screen, flow.Route), Is.EqualTo((FlowScreen.Result, CrossingRoute.Bridge)));
                Assert.That(flow.TakeEvents(), Has.Member(FlowEvent.Goal));
            };
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        /// <summary>読む・書く例外の後は受理済み。何度やり直しても 1 回だけ数える。</summary>
        [Test]
        public void ClearIsCountedOnceAfterAnException([Values(true, false)] bool onRead, [Values(1, 3)] int repeats)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Bridge));
            if (onRead) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.ReadThrows = onRead;
            store.WriteThrows = !onRead;
            Assert.That(SaveSteps.Clear(flow, CrossingRoute.FloatingPlank), Is.Not.Null);
            for (var i = 0; i < repeats; i++)
            {
                flow.ReachAltar();
                Assert.That(SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.Retry)), Is.Not.Null);
                Assert.That(SaveSteps.Says(flow, onRead ? "読む" : "書く"), Is.True, flow.Notice);
                Assert.That(flow.Outcome, Is.Null);
                Assert.That(flow.HasUnsaved, Is.True);
                Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(7, SaveSteps.Bridge)));
            }

            store.ReadThrows = store.WriteThrows = false;
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((9, SaveSteps.Both)));
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(flow.Notice, Is.Null);
        }

        /// <summary>例外で抜けても項目は作り直され、時計は進み、連打は効かない。</summary>
        [Test]
        public void MenuStaysUsableAfterAnException()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Bridge)) { WriteThrows = true };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            var tick = flow.Tick;
            var version = flow.MenuVersion;
            flow.TakeEvents();
            Assert.That(SaveSteps.Catch(() => SaveSteps.Tap(flow, FlowKey.Confirm)), Is.Not.Null);
            Assert.That(flow.Tick, Is.EqualTo(tick + 1));
            Assert.That(flow.MenuVersion, Is.GreaterThan(version));
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
            var writes = store.WriteCalls;
            for (var i = 0; i < 5; i++) { SaveSteps.Tap(flow, FlowKey.Confirm); }
            Assert.That(store.WriteCalls, Is.EqualTo(writes));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>復旧した記録に足して書くところで例外が出たら、「読めました」と知らせたままにしない。</summary>
        [Test]
        public void ExceptionAfterRecoveringLeavesNoSuccessMessage()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            store.Memory.Content = SaveSteps.Saved(7, SaveSteps.Bridge);
            store.WriteThrows = true;
            Assert.That(SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.RemakeYes)), Is.Not.Null);
            Assert.That(flow.Outcome, Is.Null);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((8, 2)));
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(7, SaveSteps.Bridge)));
        }

        /// <summary>読み直しと確認の途中の例外でも、前の画面に戻り、やり直せて、書かない。</summary>
        [Test]
        public void ExceptionWhileRereadingKeepsTheRecord([Values(true, false)] bool remake)
        {
            var store = new ProbeStore(remake ? SaveSteps.Broken : SaveSteps.Saved(7, SaveSteps.Bridge));
            if (!remake) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.ReadThrows = true;
            if (remake) { SaveSteps.Choose(flow, SaveSteps.Remake); }
            Assert.That(
                SaveSteps.Catch(() => SaveSteps.Choose(flow, remake ? SaveSteps.RemakeYes : SaveSteps.Reread)), Is.Not.Null);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(flow.Notice, Is.Not.Null);
            store.ReadThrows = false;
            store.Memory.Content = SaveSteps.Saved(7, SaveSteps.Bridge);
            SaveSteps.Choose(flow, SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((7, 1)));
            Assert.That(flow.Notice, Is.Null);
        }
    }
}
