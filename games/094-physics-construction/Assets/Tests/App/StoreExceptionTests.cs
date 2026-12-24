using System;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存領域が例外を投げても、握りつぶさず、画面・機械・確認・保護が食い違わないこと。</summary>
    public sealed class StoreExceptionTests
    {
        private static readonly string _a = Saved(false, false, false);

        private static void AssertConsistent(ContraptionFlow flow, string when)
        {
            Assert.That(flow.Confirming != ConfirmKind.None, Is.EqualTo(flow.Screen == FlowScreen.Confirm), when);
            Assert.That(flow.Cursor, Is.LessThan(Math.Max(1, flow.CurrentItems.Length)), when);
            if (flow.Screen == FlowScreen.Run) { Assert.That(flow.Simulation, Is.Not.Null, when); }
            if (flow.Screen is FlowScreen.Title or FlowScreen.Edit) { Assert.That((flow.Simulation, flow.GoalPending), Is.EqualTo((default(Simulation), false)), when); }
            if (flow.Screen == FlowScreen.Result) { Assert.That(flow.AllCleared, Is.True, when); }
        }

        /// <summary>選んだ項目の途中の何回目の読み書きで投げても、残った画面から続けられ、確かめていない相手には書かない。</summary>
        [Test]
        public void ExceptionAtAnyCallLeavesAUsableScreen(
            [Values(1, 2, 3, 4)] int call, [Values(true, false)] bool read,
            [Values(Texts.Save, Texts.SaveAndTitle, "新規", "続きから", "読み直す", "上書き", "破棄", "結果のやり直し", "結果から破棄", "結果から新規")] string operation)
        {
            var store = new ProbeStore(operation == "上書き" ? Broken : _a);
            ContraptionFlow flow;
            Action act;
            switch (operation)
            {
                case "新規":
                    flow = NewFlow(store);
                    act = () => { Pick(flow, Texts.NewRun); Yes(flow); };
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
                    Place(flow, 12, 8, Part.Wood);
                    store.Memory.WriteFailure = Full;
                    flow.SaveNow();
                    act = () => { Pause(flow, Texts.LeaveWithoutSaving); Yes(flow); };
                    break;
                case "結果のやり直し":
                case "結果から破棄":
                case "結果から新規":
                    flow = FailedResult(store);
                    store.Memory.WriteFailure = null;
                    act = operation == "結果のやり直し" ? () => Pick(flow, Texts.RetrySave)
                        : () => { Pick(flow, operation == "結果から破棄" ? Texts.ToTitle : Texts.PlayAgain); Yes(flow); };
                    break;
                default:
                    flow = Continue(store);
                    Place(flow, 12, 8, Part.Wood);
                    act = () => Pause(flow, operation);
                    break;
            }

            var (disk, text) = (store.Memory.Content, Encode(flow));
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
                Texts.Save or "結果のやり直し" => read ? 0 : 1,
                Texts.SaveAndTitle => 1,
                "続きから" or "破棄" or "結果から破棄" => read ? 1 : 0,
                "結果から新規" => 0,
                "上書き" => read ? 3 : 1,
                _ => read ? 2 : 0,
            };
            Assert.That(thrown, Is.EqualTo(call <= expected), "例外の起きない組を、確かめたことにしない");
            if (!thrown) { return; }
            Assert.That(Encode(flow), Is.EqualTo(text), "機械と達成を取り違えない");
            if (!read)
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
                Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.Title));
                return;
            }

            Pick(flow, flow.Screen == FlowScreen.Paused ? Texts.Save : Texts.RetrySave);
            if (flow.Screen == FlowScreen.Confirm) { Yes(flow); }
            Assert.That((flow.SaveFailed, store.Memory.Content), Is.EqualTo((false, Encode(flow))));
        }

        /// <summary>クリックの途中で例外になっても、同じクリックを次の Tick でもう一度当てない。</summary>
        [Test]
        public void ClickThatThrewIsNotAppliedAgain()
        {
            var store = new ProbeStore(_a);
            var flow = Continue(store);
            Tap(flow, FlowKey.Back);
            store.ThrowAtWrite = 1;
            Click(flow, 1);
            Assert.Throws<NotSupportedException>(() => flow.StepOneTick());
            Wait(flow, 5);
            Assert.That((store.WriteCalls, flow.SaveFailed, store.Memory.Content), Is.EqualTo((1, true, _a)));
        }

        /// <summary>結果が分からないまま抜けたことを、読めた・保留したという前の知らせのままにしない。</summary>
        [Test]
        public void MessageSaysTheResultIsUnknown()
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            Place(flow, 12, 8, Part.Wood);
            Pause(flow, Texts.Save);
            store.ThrowAtWrite = 1;
            Assert.Throws<NotSupportedException>(() => Yes(flow));
            Assert.That((flow.Screen, flow.SaveMessage), Is.EqualTo((FlowScreen.Paused, Texts.SaveUnfinished)));
            Pick(flow, Texts.LeaveWithoutSaving);
            store.ThrowAtRead = 1;
            Assert.Throws<NotSupportedException>(() => Yes(flow));
            Assert.That((flow.Screen, flow.SaveMessage), Is.EqualTo((FlowScreen.Title, Texts.ReadUnfinished)));
        }

        /// <summary>「保存しました。」を、結果の分からない保存・失敗した保存の後まで残さない。</summary>
        [Test]
        public void OldSavedNoticeIsGone(
            [Values("手動", "タイトルへ", "SaveNow")] string operation, [Values(true, false)] bool throws)
        {
            var store = new ProbeStore(_a);
            var flow = Continue(store);
            Pause(flow, Texts.Save);
            Pick(flow, Texts.Resume);
            Assert.That(flow.Notice, Is.EqualTo(Texts.Saved), "編集の画面へ持ち越している");
            Action act = operation switch
            {
                "手動" => () => Pause(flow, Texts.Save),
                "タイトルへ" => () => Pause(flow, Texts.SaveAndTitle),
                _ => () => flow.SaveNow(),
            };
            if (throws)
            {
                store.ThrowAtWrite = 1;
                Assert.Throws<NotSupportedException>(() => act());
            }
            else
            {
                store.Memory.WriteFailure = Full;
                act();
            }

            Assert.That((flow.Notice, flow.SaveFailed), Is.EqualTo((default(string), true)));
            Assert.That(flow.SaveMessage, Is.EqualTo(throws ? Texts.SaveUnfinished : Texts.SaveFailed(Full)));
        }

        // ---- 達成の自動保存 ----

        /// <summary>達成の自動保存の例外は、残りの Tick を進めてから、起きた所の記録を保って伝える。達成の案内は消えない。</summary>
        [Test]
        public void AutosaveExceptionKeepsItsOriginAndTheRestOfTheFrame()
        {
            var store = new ProbeStore(_a) { WriteThrows = true };
            var flow = Continue(store);
            RunBeforeGoal(flow);
            var start = flow.Tick;
            var error = Assert.Throws<NotSupportedException>(() => flow.Advance(flow.TimeOf(start + 8) + 1e-6));
            Assert.That((flow.Tick - start, flow.GoalPending, store.WriteCalls), Is.EqualTo((8L, true, 1)));
            Assert.That((error!.Message, flow.Notice, flow.SaveMessage), Is.EqualTo(("書く 1", "課題達成！", Texts.SaveUnfinished)));
            Assert.That(error.StackTrace!.Contains("ProbeStore.TryWrite", StringComparison.Ordinal), Is.True, error.StackTrace);
            Hold(flow, FlowKey.Right, false);
            Wait(flow, 60);
            Assert.That((flow.Screen, flow.Challenge, store.WriteCalls), Is.EqualTo((FlowScreen.Edit, 1, 1)), "次の Tick で繰り返さない");
        }

        /// <summary>入力を当てている途中の例外は、その場で伝える。同じフレームの続きの入力で起きる例外に隠されない。</summary>
        [Test]
        public void ExceptionWhileApplyingInputStopsTheFrame()
        {
            var store = new ProbeStore(_a) { WriteThrows = true };
            var flow = Continue(store);
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            var start = flow.Tick;
            Press(flow, FlowKey.Confirm, 0.001);
            Press(flow, FlowKey.Confirm, 0.041);
            var error = Assert.Throws<NotSupportedException>(() => flow.Advance(flow.TimeOf(start + 5) + 1e-6));
            Assert.That((error!.Message, store.WriteCalls, flow.Tick), Is.EqualTo(("書く 1", 1, start)));
            error = Assert.Throws<NotSupportedException>(() => flow.Advance(flow.TimeOf(start + 6) + 1e-6));
            Assert.That((error!.Message, store.WriteCalls, flow.Tick), Is.EqualTo(("書く 2", 2, start + 2)));
        }

        /// <summary>
        /// 自動保存の例外を伝える前に別の例外が起きたら、起きた順に両方を伝える。ためた入力は画面をまたいで効かないので、
        /// ふつうの操作では起きない。書いている最中に一時停止と「保存する」が届いたことにして起こす。
        /// </summary>
        [Test]
        public void LaterExceptionDoesNotHideTheAutosave()
        {
            var store = new ProbeStore(_a) { WriteThrows = true };
            var flow = Continue(store);
            RunBeforeGoal(flow);
            store.BeforeWrite = () =>
            {
                flow.FocusLost();
                Click(flow, 1);
            };
            Exception? error = null;
            try
            {
                flow.Advance(flow.TimeOf(flow.Tick + 8) + 1e-6);
            }
            catch (Exception caught) when (caught is NotSupportedException or AggregateException)
            {
                error = caught;
            }

            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, 2)));
            var both = (error as AggregateException)?.InnerExceptions;
            Assert.That(both, Is.Not.Null, $"両方を伝える：{error!.Message}");
            Assert.That((both![0].Message, both[1].Message), Is.EqualTo(("書く 1", "書く 2")));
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
