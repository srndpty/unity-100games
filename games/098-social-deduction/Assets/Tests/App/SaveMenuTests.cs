using System;
using System.Collections.Generic;
using Game.App;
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
        private static DeductionFlow Open(string state, bool fromTitle, out ProbeStore store)
        {
            var broken = state.StartsWith("破損", StringComparison.Ordinal);
            var unsaved = state.EndsWith("未保存", StringComparison.Ordinal);
            store = new ProbeStore(broken ? SaveSteps.Broken : SaveSteps.Saved(7, 3));
            if (state.StartsWith("読めない", StringComparison.Ordinal)) { store.Memory.ReadFailure = "ロック中"; }
            if (state == "未保存") { store.Memory.WriteFailure = "書き込み不可"; }
            var flow = SaveSteps.NewFlow(store);
            if (unsaved || !fromTitle)
            {
                SaveSteps.Win(flow, crew: true);
                if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            }

            SaveSteps.Rest(flow);
            Assert.That(flow.Screen, Is.EqualTo(fromTitle ? FlowScreen.Title : FlowScreen.Result));
            Assert.That((flow.HasUnsaved, flow.IsProtected), Is.EqualTo((unsaved, state is not ("正常" or "未保存"))), state);
            return flow;
        }

        private static void Queue(DeductionFlow flow, string how, int index, double delay = 0)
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
            var labels = (fromTitle ? "AIと対戦（1台）|ホスト（UDP 待受）|参加（UDP 接続）|あそびかた|" + save : "もう一度|" + save + "タイトルへ").TrimEnd('|').Split('|');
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
                if (fromTitle && i < 3) { Assert.That(flow.Mode, Is.EqualTo((MatchMode)i), labels[i]); }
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
    }
}
