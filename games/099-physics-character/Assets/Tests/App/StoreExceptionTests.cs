using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存領域と合算の例外。進行は変えず、例外は伝え、クリアは失わず二重に数えない。</summary>
    public sealed class StoreExceptionTests
    {
        /// <summary>保存の結末が違っても、同じ入力と観測なら、時計・クリアタイム・区間・画面が Tick ごとに一致する。</summary>
        [Test]
        public void SaveNeverChangesTheRun()
        {
            var expected = Trace(new ProbeStore(), out _);
            foreach (var kind in new[] { "書けない", "読めない", "破損", "読む例外", "書く例外" })
            {
                var store = new ProbeStore(kind == "破損" ? SaveSteps.Broken : SaveSteps.Saved(3000, 7));
                if (kind == "書けない") { store.Memory.WriteFailure = "書き込み不可"; }
                if (kind is "読めない" or "読む例外") { store.Memory.ReadFailure = "ロック中"; }
                var flow = SaveSteps.NewFlow(store);
                store.ThrowOnRead = kind == "読む例外";
                store.ThrowOnWrite = kind == "書く例外";
                Assert.That(Trace(flow, out var errors), Is.EqualTo(expected), kind);
                Assert.That(errors, Is.EqualTo(kind.EndsWith("例外", StringComparison.Ordinal) ? 1 : 0), kind);
                Assert.That(flow.Clears, Is.EqualTo(kind is "書けない" or "書く例外" ? 8 : 1), kind);
            }
        }

        /// <summary>操縦役の通し。固定値は移行前のコードで採った（Tick・時計・毎 Tick の状態のハッシュ）。</summary>
        [Test]
        public void PilotRunMatchesTheRunBeforeTheMigration()
        {
            var flow = SaveSteps.NewFlow(new ProbeStore());
            var pilot = new Pilot(flow);
            var hash = 0L;
            for (var i = 0; i < 600 && !pilot.Done; i++)
            {
                pilot.Step();
                hash = unchecked((hash * 31) + flow.Session.Hash() + (int)flow.Screen);
            }

            Assert.That(pilot.Finish(), Is.True);
            Assert.That(flow.Tick, Is.EqualTo(7));
            Assert.That(flow.Session.ElapsedTicks, Is.EqualTo(5));
            Assert.That(flow.BestTicks, Is.EqualTo(5));
            Assert.That(hash.ToString("X", System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo("33BF633C7444E846"));
        }

        private static string[] Trace(ProbeStore store, out int errors) => Trace(SaveSteps.NewFlow(store), out errors);

        private static string[] Trace(GripFlow flow, out int errors)
        {
            var lines = new List<string>();
            var failed = 0;
            void Do(Action action)
            {
                if (SaveSteps.Catch(action) != null) { failed++; }
                var goals = flow.TakeEvents().Count(e => e == FlowEvent.Goal);
                lines.Add($"{flow.Tick} {flow.Screen} {flow.Session.Section} {flow.Session.ElapsedTicks} {flow.Session.Hash()} {goals}");
            }

            flow.MenuClick(0.01, flow.MenuVersion, 0);
            for (var frame = 1; frame <= 400; frame++)
            {
                var now = frame * 0.0173;
                Do(() => flow.Advance(now));
                if (frame == 50) { Do(() => flow.FocusLost(now)); }
                if (frame == 90) { flow.MenuClick(now, flow.MenuVersion, 0); }
                if (frame == 100) { Do(() => flow.ObserveSwitch(true)); }
                if (frame == 120) { Do(() => flow.ObserveSection(0, now)); }
                if (frame == 150) { Do(() => flow.ObserveSection(1, now)); }
                if (frame >= 300) { Do(() => flow.ObserveSection(2, now)); }
            }

            errors = failed;
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            return lines.ToArray();
        }

        /// <summary>保存に時間がかかっても、ベストタイムはゴールした時刻のまま。</summary>
        [Test]
        public void SlowSaveDoesNotMoveTheClearTime()
        {
            var store = new ProbeStore();
            var flow = SaveSteps.NewFlow(store);
            store.BeforeWrite = () => Assert.That((flow.Screen, flow.Session.ElapsedTicks), Is.EqualTo((FlowScreen.Result, 5000L)));
            SaveSteps.Clear(flow, 5000);
            flow.Advance(100000);
            flow.ObserveSection(2, 100000);
            Assert.That(flow.Session.ElapsedTicks, Is.EqualTo(5000));
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, 1)));
        }

        /// <summary>読む・書く例外の後は受理済み。何度やり直しても 1 回だけ数える。</summary>
        [Test]
        public void ClearIsCountedOnceAfterAnException([Values(true, false)] bool onRead, [Values(1, 3)] int repeats)
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            if (onRead) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.ThrowOnRead = onRead;
            store.ThrowOnWrite = !onRead;
            Assert.That(SaveSteps.Clear(flow, 2500), Is.Not.Null);
            for (var i = 0; i < repeats; i++)
            {
                flow.ObserveSection(2, 999);
                Assert.That(SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.Retry)), Is.Not.Null);
                Assert.That(SaveSteps.Says(flow, onRead ? "読む" : "書く"), Is.True, flow.Notice);
                Assert.That(flow.Outcome, Is.Null);
                Assert.That(flow.HasUnsaved, Is.True);
                Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(3000, 7)));
            }

            store.ThrowOnRead = store.ThrowOnWrite = false;
            SaveSteps.Clear(flow, 2600);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((2500L, 9)));
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(flow.Notice, Is.Null);
        }

        /// <summary>
        /// 合算の例外では受理されない。差分は残り、次に渡し直されて 1 回だけ数える。
        /// 製品の合算は例外を出さないので、テストの口から起こす。
        /// </summary>
        [Test]
        public void RejectedClearIsKeptAndRecordedLater([Values("再試行", "次のクリア")] string next)
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            var fail = false;
            var flow = new GripFlow(new GripConfig(), new FlowSettings(), store, (a, b) =>
                fail ? throw new NotSupportedException("足す") : GripRecord.Merge(a, b));
            flow.Start(0);
            fail = true;
            Assert.That(SaveSteps.Clear(flow, 2500), Is.Not.Null);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That(flow.Clears, Is.EqualTo(7), "まだ受理されていない");
            Assert.That(SaveSteps.Clear(flow, 2400), Is.Not.Null);
            Assert.That(SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.Retry)), Is.Not.Null);
            fail = false;
            if (next == "再試行") { SaveSteps.Choose(flow, SaveSteps.Retry); }
            else { SaveSteps.Clear(flow, 2600); }
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((2400L, next == "再試行" ? 9 : 10)));
            Assert.That(flow.HasUnsaved, Is.False);
            SaveSteps.Clear(flow, 2600);
            Assert.That(flow.Clears, Is.EqualTo(next == "再試行" ? 10 : 11), "渡し直した分を二重に数えない");
        }

        /// <summary>
        /// 未受理のクリアは、つくりなおしで書く中身にも確認の文にも入らない。先に再試行させ、受理されてから選ばせる（レビュー P3-1）。
        /// </summary>
        [Test]
        public void RemakeIsOfferedOnlyAfterEveryClearIsAccepted([Values(true, false)] bool fromTitle)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var fail = false;
            var flow = new GripFlow(new GripConfig(), new FlowSettings(), store, (a, b) =>
                fail ? throw new NotSupportedException("足す") : GripRecord.Merge(a, b));
            flow.Start(0);
            SaveSteps.Clear(flow, 2600);
            Assert.That(flow.CurrentItems, Has.Member(SaveSteps.Remake));
            fail = true;
            Assert.That(SaveSteps.Clear(flow, 2500), Is.Not.Null);
            if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            for (var i = 0; i < 2; i++)
            {
                Assert.That(flow.HasUnsaved, Is.True);
                Assert.That(flow.CurrentItems, Has.Member(SaveSteps.Retry));
                Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake), "確認の文にない未保存が残る");
                Assert.That(SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.Retry)), Is.Not.Null);
            }

            fail = false;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Broken), "再試行では上書きしない");
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((2500L, 2)), "確認の文に出る値");
            SaveSteps.Choose(flow, SaveSteps.Remake);
            flow.TakeEvents();
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.Saved }));
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((2500L, 2)));
            SaveSteps.Clear(flow, 2700);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((2500L, 3)));
        }

        /// <summary>例外で抜けても項目は作り直され、時計は進み、連打は効かない。</summary>
        [Test]
        public void MenuStaysUsableAfterAnException()
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7)) { ThrowOnWrite = true };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 2500);
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            var tick = flow.Tick;
            var version = flow.MenuVersion;
            flow.TakeEvents();
            Assert.That(SaveSteps.Catch(() => SaveSteps.Tap(flow, FlowKey.Confirm)), Is.Not.Null);
            Assert.That(flow.Tick, Is.EqualTo(tick + 1));
            Assert.That(flow.MenuVersion, Is.GreaterThan(version));
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
            var writes = store.Writes;
            for (var i = 0; i < 5; i++) { SaveSteps.Tap(flow, FlowKey.Confirm); }
            Assert.That(store.Writes, Is.EqualTo(writes));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>復旧した記録に足して書くところで例外が出たら、「読めました」と知らせたままにしない。</summary>
        [Test]
        public void ExceptionAfterRecoveringLeavesNoSuccessMessage()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            store.Memory.Content = SaveSteps.Saved(3000, 7);
            store.ThrowOnWrite = true;
            Assert.That(SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.RemakeYes)), Is.Not.Null);
            Assert.That(flow.Outcome, Is.Null);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3000L, 8)));
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(3000, 7)));
        }

        /// <summary>読み直しと確認の途中の例外でも、前の画面に戻り、やり直せて、書かない。</summary>
        [Test]
        public void ExceptionWhileRereadingKeepsTheRecord([Values(true, false)] bool remake)
        {
            var store = new ProbeStore(remake ? SaveSteps.Broken : SaveSteps.Saved(3000, 7));
            if (!remake) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.ThrowOnRead = true;
            if (remake) { SaveSteps.Choose(flow, SaveSteps.Remake); }
            Assert.That(
                SaveSteps.Catch(() => SaveSteps.Choose(flow, remake ? SaveSteps.RemakeYes : SaveSteps.Reread)), Is.Not.Null);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(flow.Notice, Is.Not.Null);
            store.ThrowOnRead = false;
            store.Memory.Content = SaveSteps.Saved(3000, 7);
            SaveSteps.Choose(flow, SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3000L, 7)));
            Assert.That(flow.Notice, Is.Null);
        }
    }
}
