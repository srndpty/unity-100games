using System;
using NUnit.Framework;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>保存領域が例外を投げても、握りつぶさず、画面・探索・確認・保護が食い違わないこと。</summary>
    public sealed class StoreExceptionTests
    {
        private static readonly string _a = Fresh(7);

        private static void AssertConsistent(EchoFlow flow, string when)
        {
            var hasRun = flow.Screen is not (FlowScreen.Title or FlowScreen.HowTo) && flow.Confirming != ConfirmKind.NewRun;
            Assert.That(flow.Run != null, Is.EqualTo(hasRun), when);
            Assert.That(flow.Confirming != ConfirmKind.None, Is.EqualTo(flow.Screen == FlowScreen.Confirm), when);
            Assert.That(flow.Cursor, Is.LessThan(Math.Max(1, flow.CurrentItems.Length)), when);
            Assert.That(flow.Run?.Finished ?? false, Is.EqualTo(flow.Screen == FlowScreen.Result), when);
        }

        /// <summary>選んだ項目の途中の何回目の読み書きで投げても、残った画面から続けられ、確かめていない相手には書かない。</summary>
        [Test]
        public void ExceptionAtAnyCallLeavesAUsableScreen(
            [Values(1, 2, 3, 4)] int call, [Values(true, false)] bool read,
            [Values(Texts.Save, Texts.SaveAndTitle, "新規", "続きから", "読み直す", "上書き", "破棄", "クリアのやり直し", "結果のやり直し", "結果から破棄", "結果から新規")] string operation)
        {
            var store = new ProbeStore(operation switch
            {
                "上書き" => Broken,
                "新規" or "続きから" or "読み直す" => _a,
                "結果のやり直し" or "結果から破棄" or "結果から新規" => AlmostClear(2),
                _ => AlmostClear(),
            });
            EchoFlow flow;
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
                    store.Memory.WriteFailure = "容量が足りません";
                    flow.SaveNow();
                    act = () => { Pause(flow, Texts.LeaveWithoutSaving); Yes(flow); };
                    break;
                case "クリアのやり直し":
                case "結果のやり直し":
                case "結果から破棄":
                case "結果から新規":
                    flow = Continue(store);
                    store.Memory.WriteFailure = "容量が足りません";
                    StepIntoTheGoal(flow);
                    ToClearScreen(flow);
                    store.Memory.WriteFailure = null;
                    act = operation switch
                    {
                        "結果から破棄" => () => { Pick(flow, Texts.ToTitle); Yes(flow); }
                        ,
                        "結果から新規" => () => { Pick(flow, Texts.PlayAgain); Yes(flow); }
                        ,
                        _ => () => Pick(flow, Texts.RetrySave),
                    };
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
                Texts.Save or "クリアのやり直し" or "結果のやり直し" => read ? 0 : 1,
                Texts.SaveAndTitle => 1,
                "続きから" or "破棄" or "結果から破棄" => read ? 1 : 0,
                "結果から新規" => 0,
                "上書き" => read ? 3 : 1,
                _ => read ? 2 : 0,
            };
            Assert.That(thrown, Is.EqualTo(call <= expected), "例外の起きない組を、確かめたことにしない");
            if (!thrown) { return; }
            Assert.That(flow.Run == null || flow.Run == run, Is.True, "探索を取り違えない");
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
                Assert.That(flow.Screen, Is.Not.EqualTo(FlowScreen.Title));
                return;
            }

            Pick(flow, flow.Screen == FlowScreen.Paused ? Texts.Save : Texts.RetrySave);
            if (flow.Screen == FlowScreen.Confirm) { Yes(flow); }
            Assert.That((flow.SaveFailed, store.Memory.Content), Is.EqualTo((false, Encode(flow.Run!))));
        }

        /// <summary>クリックの途中で例外になっても、同じクリックを次の Tick でもう一度当てない。</summary>
        [Test]
        public void ClickThatThrewIsNotAppliedAgain()
        {
            var store = new ProbeStore(AlmostClear());
            var disk = store.Memory.Content;
            var flow = Continue(store);
            Tap(flow, FlowKey.Back);
            store.ThrowAtWrite = 1;
            Click(flow, flow.ScreenVersion, 1);
            Assert.Throws<NotSupportedException>(() => flow.StepOneTick());
            Wait(flow, 5);
            Assert.That((store.WriteCalls, flow.SaveFailed, store.Memory.Content), Is.EqualTo((1, true, disk)));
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

        /// <summary>前の保存の成功・失敗の案内を、結果の分からない保存の後まで残さない。</summary>
        [Test]
        public void OldSaveNoticeIsGoneAfterAnException(
            [Values("手動", "タイトルへ", "自動", "SaveNow", "やり直し")] string operation,
            [Values(Texts.Saved, Texts.Recovered, "失敗")] string before)
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            store.Memory.WriteFailure = before == Texts.Saved ? null : "容量が足りません";
            Pause(flow, Texts.Save);
            store.Memory.WriteFailure = before == "失敗" ? "容量が足りません" : null;
            if (before == Texts.Recovered) { Pick(flow, Texts.Save); }
            Assert.That(flow.Notice, Is.EqualTo(before == "失敗" ? flow.SaveMessage : before));
            Pick(flow, Texts.Resume);
            Wait(flow, 5);
            Assert.That(flow.Notice, Is.Not.Null, "遊ぶ画面へ持ち越している");
            Action act;
            switch (operation)
            {
                case "自動":
                    act = () => StepIntoTheGoal(flow);
                    break;
                case "SaveNow":
                    act = () => flow.SaveNow();
                    break;
                case "やり直し":
                    StepIntoTheGoal(flow);
                    ToClearScreen(flow);
                    store.Memory.WriteFailure = "容量が足りません";
                    flow.SaveNow();
                    act = () => Pick(flow, Texts.RetrySave);
                    break;
                default:
                    act = () => Pause(flow, operation == "手動" ? Texts.Save : Texts.SaveAndTitle);
                    break;
            }

            store.ThrowAtWrite = 1;
            Assert.Throws<NotSupportedException>(() => act());
            Assert.That((flow.SaveMessage, flow.Notice, flow.SaveFailed), Is.EqualTo((Texts.SaveUnfinished, (string?)null, true)));
        }

        /// <summary>確かめた上書きでも同じ。前の上書きの失敗の理由も残さない。</summary>
        [Test]
        public void OldSaveNoticeIsGoneAfterAFailedOverwrite([Values(true, false)] bool failedBefore)
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            Pause(flow, Texts.Save);
            if (failedBefore)
            {
                store.Memory.WriteFailure = "容量が足りません";
                Yes(flow);
                Assert.That(flow.Notice!.Contains("容量", StringComparison.Ordinal), Is.True);
                Pick(flow, Texts.Save);
            }

            store.ThrowAtWrite = 1;
            Assert.Throws<NotSupportedException>(() => Yes(flow));
            Assert.That((flow.SaveMessage, flow.Notice, store.Memory.Content), Is.EqualTo((Texts.SaveUnfinished, (string?)null, Broken)));
        }

        /// <summary>保存と関わりのない案内は、保存が例外で終わっても消さない。</summary>
        [Test]
        public void OtherNoticesSurviveAnException([Values("音", "補助")] string notice, [Values(true, false)] bool savedBefore)
        {
            var store = new ProbeStore(AlmostClear());
            var flow = Continue(store);
            if (savedBefore)
            {
                Pause(flow, Texts.Save);
                Pick(flow, Texts.Resume);
            }

            if (notice == "音") { flow.AudioReset(); }
            else { Tap(flow, FlowKey.Assist); }
            var shown = flow.Notice;
            Assert.That(shown, Is.Not.Null.And.Not.EqualTo(Texts.Saved));
            store.ThrowAtWrite = 1;
            Assert.Throws<NotSupportedException>(() => Pause(flow, Texts.Save));
            Assert.That((flow.SaveMessage, flow.Notice), Is.EqualTo((Texts.SaveUnfinished, shown)));
        }

        // ---- 1 フレームに数 Tick 進めるときの例外 ----

        /// <summary>自動保存の例外は、残りの Tick を進めてから、起きた所の記録を保って伝える。</summary>
        [Test]
        public void AutosaveExceptionKeepsItsOriginAndTheRestOfTheFrame()
        {
            var store = new ProbeStore(AlmostClear()) { WriteThrows = true };
            var flow = Continue(store);
            var start = flow.Tick;
            Hold(flow, FlowKey.Up, true);
            var error = Assert.Throws<NotSupportedException>(() => flow.Advance(flow.TimeOf(start + 8) + 1e-6));
            Assert.That((flow.Tick - start, flow.Run!.Stage, store.WriteCalls), Is.EqualTo((8L, 1, 1)));
            Assert.That(error!.Message, Is.EqualTo("書く 1"));
            Assert.That(error.StackTrace!.Contains("ProbeStore.TryWrite", StringComparison.Ordinal), Is.True, error.StackTrace);
        }

        /// <summary>入力を当てている途中の例外は、その場で伝える。同じフレームの続きの入力で起きる例外に隠されない。</summary>
        [Test]
        public void ExceptionWhileApplyingInputStopsTheFrame()
        {
            var store = new ProbeStore(AlmostClear()) { WriteThrows = true };
            var flow = Continue(store);
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            var start = flow.Tick;
            Press(flow, FlowKey.Confirm, 0.001);
            Press(flow, FlowKey.Confirm, 0.041);
            var error = Assert.Throws<NotSupportedException>(() => flow.Advance(flow.TimeOf(start + 5) + 1e-6));
            Assert.That((error!.Message, store.WriteCalls, flow.Tick), Is.EqualTo(("書く 1", 1, start)));

            // 残りは次のフレームで続き、2 回目の決定も 1 回だけ効く
            error = Assert.Throws<NotSupportedException>(() => flow.Advance(flow.TimeOf(start + 6) + 1e-6));
            Assert.That((error!.Message, store.WriteCalls, flow.Tick), Is.EqualTo(("書く 2", 2, start + 2)));
            store.WriteThrows = false;
            flow.Advance(flow.TimeOf(start + 7) + 1e-6);
            Assert.That((flow.Tick, store.WriteCalls, flow.Screen), Is.EqualTo((start + 7, 2, FlowScreen.Paused)));
            Pick(flow, Texts.Save);
            Assert.That(flow.SaveFailed, Is.False);
        }

        /// <summary>
        /// 自動保存の例外を伝える前に別の例外が起きたら、起きた順に両方を伝える。ためた入力は画面をまたいで効かないので、
        /// ふつうの操作では起きない。書いている最中に一時停止と「保存する」が届いたことにして起こす。
        /// </summary>
        [Test]
        public void LaterExceptionDoesNotHideTheAutosave()
        {
            var store = new ProbeStore(AlmostClear()) { WriteThrows = true };
            var flow = Continue(store);
            var start = flow.Tick;
            Hold(flow, FlowKey.Up, true);
            store.BeforeWrite = () =>
            {
                flow.FocusLost();
                Click(flow, flow.ScreenVersion, 1);
            };
            Exception? error = null;
            try
            {
                flow.Advance(flow.TimeOf(start + 8) + 1e-6);
            }
            catch (Exception caught) when (caught is NotSupportedException or AggregateException)
            {
                error = caught;
            }

            Assert.That((flow.Screen, flow.Run!.Stage, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, 1, 2)));
            var both = (error as AggregateException)?.InnerExceptions;
            Assert.That(both, Is.Not.Null, $"両方を伝える：{error!.Message}");
            Assert.That((both![0].Message, both[1].Message), Is.EqualTo(("書く 1", "書く 2")));
            Assert.That(both[0].StackTrace!.Contains("ProbeStore.TryWrite", StringComparison.Ordinal), Is.True);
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
