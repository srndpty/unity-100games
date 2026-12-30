using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>復旧のメニュー：項目の並びと各項目の動き、連打を捨てる長さの境目。期待値は共通部品から作らず、画面の文字で書く。</summary>
    public sealed class SaveMenuTests
    {
        /// <summary>
        /// 起こりうる記録の状態と画面の組。結果の画面に来た時は必ず 1 件を記録しているので、読めない記録があれば未保存も残る。
        /// 「読めない」だけ・「破損」だけは、タイトルにしか出ない。
        /// </summary>
        private static IEnumerable<object[]> Cases()
        {
            foreach (var how in new[] { "キー", "クリック" })
            {
                foreach (var state in new[] { "正常", "未保存", "読めない", "破損", "読めないと未保存", "破損と未保存" })
                {
                    yield return new object[] { state, true, how };
                }

                foreach (var state in new[] { "正常", "未保存", "読めないと未保存", "破損と未保存" })
                {
                    yield return new object[] { state, false, how };
                }
            }
        }

        /// <summary>記録の状態をそろえて画面を開く。そろわなければ失敗にする。</summary>
        private static ShrineFlow Open(string state, bool fromTitle, out ProbeStore store)
        {
            var broken = state.StartsWith("破損", StringComparison.Ordinal);
            var unsaved = state.EndsWith("未保存", StringComparison.Ordinal);
            store = new ProbeStore(broken ? SaveSteps.Broken : SaveSteps.Saved(7, 1));
            if (state.StartsWith("読めない", StringComparison.Ordinal)) { store.Memory.ReadFailure = "ロック中"; }
            if (state == "未保存") { store.Memory.WriteFailure = "書き込み不可"; }
            var flow = SaveSteps.NewFlow(store);
            if (unsaved || !fromTitle)
            {
                SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
                if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            }

            SaveSteps.Rest(flow);
            Assert.That(flow.Screen, Is.EqualTo(fromTitle ? FlowScreen.Title : FlowScreen.Result));
            Assert.That((flow.HasUnsaved, flow.IsProtected), Is.EqualTo((unsaved, state is not ("正常" or "未保存"))), state);
            return flow;
        }

        private static void Queue(ShrineFlow flow, string how, int index, double delay = 0)
        {
            var time = SaveSteps.Now(flow) + delay;
            if (how == "クリック")
            {
                flow.MenuClick(time, flow.MenuVersion, index);
                return;
            }

            flow.Key(time, FlowKey.Confirm, true, 1);
            flow.Key(time + 0.001, FlowKey.Confirm, false, 1);
        }

        /// <summary>全ての項目が、書いてある通りに動く。保存の項目の後ろにずれた項目も、元の意味のまま。</summary>
        [TestCaseSource(nameof(Cases))]
        public void EachItemDoesWhatItSays(string state, bool fromTitle, string how)
        {
            var first = Open(state, fromTitle, out _);
            var save = state switch
            {
                "未保存" or "読めないと未保存" => "保存を再試行|",
                "読めない" => "記録を読みなおす|",
                "破損" => "読めない記録をつくりなおす|",
                "破損と未保存" => "保存を再試行|読めない記録をつくりなおす|",
                _ => "",
            };
            var labels = (fromTitle ? "スタート|あそびかた|" + save : "もう一度|" + save + "タイトルへ").TrimEnd('|').Split('|');
            Assert.That(first.CurrentItems, Is.EqualTo(labels));
            for (var i = 0; i < labels.Length; i++)
            {
                var flow = Open(state, fromTitle, out var store);
                var screen = flow.Screen;
                if (how == "キー") { SaveSteps.MoveTo(flow, labels[i]); }
                var (reads, writes) = (store.ReadCalls, store.WriteCalls);
                Queue(flow, how, i);
                flow.StepOneTick();
                var expected = labels[i] switch
                {
                    "保存を再試行" => (screen, state == "未保存" ? 0 : 1, state == "未保存" ? 1 : 0),
                    "記録を読みなおす" => (screen, 1, 0),
                    "読めない記録をつくりなおす" => (FlowScreen.RemakeConfirm, 0, 0),
                    "あそびかた" => (FlowScreen.HowTo, 0, 0),
                    "タイトルへ" => (FlowScreen.Title, 0, 0),
                    _ => (FlowScreen.Play, 0, 0),
                };
                Assert.That((flow.Screen, store.ReadCalls - reads, store.WriteCalls - writes), Is.EqualTo(expected), labels[i]);
            }
        }

        /// <summary>保存の操作から 29 Tick 後までの決定は捨て、30 Tick 後から効く。捨てた決定からも、また 30 Tick 待つ。</summary>
        [Test]
        public void MashingIsDroppedForExactlyThirtyTicks(
            [Values(0, 1, 29, 30, 31)] int after, [Values("キー", "クリック")] string how, [Values(true, false)] bool fromTitle)
        {
            var flow = Open("未保存", fromTitle, out var store);
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            var (index, writes) = (flow.Cursor, store.WriteCalls);
            void PressAfter(int ticks)
            {
                for (var i = 1; i < ticks; i++) { flow.StepOneTick(); }
                Queue(flow, how, index);
                flow.StepOneTick();
            }

            if (after == 0) { Queue(flow, how, index, 0.002); }
            PressAfter(1);
            Assert.That(store.WriteCalls, Is.EqualTo(writes + 1), "最初の決定。同じ Tick の 2 回目は捨てる");
            Assert.That(flow.Cursor, Is.EqualTo(index), "失敗した後も同じ項目を選んでいる");
            if (after > 0)
            {
                PressAfter(after);
                Assert.That(store.WriteCalls, Is.EqualTo(writes + (after < 30 ? 1 : 2)));
                if (after >= 30) { return; }
                PressAfter(29);
                Assert.That(store.WriteCalls, Is.EqualTo(writes + 1), "捨てた決定から数え直す");
            }

            PressAfter(30);
            Assert.That(store.WriteCalls, Is.EqualTo(writes + 2));
        }

        /// <summary>片方の進行で保存の操作をしても、別の進行の決定は待たせない。</summary>
        [Test]
        public void MashingInOneFlowDoesNotStopAnother([Values("キー", "クリック")] string how)
        {
            var first = Open("未保存", true, out _);
            var second = Open("未保存", true, out var store);
            foreach (var flow in new[] { first, second })
            {
                SaveSteps.MoveTo(flow, SaveSteps.Retry);
            }

            Queue(first, how, first.Cursor);
            first.StepOneTick();
            var writes = store.WriteCalls;
            Queue(second, how, second.Cursor);
            second.StepOneTick();
            Assert.That(store.WriteCalls, Is.EqualTo(writes + 1));
        }

        [Test]
        public void DelayedRemakeCannotReplaceRecord([Values(true, false)] bool oldDirection,
            [Values(true, false)] bool oldDecision, [Values(true, false)] bool split)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            var old = SaveSteps.Now(flow);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
            void Send(FlowKey key, bool delayed)
            {
                var time = delayed ? old : SaveSteps.Now(flow);
                flow.Key(time, key, true);
                flow.Key(time, key, false);
            }

            flow.TakeEvents();
            var reads = store.ReadCalls;
            Send(FlowKey.Down, oldDirection);
            if (split) { flow.StepOneTick(); }
            Send(FlowKey.Confirm, oldDecision);
            flow.StepOneTick();
            var remake = !oldDirection && !oldDecision;
            Assert.That(store.WriteCalls, Is.EqualTo(remake ? 1 : 0));
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(remake ? new[] { FlowEvent.Saved } : Array.Empty<FlowEvent>()));
            if (!remake) { Assert.That(store.ReadCalls, Is.EqualTo(reads)); }
            Assert.That(flow.Screen, Is.EqualTo(oldDecision ? FlowScreen.RemakeConfirm : FlowScreen.Title));
            if (oldDecision) { Assert.That(flow.Cursor, Is.EqualTo(oldDirection ? 0 : 1)); }
            if (!remake) { Assert.That(store.Memory.Content, Is.EqualTo(SaveSteps.Broken)); }
            Assert.That(SaveSteps.NewFlow(store).IsProtected, Is.EqualTo(!remake));
        }

        [Test]
        public void QuestionUsesTheOpeningTickEnd([Values(0, 300)] int origin,
            [Values(0, 30, 60, 120)] int fps, [Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            flow.Start(origin);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var opened = flow.TimeOf(flow.Tick);
            if (fps == 0) { flow.Advance(opened + 10); }
            for (var frame = 1; frame <= fps; frame++) { flow.Advance(opened + ((double)frame / fps)); }

            flow.Key(opened + (offset * 0.0001), FlowKey.Down, true, (int)FlowKey.Down + 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(offset < 0 ? 0 : 1));
            flow.Key(opened - 0.01, FlowKey.Down, false, (int)FlowKey.Down + 1);
            flow.StepOneTick();
            SaveSteps.Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(offset < 0 ? 1 : 0));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void ReopenedQuestionRejectsPreviousClickAndHeldDirection()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var previous = flow.TimeOf(flow.Tick);
            SaveSteps.Tap(flow, FlowKey.Back);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
            flow.MenuClick(previous, flow.MenuVersion, 1);
            flow.Key(previous, FlowKey.Down, true);
            flow.Key(previous, FlowKey.Back, true);
            flow.StepOneTick();
            flow.Advance(flow.TimeOf(flow.Tick) + 10);
            for (var i = 0; i < 60; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(store.WriteCalls, Is.Zero);
            flow.FocusLost();
            SaveSteps.Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void RemakeGuardCountsOpeningTick([Values(0, 28, 29, 30, 31, 40)] int wait)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            for (var i = 0; i < wait; i++) { flow.StepOneTick(); }
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
            flow.StepOneTick();
            Assert.That(store.WriteCalls, Is.EqualTo(wait < 29 ? 0 : 1));
        }


        [Test]
        public void DelayedAnswerUsesActualGuardEnd(
            [Values("normal", "extend", "restart", "skip")] string path,
            [Values] bool click, [Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var remaining = 29;
            if (path == "extend")
            {
                for (var i = 0; i < 15; i++) { flow.StepOneTick(); }
                flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
                flow.StepOneTick();
            }

            if (path == "restart") { flow.Start(300); }
            if (path == "skip")
            {
                var before = flow.Tick;
                flow.Advance(SaveSteps.Now(flow) + 10);
                remaining -= (int)(flow.Tick - before);
            }

            flow.Key(SaveSteps.Now(flow), FlowKey.Down, true);
            for (var i = 0; i < remaining; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var time = flow.TimeOf(flow.Tick) + (offset * 0.0001);
            SaveSteps.Rest(flow);
            if (click) { flow.MenuClick(time, flow.MenuVersion, 1); }
            else { flow.Key(time, FlowKey.Confirm, true); }
            flow.StepOneTick();
            Assert.That(store.WriteCalls, Is.EqualTo(offset < 0 ? 0 : 1));
        }

        [Test]
        public void RestartDropsOldAnswer([Values(0, 300)] int origin, [Values] bool click)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            flow.Start(300 - origin);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var version = flow.MenuVersion;
            flow.Key(SaveSteps.Now(flow), FlowKey.Down, true);
            flow.StepOneTick();
            var at = origin + 0.7;
            if (click) { flow.MenuClick(at, version, 1); }
            else { flow.Key(at, FlowKey.Confirm, true); }

            flow.Start(origin);
            for (var i = 0; i < 60; i++) { flow.StepOneTick(); }
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(flow.MenuVersion, Is.EqualTo(version));
            Assert.That(flow.Cursor, Is.EqualTo(1));
            flow.Key(SaveSteps.Now(flow), FlowKey.Down, true);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.Zero);
        }

        [Test]
        public void LateAnswerCannotBlockFreshPress([Values("cancel", "direction", "approve")] string action)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var old = flow.TimeOf(flow.Tick) - 0.001;
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
            var key = action == "direction" ? FlowKey.Down : action == "cancel" ? FlowKey.Back : FlowKey.Confirm;
            flow.Key(old, key, true, 5);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.Cursor, Is.Zero);
            flow.Key(SaveSteps.Now(flow), key, true, 5);
            flow.StepOneTick();
            if (action == "direction")
            {
                Assert.That(flow.Cursor, Is.EqualTo(1));
                flow.Key(old, key, false, 5);
                flow.StepOneTick();
                flow.Key(SaveSteps.Now(flow), key, true, 5);
                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.Zero);
            }
            else { Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title)); }
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void SkippedAnswerDoesNotConsumeNextPress()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var now = flow.TimeOf(flow.Tick);
            flow.Key(now + 2, FlowKey.Down, true, 7);
            flow.MenuClick(now + 3, flow.MenuVersion, 1);
            flow.Advance(now + 10);
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(store.WriteCalls, Is.Zero);
            flow.Key(SaveSteps.Now(flow), FlowKey.Down, true, 7);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
            flow.Key(SaveSteps.Now(flow), FlowKey.Down, false, 7);
            flow.StepOneTick();
            SaveSteps.Tap(flow, FlowKey.Up);
            Assert.That(flow.Cursor, Is.Zero);
        }

        [Test]
        public void LateDirectionPreservesPendingRecord([Values] bool title)
        {
            var flow = Open("破損と未保存", title, out var store);
            var pending = SaveSteps.Shown(flow);
            var old = SaveSteps.Now(flow);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
            var reads = store.ReadCalls;
            flow.TakeEvents();
            flow.Key(old, FlowKey.Down, true, 15);
            flow.StepOneTick();
            Assert.That(flow.TakeEvents(), Is.Empty);
            Assert.That(flow.Cursor, Is.Zero);
            flow.Key(SaveSteps.Now(flow), FlowKey.Down, false, 15);
            SaveSteps.Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(title ? FlowScreen.Title : FlowScreen.Result));
            Assert.That(store.ReadCalls, Is.EqualTo(reads));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.Memory.Content, Is.EqualTo(SaveSteps.Broken));
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty);
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo(pending));

            SaveSteps.Choose(flow, SaveSteps.Remake);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
            flow.StepOneTick();
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.Saved }));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(SaveSteps.Shown(SaveSteps.NewFlow(store)), Is.EqualTo(pending));
        }

        [Test]
        public void AnswerCompletionOrder(
            [Values("same", "several", "split", "beforeEsc", "afterEsc", "equalDown",
                "equalEscFirst", "equalClickFirst", "direction", "reopen", "cancel", "yes")] string path)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            var version = flow.MenuVersion;
            var t = flow.TimeOf(flow.Tick);
            var down = t + .001;
            var up = path == "several" ? t + .053 : t + .004;
            var esc = path switch
            {
                "equalDown" => down,
                "equalEscFirst" or "equalClickFirst" => up,
                "several" => t + .024,
                "beforeEsc" => t + .006,
                "afterEsc" => t,
                _ => t + .002,
            };
            void Answer() => flow.MenuClick(up, version, 1, down);
            if (path == "equalClickFirst") { Answer(); }
            if (path != "yes")
            {
                var key = path == "direction" ? FlowKey.Down : FlowKey.Back;
                flow.Key(esc, key, true, 22);
                flow.Key(esc, key, false, 22);
            }

            if (path is "split" or "reopen") { SaveSteps.Rest(flow); }
            if (path == "reopen")
            {
                SaveSteps.Choose(flow, SaveSteps.Remake);
                SaveSteps.Rest(flow);
            }

            if (path is not ("equalClickFirst" or "cancel")) { Answer(); }
            flow.Advance(flow.TimeOf(flow.Tick + 5) + .0001);
            var accepted = path is "beforeEsc" or "equalClickFirst" or "direction" or "yes";
            Assert.That(flow.Screen, Is.EqualTo(path == "reopen" ? FlowScreen.RemakeConfirm : FlowScreen.Title));
            Assert.That(store.WriteCalls, Is.EqualTo(accepted ? 1 : 0));
            Assert.That(store.DeleteCalls, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(accepted ? SaveSteps.Saved(0, 0) : SaveSteps.Broken));
            Assert.That(flow.HasUnsaved, Is.False);
        }

        [Test]
        public void AnswerWithPendingRecord([Values] bool cancel, [Values] bool recovered)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            Assert.That(flow.HasUnsaved, Is.True);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            var record = SaveSteps.Saved(7, SaveSteps.Plank);
            if (recovered) { store.Memory.Content = record; }
            var t = SaveSteps.Now(flow);
            if (cancel)
            {
                flow.Key(t + .001, FlowKey.Back, true);
                flow.Key(t + .001, FlowKey.Back, false);
            }

            flow.MenuClick(t + .002, flow.MenuVersion, 1, t);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(store.WriteCalls, Is.EqualTo(cancel ? 0 : 1));
            Assert.That(store.DeleteCalls, Is.Zero);
            Assert.That(flow.HasUnsaved, Is.EqualTo(cancel));
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo(!cancel && recovered ? (8, 2) : (1, 1)));
            if (cancel)
            {
                Assert.That(store.Content, Is.EqualTo(recovered ? record : SaveSteps.Broken));
                store.Memory.Content = record;
                SaveSteps.Choose(flow, SaveSteps.Retry);
            }

            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(flow.HasUnsaved, Is.False);
            // 表示は解法の個数、保存値は解法の集合。
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo(cancel || recovered
                ? (8, SaveSteps.Both) : (1, SaveSteps.Bridge)));
            var loaded = SaveSteps.NewFlow(store);
            Assert.That(SaveSteps.Shown(loaded), Is.EqualTo(cancel || recovered ? (8, 2) : (1, 1)));
        }

        [Test]
        public void AnswerPressDeadline([Values] bool extend, [Values(-1, 0, 1)] int offset,
            [Values] bool immediate)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            if (extend)
            {
                for (var i = 0; i < 15; i++) { flow.StepOneTick(); }
                flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
                flow.StepOneTick();
            }

            for (var i = 0; i < 28; i++) { flow.StepOneTick(); }
            var deadline = flow.TimeOf(flow.Tick + 1);
            var down = deadline + (offset * .0001);
            var up = immediate ? Math.Max(deadline, down) : deadline + .002;
            flow.MenuClick(up, flow.MenuVersion, 1, down);
            flow.StepOneTick();
            Assert.That(store.WriteCalls, Is.Zero);
            flow.StepOneTick();
            if (offset < 0)
            {
                Assert.That(store.WriteCalls, Is.Zero);
                flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
                flow.StepOneTick();
            }

            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        [Test]
        public void AnswerTimes([Values("nan", "positive", "negative", "reverse", "equal")] string path,
            [Values] bool invalidDown)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            var t = SaveSteps.Now(flow);
            var value = path switch
            {
                "nan" => double.NaN,
                "positive" => double.PositiveInfinity,
                "negative" => double.NegativeInfinity,
                "reverse" => t + (invalidDown ? .001 : -.001),
                _ => t,
            };
            flow.MenuClick(invalidDown ? t : value, flow.MenuVersion, 1, invalidDown ? value : t);
            flow.StepOneTick();
            if (path != "equal")
            {
                Assert.That(store.WriteCalls, Is.Zero);
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
                flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
                flow.StepOneTick();
            }

            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        [Test]
        public void AnswerWaitsForCompletionAndRequiresCurrentVersion()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            var old = flow.MenuVersion;
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            var t = SaveSteps.Now(flow);
            flow.MenuClick(t, old, 1, t);
            flow.MenuClick(flow.TimeOf(flow.Tick + 2), flow.MenuVersion, 1, t);
            flow.StepOneTick();
            flow.StepOneTick();
            Assert.That(store.WriteCalls, Is.Zero);
            flow.StepOneTick();
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        [Test]
        public void AnswerKeepsOldRelease()
        {
            var flow = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Broken));
            SaveSteps.Rest(flow);
            var t = SaveSteps.Now(flow);
            flow.Key(t, FlowKey.Down, true, 22);
            flow.MenuClick(t + .001, flow.MenuVersion, Array.IndexOf(flow.CurrentItems, SaveSteps.Remake));
            flow.Key(t + .002, FlowKey.Down, false, 22);
            SaveSteps.Rest(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.Cursor, Is.Zero);
            flow.Key(SaveSteps.Now(flow), FlowKey.Down, true, 22);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [TestCase("between")]
        [TestCase("both")]
        [TestCase("same")]
        [TestCase("split")]
        [TestCase("resolved")]
        [TestCase("after")]
        [TestCase("focus")]
        [TestCase("disable")]
        [TestCase("lateAnswer")]
        [TestCase("skip")]
        [TestCase("boundary")]
        public void AmbiguousOrder(string path)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            var original = store.Memory.Content;
            var move = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(move, FlowKey.Down, true, 2);
            flow.Key(move, FlowKey.Down, false, 2);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var first = flow.TimeOf(flow.Tick) + 0.001;
            var answer = path == "boundary" ? flow.TimeOf(flow.Tick + 1) : path == "same" ? first : first + 0.003;
            flow.UncertainDirection(path == "skip" ? flow.TimeOf(flow.Tick + 35) : first);
            if (path == "split") { flow.StepOneTick(); }
            if (path == "focus") { flow.StepOneTick(); flow.FocusLost(); }
            if (path == "disable") { flow.FocusLost(); }
            if (path == "lateAnswer")
            {
                flow.UncertainDirection(answer + 0.001);
                flow.StepOneTick();
            }

            if (path == "skip")
            {
                flow.Advance(flow.TimeOf(flow.Tick + 50));
                answer = flow.TimeOf(flow.Tick) + 0.001;
            }

            if (path == "resolved")
            {
                flow.Key(first + 0.001, FlowKey.Up, true, 0);
                flow.Key(first + 0.002, FlowKey.Down, true, 2);
            }

            if (path == "both") { flow.UncertainDirection(first + 0.001); }
            flow.Key(answer, FlowKey.Confirm, true, 4);
            if (path == "after") { flow.Key(answer + 0.001, FlowKey.Down, true, 2); }
            if (path is not ("focus" or "disable"))
            {
                flow.UncertainDirection(path == "resolved" ? answer - 0.0005 : answer + 0.001);
            }

            flow.StepOneTick();
            if (path == "boundary") { flow.StepOneTick(); }
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, original)));
            // フォーカスを失うと選択が「やめる」へ戻るので、続く決定は取消になり、つくりなおす項目へ戻る。
            Assert.That(flow.Screen, Is.EqualTo(path is "focus" or "disable" ? FlowScreen.Title : FlowScreen.RemakeConfirm));
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(path is "focus" or "disable" ? SaveSteps.Remake : path == "after" ? SaveSteps.RemakeYes : SaveSteps.Cancel));
        }

        /// <summary>
        /// 処理落ちで Tick を飛ばした区間の取消・方向が、その後の承認で失われない。
        /// 同じ入力を 1 Tick ずつ進めた場合とも書込の有無が一致する。秒は確認の解禁後からの経過。
        /// </summary>
        [Test]
        public void SkippedCancelStopsLaterApproval(
            [Values("esc", "enter", "click", "direction", "directionEnter", "roundTrip")] string action,
            [Values] bool clickAnswer, [Values(0.05, 8 / 60d, 0.5, 0.9999, 1, 1.0005)] double at,
            [Values("same", "split", "normal")] string advance)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            if (action is "esc" or "direction" or "directionEnter") { SaveSteps.Tap(flow, FlowKey.Down); }
            var start = flow.TimeOf(flow.Tick);
            var version = flow.MenuVersion;
            void Press(double time, FlowKey key, int source)
            {
                flow.Key(start + time, key, true, source);
                flow.Key(start + time, key, false, source);
            }

            void Answer()
            {
                if (action == "roundTrip") { Press(1.002, FlowKey.Up, 8); }
                if (clickAnswer) { flow.MenuClick(start + 1.004, version, 1, start + 0.01); }
                else { Press(1.004, FlowKey.Confirm, 12); }
            }

            switch (action)
            {
                case "esc": Press(at, FlowKey.Back, 13); break;
                case "enter": Press(at, FlowKey.Confirm, 20); break;
                case "click": flow.MenuClick(start + at, version, 0); break;
                case "roundTrip": Press(at, FlowKey.Down, 10); break;
                default:
                    Press(at, FlowKey.Up, 8);
                    if (action == "directionEnter") { Press(at, FlowKey.Confirm, 20); }
                    break;
            }

            if (advance != "split") { Answer(); }
            if (advance != "normal")
            {
                var before = flow.Tick;
                flow.Advance(start + 1.008);
                Assert.That(flow.Tick - before, Is.EqualTo(8), "Tick を飛ばしている");
            }

            if (advance == "split") { Answer(); }
            for (var i = 0; i < 70; i++) { flow.StepOneTick(); }

            // 方向だけを動かした後の明示的なクリックは、ふだんも承認になる。
            var approved = clickAnswer && action is ("direction" or "roundTrip");
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((approved ? 1 : 0, 0)));
            if (!approved) { Assert.That(store.Memory.Content, Is.EqualTo(SaveSteps.Broken)); }
            Assert.That(SaveSteps.NewFlow(store).IsProtected, Is.EqualTo(!approved));
        }

        /// <summary>飛ばした区間で捨てるのは承認だけ。押し直しと、飛ばした後の明示クリックは 1 回で効く。</summary>
        [Test]
        public void SkippedInputKeepsFreshAnswer(
            [Values("click", "enter", "reselect", "settled", "heldEscape", "oldScreen", "release", "reopen", "guard", "approveClick", "repeatedDirection")] string path)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            var version = flow.MenuVersion;
            if (path == "heldEscape") { flow.Key(SaveSteps.Now(flow), FlowKey.Back, true, 13); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            if (path != "guard") { SaveSteps.Rest(flow); }
            if (path == "repeatedDirection") { flow.Key(SaveSteps.Now(flow), FlowKey.Down, true, 32); flow.StepOneTick(); }
            else if (path != "guard") { SaveSteps.Tap(flow, FlowKey.Down); }
            var start = flow.TimeOf(flow.Tick);
            void Press(FlowKey key)
            {
                flow.Key(start + 0.5, key, true, 30);
                flow.Key(start + 0.5, key, false, 30);
            }

            if (path is "click" or "reselect" or "settled") { Press(FlowKey.Up); }
            if (path is "enter" or "guard") { Press(FlowKey.Confirm); }
            if (path == "reopen") { Press(FlowKey.Back); }
            if (path == "heldEscape") { flow.Key(start + 0.5, FlowKey.Back, true, 13); }
            if (path == "approveClick") { flow.MenuClick(start + 0.5, flow.MenuVersion, 1); }
            if (path == "repeatedDirection") { flow.Key(start + 0.5, FlowKey.Down, true, 32); }
            if (path == "oldScreen") { flow.MenuClick(start + 0.5, version, 0); }
            if (path == "release")
            {
                flow.Key(start + 0.01, FlowKey.Up, true, 31);
                flow.Key(start + 0.5, FlowKey.Up, false, 31);
            }

            flow.Advance(start + 1.008);
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(flow.Screen, Is.EqualTo(path == "reopen" ? FlowScreen.Title : FlowScreen.RemakeConfirm));
            if (path == "click")
            {
                flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
                flow.StepOneTick();
            }
            else if (path == "reopen")
            {
                SaveSteps.Choose(flow, SaveSteps.Remake);
                SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            }
            else
            {
                if (path == "reselect")
                {
                    // 選んだまま決定すると「やめる」へ戻り、選び直せば承認できる。
                    SaveSteps.Tap(flow, FlowKey.Confirm);
                    Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
                    SaveSteps.Tap(flow, FlowKey.Down);
                }

                if (path == "settled")
                {
                    SaveSteps.Rest(flow);
                    SaveSteps.Tap(flow, FlowKey.Up);
                    SaveSteps.Tap(flow, FlowKey.Down);
                }

                if (path == "release") { flow.Key(SaveSteps.Now(flow), FlowKey.Up, true, 31); flow.StepOneTick(); }
                if (path == "guard")
                {
                    // 開いた Tick と、上限まで進めた 8 Tick の残り。捨てた決定では延びない。
                    for (var i = 0; i < 20; i++) { flow.StepOneTick(); }
                    SaveSteps.Tap(flow, FlowKey.Down);
                }

                Assert.That(flow.Cursor, Is.EqualTo(1));
                SaveSteps.Tap(flow, FlowKey.Confirm);
            }

            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0)));
            Assert.That(SaveSteps.NewFlow(store).IsProtected, Is.False);
        }

        /// <summary>
        /// 方向だけが飛ばされて、取消のつもりの決定が後の Tick で届いても、それより前に押し始めた承認のクリックは効かない。
        /// 「やめる」に戻った画面を描くまでに押した物も同じ。描いた後に押し直したクリック（fresh）は効く。
        /// </summary>
        [Test]
        public void AnOlderClickDoesNotOutliveTheAmbiguousNo(
            [Values("beforeEnd", "end", "afterEnd", "nextFrame")] string enter,
            [Values("before", "sameTime", "unseen", "fresh")] string pressed,
            [Values("same", "reversed", "split", "normal")] string advance,
            [Values("same", "other")] string keys)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            SaveSteps.Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            var version = flow.MenuVersion;
            var end = start + 1;
            var no = enter switch { "beforeEnd" => end - 0.0005, "end" => end, "afterEnd" => end + 0.0005, _ => start + 1.03 };
            var down = pressed switch { "before" => start + 0.01, "sameTime" => no, "unseen" => no + 0.0005, _ => start + 1.2 };
            var up = start + (pressed == "fresh" || advance == "split" ? 1.25 : enter == "nextFrame" ? 1.05 : 1.0075);
            if (advance == "reversed") { flow.MenuClick(up, version, 1, down); }
            flow.Key(start + 0.5, FlowKey.Up, true, 8);
            flow.Key(start + 0.5, FlowKey.Up, false, 8);
            flow.Key(no, FlowKey.Confirm, true, keys == "same" ? 12 : 20);
            flow.Key(no, FlowKey.Confirm, false, keys == "same" ? 12 : 20);
            if (advance is "same" or "normal") { flow.MenuClick(up, version, 1, down); }
            if (advance != "normal")
            {
                var before = flow.Tick;
                flow.Advance(start + 1.008);
                Assert.That(flow.Tick - before, Is.EqualTo(8), "Tick を飛ばしている");
                if (advance == "split") { flow.MenuClick(up, version, 1, down); }
                flow.Advance(start + 1.1);
            }

            SaveSteps.Rest(flow);
            if (pressed == "fresh" && advance != "normal")
            {
                Assert.That((store.WriteCalls, store.DeleteCalls, SaveSteps.NewFlow(store).IsProtected), Is.EqualTo((1, 0, false)));
                return;
            }

            if (flow.Screen == FlowScreen.RemakeConfirm) { SaveSteps.Tap(flow, FlowKey.Back); }
            Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls, store.Memory.Content),
                Is.EqualTo((FlowScreen.Title, 0, 0, SaveSteps.Broken)));
        }

        /// <summary>保持と区別できない方向の通知の後も、決定と同じ時刻の押下まで同じ。「やめる」のクリックは、前から押していても取消になる。</summary>
        [Test]
        public void AnOlderClickDoesNotOutliveAnUncertainNotice([Values] bool sameTime)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            SaveSteps.Tap(flow, FlowKey.Down);
            var start = SaveSteps.Now(flow);
            var pressed = sameTime ? start + 0.002 : start;
            flow.UncertainDirection(start + 0.001);
            flow.Key(start + 0.002, FlowKey.Confirm, true, 12);
            flow.Key(start + 0.002, FlowKey.Confirm, false, 12);
            flow.StepOneTick();
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1, pressed);
            flow.StepOneTick();
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.RemakeConfirm, 0)));
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 0, pressed);
            flow.StepOneTick();
            SaveSteps.Rest(flow);
            Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls, store.Memory.Content),
                Is.EqualTo((FlowScreen.Title, 0, 0, SaveSteps.Broken)));
        }

        /// <summary>
        /// 曖昧な選択への決定で「やめる」へ戻したことを、まだ描いていない間に押した方向では、選び直したことにしない（3E10-02）。
        /// straddle は決定だけが次のフレーム、atDraw は描いた時刻とちょうど同じ時刻の方向。描いた後に選び直した方向（fresh）と、その後の押し直しは効く。
        /// </summary>
        [Test]
        public void AChoiceMadeBeforeTheRedrawDoesNotApprove(
            [Values("sameTime", "sameFrame", "straddle", "atDraw", "fresh")] string when,
            [Values] bool skipped, [Values] bool otherKeyboard, [Values] bool held)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            SaveSteps.Tap(flow, FlowKey.Down);
            var start = flow.TimeOf(flow.Tick);
            void Send(double time, FlowKey key, bool down, int device) => flow.Key(time, key, down, ((int)key + 1) | (device << 8));
            void Stroke(double time, FlowKey key, int device) { Send(time, key, true, device); Send(time, key, false, device); }
            var first = start + 1 + 0.003;
            var drawn = start + 1.1;
            var direction = when switch { "sameTime" => first, "atDraw" => drawn, "fresh" => drawn + 0.02, _ => first + 0.03 };
            var answer = when switch { "sameTime" => first, "sameFrame" => first + 0.06, _ => drawn + 0.05 };
            var device = otherKeyboard ? 2 : 1;
            if (skipped) { Stroke(start + 0.5, FlowKey.Up, 1); } else { flow.UncertainDirection(first - 0.001); }
            Stroke(first, FlowKey.Confirm, 1);
            Send(direction, FlowKey.Down, true, device);
            if (!held) { Send(direction, FlowKey.Down, false, device); }
            Stroke(answer, FlowKey.Confirm, device);
            flow.Advance(start + 1.008);
            flow.Advance(start + 1.1);
            flow.Advance(start + 1.2);
            if (when != "fresh")
            {
                Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls, store.Memory.Content),
                    Is.EqualTo((FlowScreen.RemakeConfirm, 0, 0, SaveSteps.Broken)));
                if (!held) { Assert.That(flow.Cursor, Is.Zero); }
                var now = start + 1.21;
                Send(now, FlowKey.Down, false, device);
                flow.Advance(start + 1.25);
                if (flow.Cursor == 1) { Stroke(start + 1.26, FlowKey.Up, device); flow.Advance(start + 1.3); }
                Stroke(start + 1.31, FlowKey.Down, device);
                flow.Advance(start + 1.35);
                Assert.That(flow.Cursor, Is.EqualTo(1));
                Stroke(start + 1.36, FlowKey.Confirm, device);
                flow.Advance(start + 1.4);
            }

            Assert.That((flow.Screen, store.WriteCalls, store.DeleteCalls), Is.EqualTo((FlowScreen.Title, 1, 0)));
        }
    }
}
