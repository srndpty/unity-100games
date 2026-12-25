using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>連打・同じフレームの複数の入力・古いクリックで、セーブを失わない。</summary>
    public sealed class ConfirmInputTests
    {
        private static readonly string _old = SaveSteps.Morning(4, 7);

        /// <summary>確認を描く前に受け取った「決定 → 下 → 決定」では上書きしない。描いた後なら、すぐ選べる。</summary>
        [Test]
        public void InputsReceivedBeforeTheQuestion_DoNotAnswerIt()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.Open(store);
            foreach (var b in new[] { InputButton.Confirm, InputButton.Down, InputButton.Confirm }) { f.Press(b); }
            f.FlushIntents();
            Assert.That((f.Screen, f.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.OverwriteConfirm, SaveSteps.Cancel, 0)));
            f.Press(InputButton.Down);
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That((f.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Playing, 1)));
        }

        /// <summary>答えた後に受け取っていた残りの入力で、タイトルの項目や朝の行動を選ばない。</summary>
        [Test]
        public void InputsReceivedBeforeTheAnswer_DoNotReachTheNextScreen([Values(true, false)] bool yes)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.AskAbout(store);
            if (yes) { f.Press(InputButton.Down); }
            f.Press(InputButton.Confirm);
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That((f.Screen, f.Commands), Is.EqualTo((yes ? FlowScreen.Playing : FlowScreen.Title, 0)));
        }

        /// <summary>タイトルへ戻った直後の決定の連打で、読めているセーブを捨てて新しく始めない。方向キーかクリックならすぐ選べる。</summary>
        [Test]
        public void MashingConfirmIntoTheTitle_StartsNothing([Values("操作説明", "一時停止", "結果")] string from, [Values(1, 5, 29)] int gap)
        {
            var store = new ProbeStore(from == "結果" ? null : _old);
            var f = SaveSteps.Open(store);
            if (from == "操作説明") { AppLab.ClickNow(f, SummerFlow.TitleHowTo); }
            else if (from == "一時停止")
            {
                SaveSteps.Continue(f);
                AppLab.Tap(f, InputButton.Cancel);
                AppLab.Tap(f, InputButton.Down);
            }
            else
            {
                SaveSteps.New(f);
                SaveSteps.Finish(f);
            }

            var (writes, content) = (store.WriteCalls, store.Content);
            for (int t = 0; t < SummerFlow.GuardTicks; t += gap)
            {
                f.Press(InputButton.Confirm);
                f.StepTicks(t + gap < SummerFlow.GuardTicks ? gap : 0);
            }

            Assert.That((f.Screen, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Title, writes, content)));
            AppLab.Tap(f, InputButton.Down);
            AppLab.Tap(f, InputButton.Up);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That((f.Screen, f.Day), Is.EqualTo((FlowScreen.Playing, from == "結果" ? 1 : 4)), "方向キーで選び直せばすぐ始まる（セーブがあれば「つづきから」）");
        }

        /// <summary>戻った・選んだ時にセーブが読めるようになっても、同じ決定の連打で再開して朝の行動まで選ばない。方向キー・クリック・時間が経った後ならすぐ選べる。</summary>
        [Test]
        public void MashingConfirmIntoARecoveredSave_StartsNothing(
            [Values("操作説明", "確認のやめる", "はじめから")] string from, [Values(1, 5, 29)] int gap, [Values("方向キー", "クリック", "待つ")] string then)
        {
            var store = new ProbeStore(_old) { ReadFailure = "ロック" };
            var f = SaveSteps.Open(store);
            if (from == "操作説明") { AppLab.ClickNow(f, SummerFlow.TitleHowTo); }
            else if (from == "確認のやめる") { SaveSteps.New(f); }
            store.ReadFailure = null;
            for (int t = 0; t < SummerFlow.GuardTicks; t += gap)
            {
                f.Press(InputButton.Confirm);
                f.StepTicks(t + gap < SummerFlow.GuardTicks ? gap : 0);
            }

            Assert.That((f.Screen, f.Commands, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Title, 0, 0, _old)));
            Assert.That((f.MenuCursor, f.Notice.Contains("読めるようになりました", System.StringComparison.Ordinal)), Is.EqualTo((SummerFlow.TitleContinue, true)));
            if (then == "クリック") { SaveSteps.Continue(f); }
            else
            {
                if (then == "待つ") { f.StepTicks(SummerFlow.GuardTicks); }
                else
                {
                    AppLab.Tap(f, InputButton.Down);
                    AppLab.Tap(f, InputButton.Up);
                }

                AppLab.Tap(f, InputButton.Confirm);
            }

            Assert.That((f.Screen, f.Day, f.Commands), Is.EqualTo((FlowScreen.Playing, 4, 0)));
        }

        [Test]
        public void ConfirmWorksAgain_AfterTheGuard()
        {
            var f = SaveSteps.Open(new ProbeStore(_old));
            SaveSteps.HowToAndBack(f);
            f.StepTicks(SummerFlow.GuardTicks - 1);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            f.StepTicks(1);
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Playing));
        }

        /// <summary>読み直しに失敗した「つづきから」を連打しても、「はじめから」には変わらない。</summary>
        [Test]
        public void MashingContinue_WhileUnreadable_StartsNothing()
        {
            var store = new ProbeStore(_old);
            var f = SaveSteps.Open(store);
            store.ReadFailure = "ロック";
            for (int i = 0; i < 20; i++)
            {
                f.Press(InputButton.Confirm);
                f.Press(InputButton.Confirm);
                f.StepTicks(3);
            }

            Assert.That((f.Screen, f.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.Title, SummerFlow.TitleContinue, 0)));
            Assert.That(f.Notice, Does.Contain("ロック"));
        }

        /// <summary>見つけたセーブを勧めた・「つづきから」に失敗した後に、その前に受け取った入力で次の項目を選ばない。</summary>
        [Test]
        public void InputsReceivedBeforeTheNews_DoNotChooseTheNextItem([Values(true, false)] bool found)
        {
            var store = new ProbeStore(found ? null : _old);
            var f = SaveSteps.Open(store);
            if (found) { store.Content = _old; }
            else { store.ReadFailure = "ロック"; }

            foreach (var b in new[] { InputButton.Confirm, InputButton.Up, InputButton.Confirm }) { f.Press(b); }
            f.FlushIntents();
            Assert.That((f.Screen, f.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.Title, SummerFlow.TitleContinue, 0)));
        }

        /// <summary>操作説明を開いた決定と同じフレームの残りの入力で、読む前に閉じない。次のフレームの入力なら、すぐ閉じる。</summary>
        [Test]
        public void InputsReceivedBeforeHowTo_DoNotCloseIt([Values(InputButton.Confirm, InputButton.Cancel)] InputButton second)
        {
            var f = SaveSteps.Open(new ProbeStore());
            AppLab.Tap(f, InputButton.Down);
            AppLab.Tap(f, InputButton.Down);
            f.Press(InputButton.Confirm);
            f.Press(second);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.HowTo));
            AppLab.Tap(f, second);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>一時停止を描く前に受け取った「下 → 決定」で、タイトルへ戻らない。</summary>
        [Test]
        public void InputsReceivedBeforeThePause_DoNotLeaveTheSummer()
        {
            var f = SaveSteps.Open(new ProbeStore());
            SaveSteps.New(f);
            foreach (var b in new[] { InputButton.Cancel, InputButton.Down, InputButton.Confirm }) { f.Press(b); }
            f.FlushIntents();
            Assert.That((f.Screen, f.MenuCursor), Is.EqualTo((FlowScreen.Paused, SummerFlow.PauseResume)));
        }

        /// <summary>「つづける」の決定の 2 回押しで、朝の行動を選ばない。</summary>
        [Test]
        public void InputsReceivedBeforeResuming_DoNotChooseTheAction()
        {
            var f = SaveSteps.Open(new ProbeStore());
            SaveSteps.New(f);
            AppLab.Tap(f, InputButton.Cancel);
            f.Press(InputButton.Confirm);
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That((f.Screen, f.View, f.Commands), Is.EqualTo((FlowScreen.Playing, PlayView.Morning, 0)));
        }

        /// <summary>ED の最後の行を送った決定の残りで、結果画面（と、セーブを消せなかった案内）を飛ばさない。</summary>
        [Test]
        public void InputsReceivedBeforeTheResult_DoNotSkipIt()
        {
            var store = new ProbeStore { DeleteFailure = "使用中" };
            var f = SaveSteps.Open(store);
            SaveSteps.New(f);
            SaveSteps.ToLastText(f);
            f.Press(InputButton.Confirm);
            f.Press(InputButton.Confirm);
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(f.Notice, Does.Contain("使用中"));
        }

        /// <summary>遊んでいる間の会話送りは画面が替わらないので、同じフレームの決定を 1 つも捨てない。</summary>
        [Test]
        public void ConfirmsInOneFrame_StillAdvanceTheText()
        {
            var one = SaveSteps.Open(new ProbeStore());
            var many = SaveSteps.Open(new ProbeStore());
            foreach (var f in new[] { one, many }) { SaveSteps.New(f); }
            for (int i = 0; i < 30; i++)
            {
                AppLab.Tap(one, InputButton.Confirm);
                many.Press(InputButton.Confirm);
            }

            many.FlushIntents();
            Assert.That((many.View, many.FullText, many.SummerHash), Is.EqualTo((one.View, one.FullText, one.SummerHash)));
            Assert.That(many.Commands, Is.EqualTo(one.Commands).And.GreaterThan(2));
        }

        /// <summary>項目の意味が替わった後に、替わる前に描いた画面へのクリックを当てない。</summary>
        [Test]
        public void ClickOnAnOlderPicture_IsDropped()
        {
            var store = new ProbeStore(_old) { ReadFailure = "ロック" };
            var f = SaveSteps.Open(store);
            store.ReadFailure = null;
            var version = f.Version;
            SaveSteps.New(f);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            f.Enqueue(Intent.Click(SummerFlow.TitleNew, version));
            f.FlushIntents();
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            version = f.Version;
            SaveSteps.New(f);
            f.Enqueue(Intent.Click(SaveSteps.Yes, version));
            f.FlushIntents();
            Assert.That((f.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.OverwriteConfirm, 0)));
        }

        [Test]
        public void FocusLossWhileAsking_KeepsTheQuestion_AndTheDefault()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.AskAbout(store);
            f.Press(InputButton.Down);
            f.OnFocusChanged(false);
            f.Press(InputButton.Confirm);
            f.StepTicks(5);
            f.OnFocusChanged(true);
            f.FlushIntents();
            Assert.That((f.Screen, f.MenuCursor, store.WriteCalls), Is.EqualTo((FlowScreen.OverwriteConfirm, SaveSteps.Cancel, 0)));
            AppLab.Tap(f, InputButton.Confirm);
            Assert.That((f.Screen, store.Content), Is.EqualTo((FlowScreen.Title, SaveSteps.Broken)));
        }
    }
}
