using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存領域が例外を投げても、握りつぶさず、画面・世界・確認・保護が食い違わないこと。</summary>
    public sealed class StoreExceptionTests
    {
        private static readonly string _a = World(7);
        private static readonly string _almost = AlmostDone();

        private static void AssertConsistent(SandFlow flow, string when)
        {
            var hasRun = flow.Screen is not (FlowScreen.Title or FlowScreen.HowTo) &&
                !(flow.Screen == FlowScreen.Confirm && flow.Confirming == ConfirmKind.NewWorld && flow.Run == null);
            Assert.That(flow.Run != null, Is.EqualTo(hasRun), when);
            Assert.That(flow.Confirming != ConfirmKind.None, Is.EqualTo(flow.Screen == FlowScreen.Confirm), when);
            Assert.That(flow.Cursor, Is.LessThan(Math.Max(1, flow.CurrentItems.Length)), when);
        }

        /// <summary>選んだ項目の途中の何回目の読み書きで投げても、残った画面から続けられ、確かめていない相手には書かない。</summary>
        [Test]
        public void ExceptionAtAnyCallLeavesAUsableScreen(
            [Values(1, 2, 3)] int call, [Values(true, false)] bool read,
            [Values(Texts.Save, Texts.SaveAndTitle, "結果の新規", "タイトルの新規", "続きから", "読み直す", "上書き", "破棄")] string operation)
        {
            var store = new ProbeStore(operation switch { "上書き" => Broken, "タイトルの新規" or "続きから" => _a, _ => _almost });
            SandFlow flow;
            Action act;
            switch (operation)
            {
                case "結果の新規":
                    flow = Finished(store);
                    act = () => { Pick(flow, Texts.NewWorld); Yes(flow); };
                    break;
                case "タイトルの新規":
                    flow = NewFlow(store);
                    act = () => { Pick(flow, Texts.NewWorld); Yes(flow); };
                    break;
                case "続きから":
                    flow = NewFlow(store);
                    act = () => Pick(flow, Texts.Continue);
                    break;
                case "読み直す":
                    store.Memory.ReadFailure = Locked;
                    flow = NewFlow(store);
                    store.Memory.ReadFailure = null;
                    act = () => { Pick(flow, Texts.Reread); Pick(flow, Texts.Continue); };
                    break;
                case "上書き":
                    flow = NewFlow(store);
                    StartNew(flow);
                    act = () => { Pause(flow, Texts.SaveAndTitle); Yes(flow); };
                    break;
                case "破棄":
                    flow = Continue(store);
                    store.Memory.WriteFailure = "容量が足りません";
                    flow.SaveNow();
                    act = () => { Pause(flow, Texts.LeaveWithoutSaving); Yes(flow); };
                    break;
                default:
                    flow = Continue(store);
                    act = () => Pause(flow, operation);
                    break;
            }

            var (disk, run) = (store.Memory.Content, flow.Run);
            if (read) { store.ThrowAtRead = call; }
            else { store.ThrowAtWrite = call; }
            var thrown = false;
            try
            {
                act();
            }
            catch (NotSupportedException)
            {
                thrown = true;
            }

            (store.ThrowAtRead, store.ThrowAtWrite) = (0, 0);
            AssertConsistent(flow, operation);
            var expected = operation switch
            {
                Texts.Save => read ? 0 : 1,
                Texts.SaveAndTitle => 1,
                "続きから" or "破棄" => read ? 1 : 0,
                "結果の新規" => read ? 2 : 1,
                "上書き" => read ? 3 : 1,
                _ => read ? 2 : 0,
            };
            Assert.That(thrown, Is.EqualTo(call <= expected), "例外の起きない組を、確かめたことにしない");
            if (!thrown) { return; }
            Assert.That(flow.Run == null || flow.Run == run, Is.True, "世界を取り違えない");
            if (flow.Run != null && !read)
            {
                Assert.That((flow.SaveFailed, store.Memory.Content), Is.EqualTo((true, disk)), "保存できたと見せない");
            }

            // 原因がなくなれば、残った画面からそのまま続けられる
            store.Memory.WriteFailure = null;
            Wait(flow, 3);
            AssertConsistent(flow, operation);
            if (flow.Screen == FlowScreen.Title)
            {
                Pick(flow, flow.CurrentItems[0]);
                if (flow.Screen == FlowScreen.Title) { Pick(flow, flow.CurrentItems[0]); }
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
                return;
            }

            Pick(flow, flow.Screen == FlowScreen.Result ? Texts.ToTitle : Texts.SaveAndTitle);
            if (flow.Screen == FlowScreen.Confirm) { Yes(flow); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.HasSave, Is.True);
        }

        /// <summary>達成の自動保存が例外を投げても、達成と結果への待ちは失われず、未保存と知らせる。同じ入力を 2 度当てない。</summary>
        [Test]
        public void ExceptionInTheGoalAutosaveKeepsTheGoal()
        {
            var store = new ProbeStore(_almost);
            var flow = Continue(store);
            var tick = flow.Run!.World.Tick;
            store.ThrowAtWrite = 1;
            Assert.Throws<NotSupportedException>(() => Achieve(flow));
            Assert.That((flow.Run.World.Tick, flow.Run.World.EditedCells, flow.Run.Goal.All, flow.Screen), Is.EqualTo((tick + 1, 529L, true, FlowScreen.Play)));
            Assert.That((flow.SaveFailed, flow.HasUnsaved, flow.SaveMessage), Is.EqualTo((true, true, Texts.SaveUnfinished)));
            ToResult(flow);
            Assert.That(store.WriteCalls, Is.EqualTo(1), "勝手に繰り返さない");
            Pick(flow, Texts.RetrySave);
            Assert.That(store.Memory.Content, Is.EqualTo(Encode(flow.Run)));
        }

        /// <summary>クリックの途中で例外になっても、同じクリックを次の Tick でもう一度当てない。</summary>
        [Test]
        public void ClickThatThrewIsNotAppliedAgain()
        {
            var store = new ProbeStore(_almost);
            var flow = Continue(store);
            Tap(flow, FlowKey.Back);
            store.ThrowAtWrite = 1;
            Click(flow, flow.ScreenVersion, 1);
            Assert.Throws<NotSupportedException>(() => flow.StepOneTick());
            Wait(flow, 5);
            Assert.That((store.WriteCalls, flow.SaveFailed, store.Memory.Content), Is.EqualTo((1, true, _almost)));
        }

        /// <summary>結果が分からないまま抜けたことを、読めた・保留したという前の知らせのままにしない。</summary>
        [Test]
        public void MessageSaysTheResultIsUnknown()
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            Pause(flow, Texts.Save);
            store.ThrowAtWrite = 1;
            Assert.Throws<NotSupportedException>(() => Yes(flow));
            Assert.That((flow.Screen, flow.SaveMessage), Is.EqualTo((FlowScreen.Paused, Texts.SaveUnfinished)));
            Pick(flow, Texts.LeaveWithoutSaving);
            store.ThrowAtRead = 1;
            Assert.Throws<NotSupportedException>(() => Yes(flow));
            Assert.That((flow.Screen, flow.SaveMessage), Is.EqualTo((FlowScreen.Title, Texts.ReadUnfinished)));
        }

        [Test]
        public void ExceptionAtLaunchIsNotSwallowed()
        {
            var store = new ProbeStore(_a) { ThrowAtRead = 1 };
            Assert.Throws<NotSupportedException>(() => NewFlow(store));
            Assert.That(store.Memory.Content, Is.EqualTo(_a));
        }
    }
}
