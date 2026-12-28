using System;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>既存のセーブの保護、新規開始・上書き・破棄の確認、確認の前後の入力。</summary>
    public sealed class SaveProtectionTests
    {
        private static readonly string _a = Saved(true, false, false);
        private static readonly string _b = Saved(true, true, false, 1200);

        private static bool Has(string? text, string part) => text != null && text.Contains(part, StringComparison.Ordinal);

        // ---- 新規開始の確認 ----

        [Test]
        public void NewRunOverAReadableSaveAsksAndCancelKeepsEverything()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            AssertAsking(flow);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewRun));
            Assert.That(Has(flow.ConfirmMessage, "失うセーブ：達成 1 / 3、課題 2 から、部品 16・18・26 個、実行 10.0 秒"), Is.True, flow.ConfirmMessage);
            No(flow);
            Assert.That((flow.Screen, flow.Cursor, flow.Confirming, flow.HasUnsaved), Is.EqualTo((FlowScreen.Title, 1, ConfirmKind.None, false)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, _a)));
            Pick(flow, Texts.Continue);
            Assert.That(Encode(flow), Is.EqualTo(_a));
        }

        /// <summary>確かめて始めても、その場では書かない。次の保存は確かめずに書ける。</summary>
        [Test]
        public void ConfirmedNewRunWritesNothingUntilItIsSaved()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            Yes(flow);
            Assert.That((flow.Screen, Encode(flow), flow.SaveFailed), Is.EqualTo((FlowScreen.Edit, Fresh(), false)));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, _a)));
            Wait(flow);
            Pause(flow, Texts.Save);
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((FlowScreen.Paused, 1, Fresh())));
        }

        [Test]
        public void NewRunStopsWhenTheSaveChangesDuringTheQuestion([Values("B", Broken, "消えた", Locked)] string now)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            var content = now == "B" ? _b : now == "消えた" ? null : now == Locked ? _a : now;
            store.Memory.Content = content;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            Yes(flow);
            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((FlowScreen.Title, ConfirmKind.None)));
            Assert.That(Has(flow.Notice, now == Locked ? "読めなくなりました" : "変わりました"), Is.True, flow.Notice);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, content)));

            // 前の答えを流用しない：読めるセーブがあれば、改めて確かめる
            Pick(flow, Texts.NewRun);
            Assert.That(flow.Screen, Is.EqualTo(now == "B" ? FlowScreen.Confirm : FlowScreen.Edit));
        }

        /// <summary>始める直前に読めなくなっていたセーブは、後から読めるようになっても、達成の自動保存で失わない。</summary>
        [TestCase(Broken)]
        [TestCase("B")]
        public void SaveFoundAfterALostReadIsProtected(string later)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            store.Memory.ReadFailure = Locked;
            StartNew(flow);
            Assert.That((flow.SaveFailed, Has(flow.SaveMessage, "保留")), Is.EqualTo((true, true)), "始めた時から保留を知らせる");
            store.Memory.ReadFailure = null;
            var content = store.Memory.Content = later == "B" ? _b : later;
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((store.WriteCalls, store.Memory.Content, flow.FoundSave), Is.EqualTo((0, content, later == "B")));
        }

        // ---- 自動保存・手動保存 ----

        /// <summary>自動の保存は確認を開かず、保留を 1 回だけ知らせる。</summary>
        [Test]
        public void SaveNowIsHeldWithoutOpeningAQuestion([Values(Broken, Locked, "B", "消えた")] string now)
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            var content = store.Memory.Content = now == "B" ? _b : now == "消えた" ? null : now == Locked ? _a : now;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            flow.TakeEvents();
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((FlowScreen.Edit, 0, content)));
            Assert.That((flow.SaveFailed, Has(flow.SaveMessage, "保留")), Is.EqualTo((true, true)));
            Assert.That(SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
        }

        /// <summary>手動の保存は、読めないだけのセーブには確認も出さず、読めるようになったら確かめてから置き換える。</summary>
        [Test]
        public void ManualSaveRecoversAfterTheLockIsReleased()
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            StartNew(flow);
            Place(flow, 12, 8, Part.Wood);
            Pause(flow, Texts.Save);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, true, 0)));
            store.Memory.ReadFailure = null;
            flow.TakeEvents();
            Pick(flow, Texts.SaveAndTitle);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            Assert.That(SaveEvents(flow), Is.Empty, "まだ失敗していない");
            Assert.That(Has(flow.ConfirmMessage, "失うセーブ：達成 1 / 3"), Is.True, flow.ConfirmMessage);
            Assert.That(Has(flow.ConfirmMessage, "保存する内容：達成 0 / 3、課題 1 から、部品 2・1・1 個"), Is.True, flow.ConfirmMessage);
            No(flow);
            Assert.That((flow.Screen, flow.Cursor, store.Memory.Content), Is.EqualTo((FlowScreen.Paused, 2, _a)));
            Pick(flow, Texts.SaveAndTitle);
            var expected = Encode(flow);
            Yes(flow);
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((FlowScreen.Title, 1, expected)));
            Assert.That((flow.HasSave, flow.FoundSave, flow.SaveMessage), Is.EqualTo((true, false, string.Empty)));
        }

        /// <summary>上書きの確認は、確かめた相手への 1 回だけに効く。確認中の SaveNow は何もしない。</summary>
        [Test]
        public void OverwriteAppliesOnlyToTheSaveThatWasShown(
            [Values("A", Broken, "消えた")] string asked,
            [Values("A", "B", Broken, Broken2, "消えた", Locked)] string now)
        {
            string? Content(string name) => name == "A" ? _a : name == "B" ? _b : name == "消えた" ? null : name;

            var store = new ProbeStore(Broken2);
            var flow = NewFlow(store);
            StartNew(flow);
            Place(flow, 12, 8, Part.Wood);
            store.Memory.Content = Content(asked);
            Pause(flow, Texts.Save);
            AssertAsking(flow);
            var content = now == Locked ? Content(asked) : Content(now);
            store.Memory.Content = content;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            var (reads, message) = (store.ReadCalls, flow.ConfirmMessage);
            flow.TakeEvents();
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((store.ReadCalls, flow.ConfirmMessage, flow.TakeEvents().Count), Is.EqualTo((reads, message, 0)));
            Yes(flow);
            var same = asked == now;
            Assert.That((flow.Screen, store.WriteCalls, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, same ? 1 : 0, !same)));
            Assert.That(store.Memory.Content, Is.EqualTo(same ? Encode(flow) : content));
            if (same) { Assert.That((flow.Notice, flow.SaveMessage), Is.EqualTo((Texts.Saved, ""))); }
            else { Assert.That(Has(flow.SaveMessage, now == Locked ? "読めません" : "変わりました"), Is.True, flow.SaveMessage); }
        }

        [Test]
        public void ConfirmationIsGoodForOneWriteOnly()
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            store.Memory.WriteFailure = Full;
            Pause(flow, Texts.Save);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, true, 1)));
            store.Memory.WriteFailure = null;
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((1, Broken)));
        }

        /// <summary>結果の画面でも、別のセーブが相手なら確かめてから置き換える。始め直しても守り続ける。</summary>
        [Test]
        public void ResultProtectsTheOtherSave([Values(true, false)] bool overwrite)
        {
            var store = new ProbeStore();
            var flow = FailedResult(store);
            var finished = Encode(flow);
            Pick(flow, Texts.PlayAgain);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Edit, true)), "続きから読んだだけのセーブは、始めた後も守る");
            Assert.That(Encode(flow), Is.EqualTo(Fresh()));

            store = new ProbeStore(finished);
            store.Memory.ReadFailure = Locked;
            flow = NewFlow(store);
            StartNew(flow);
            store.Memory.ReadFailure = null;
            Pause(flow, Texts.Save);
            if (overwrite)
            {
                Yes(flow);
                Assert.That(store.Memory.Content, Is.EqualTo(Fresh()));
                return;
            }

            No(flow);
            Pick(flow, Texts.LeaveWithoutSaving);
            Assert.That((flow.Screen, store.Memory.Content), Is.EqualTo((FlowScreen.Title, finished)), "始めたままなら、失う物がないので確かめない");
            Pick(flow, Texts.Continue);
            Assert.That((flow.Screen, Encode(flow)), Is.EqualTo((FlowScreen.Result, finished)));
        }

        // ---- 破棄 ----

        /// <summary>保存できていない全課題の達成は、確かめるまで捨てない。やめれば元の行へ戻り、保存し直せる。</summary>
        [TestCase(Texts.PlayAgain, ConfirmKind.Restart)]
        [TestCase(Texts.ToTitle, ConfirmKind.Leave)]
        public void UnsavedResultIsDiscardedOnlyAfterAsking(string item, ConfirmKind kind)
        {
            var store = new ProbeStore();
            var flow = FailedResult(store);
            var (disk, expected) = (store.Memory.Content, Encode(flow));
            Pick(flow, item);
            Assert.That(flow.Confirming, Is.EqualTo(kind));
            Assert.That(Has(flow.ConfirmMessage, "失う達成：課題 3"), Is.True, flow.ConfirmMessage);
            No(flow);
            Assert.That((flow.Screen, flow.CurrentItems[flow.Cursor], Encode(flow)), Is.EqualTo((FlowScreen.Result, item, expected)));
            Pick(flow, item);
            Yes(flow);
            Assert.That((flow.Screen, store.Memory.Content), Is.EqualTo((kind == ConfirmKind.Leave ? FlowScreen.Title : FlowScreen.Edit, disk)));
            if (kind == ConfirmKind.Restart) { return; }
            Assert.That(flow.Notice, Is.EqualTo(Texts.LeftWithoutSaving));
            Pick(flow, Texts.Continue);
            Assert.That(Encode(flow), Is.EqualTo(disk));
        }

        /// <summary>保存できている結果からは、確かめずに離れられる。</summary>
        [TestCase(Texts.PlayAgain, FlowScreen.Edit)]
        [TestCase(Texts.ToTitle, FlowScreen.Title)]
        public void SavedResultLeavesWithoutAsking(string item, FlowScreen expected)
        {
            var store = new ProbeStore();
            var flow = WrittenResult(store);
            var saved = store.Memory.Content;
            Pick(flow, item);
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((expected, 1, saved)));
        }

        /// <summary>一時停止からの破棄をやめても、実行中の物理と編集は変わらない。</summary>
        [Test]
        public void CancelledLeaveKeepsTheSimulation()
        {
            var store = new ProbeStore(_a);
            var flow = Continue(store);
            store.Memory.WriteFailure = Full;
            Tap(flow, FlowKey.ToggleRun);
            Wait(flow, 30);
            var (text, hash) = (Encode(flow), flow.Simulation!.Hash());
            Pause(flow, Texts.Save);
            Pick(flow, Texts.LeaveWithoutSaving);
            Wait(flow);
            Tap(flow, FlowKey.Back);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Paused, 3)));
            Assert.That((Encode(flow), flow.Simulation!.Hash()), Is.EqualTo((text, hash)));
            Pick(flow, Texts.Resume);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Run));
        }

        /// <summary>タイトルへ離れたら、残っている機械は進行ではない。保存しても何も書かない。</summary>
        [Test]
        public void NothingIsSavedFromTheTitle()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Assert.That((flow.SaveNow(), flow.HasUnsaved, store.WriteCalls), Is.EqualTo((false, false, 0)));
            Pick(flow, Texts.Continue);
            Pause(flow, Texts.SaveAndTitle);
            store.Memory.Content = _b;
            Assert.That((flow.SaveNow(), store.WriteCalls, store.Memory.Content), Is.EqualTo((false, 1, _b)));
        }

        // ---- タイトル ----

        [Test]
        public void RereadingNeverWritesOrReportsASave()
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            Assert.That(Has(flow.SaveMessage, "読めません"), Is.True, "起動した時から知らせる");
            Pick(flow, Texts.Reread);
            Assert.That((flow.HasSave, flow.CurrentItems[0], flow.Notice), Is.EqualTo((false, Texts.Reread, Texts.StillUnreadable)));
            store.Memory.ReadFailure = null;
            Pick(flow, Texts.Reread);
            Assert.That((flow.Screen, flow.HasSave, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true, true)));
            Assert.That((store.WriteCalls, store.DeleteCalls, SaveEvents(flow).Count), Is.EqualTo((0, 0, 0)));
            Pick(flow, Texts.Continue);
            Assert.That(Encode(flow), Is.EqualTo(_a));
            Pause(flow, Texts.Save);
            Assert.That((flow.SaveFailed, store.WriteCalls), Is.EqualTo((false, 1)), "引き継いだセーブには確かめずに書ける");
        }

        /// <summary>続きからを選んだ時に読めなければ、始めずにタイトルへ留まる。</summary>
        [TestCase(Broken)]
        [TestCase(Locked)]
        [TestCase("消えた")]
        public void ContinueRereadsBeforeStarting(string now)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            store.Memory.Content = now == "消えた" ? null : now == Locked ? _a : now;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            Pick(flow, Texts.Continue);
            Assert.That((flow.Screen, flow.HasSave), Is.EqualTo((FlowScreen.Title, false)));
            Assert.That(flow.Notice, Is.EqualTo(now == "消えた" ? Texts.NoSave : Texts.StillUnreadable));
        }

        /// <summary>読み直しに成功すると先頭が「つづきから」に替わる。続けて押した決定・クリックで、内容を見ないまま始めない。</summary>
        [Test]
        public void MashingAfterARereadDoesNotStart([Values(true, false)] bool click)
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            store.Memory.ReadFailure = null;
            for (var i = 0; i < 10; i++)
            {
                if (click) { Click(flow, 0); }
                else { Tap(flow, FlowKey.Confirm); }
                Wait(flow, 8);
            }

            Assert.That((flow.Screen, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true)));
            Wait(flow);
            Tap(flow, FlowKey.Confirm);
            Assert.That((flow.Screen, Encode(flow)), Is.EqualTo((FlowScreen.Edit, _a)));
        }

        /// <summary>「つづきから」に失敗すると先頭が「セーブを読み直す」に替わる。続けて押した決定で、読み直しまで進まない。</summary>
        [Test]
        public void MashingAfterAFailedContinueDoesNotReread()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            store.Memory.ReadFailure = Locked;
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.CurrentItems[0], Is.EqualTo(Texts.Reread));
            var reads = store.ReadCalls;
            for (var i = 0; i < 10; i++)
            {
                Tap(flow, FlowKey.Confirm);
                Wait(flow, 8);
            }

            Assert.That(store.ReadCalls, Is.EqualTo(reads));
            Wait(flow);
            Tap(flow, FlowKey.Confirm);
            Assert.That(store.ReadCalls, Is.GreaterThan(reads), "間が空けば読み直せる");
        }

        // ---- 確認の前後の入力 ----

        /// <summary>確認の間は、編集のクリック・ホイール・部品・R・Tab が、機械にも部品の選択にも届かない。</summary>
        [Test]
        public void EditingInputDoesNothingDuringTheQuestion()
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            Pause(flow, Texts.Save);
            Wait(flow);
            var (text, selected, message) = (Encode(flow), flow.Selected, flow.ConfirmMessage);
            Cell(flow, 12, 8);
            Cell(flow, 4, 2, erase: true);
            flow.PartClick(flow.TimeOf(flow.Tick) + 0.001, Part.Propeller);
            flow.Wheel(flow.TimeOf(flow.Tick) + 0.001, 1);
            foreach (var key in new[] { FlowKey.ToggleRun, FlowKey.NextChallenge, FlowKey.Digit8 }) { Press(flow, key); }
            flow.StepOneTick();
            AssertAsking(flow);
            Assert.That((Encode(flow), flow.Selected, flow.ConfirmMessage, flow.Simulation), Is.EqualTo((text, selected, message, default(Simulation))));
        }

        /// <summary>「始める」をダブルクリックしても、2 回目が始めたばかりの盤に部品を置かず、消さず、部品も選ばない。間が空けば効く。</summary>
        [Test]
        public void SecondClickOfTheAnswerDoesNotTouchTheNewMachine()
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            Wait(flow);
            Click(flow, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            for (var i = 0; i < ContraptionFlow.GuardTicks - 2; i++)
            {
                Cell(flow, 8, 5);
                Cell(flow, 4, 2, erase: true);
                flow.PartClick(flow.TimeOf(flow.Tick) + 0.001, Part.Iron);
                Tap(flow, FlowKey.Back);
            }

            Assert.That((flow.Screen, Encode(flow), flow.Selected), Is.EqualTo((FlowScreen.Edit, Fresh(), Part.Wood)));
            Wait(flow, 2);
            Cell(flow, 8, 5);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(8, 5), Is.EqualTo(Part.Wood), "連打していても、決まった間だけで終わる");
        }

        /// <summary>決定を受け付けない間も、部品の選択・実行・課題の切替と、選ぶキーは効く。</summary>
        [Test]
        public void GuardHoldsBackOnlyDecisionsAndClicks()
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            AssertAsking(flow);
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm), "決定だけを捨てる");
            Wait(flow);
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Digit4);
            Tap(flow, FlowKey.NextChallenge);
            Tap(flow, FlowKey.ToggleRun);
            Assert.That((flow.Selected, flow.Challenge, flow.Screen), Is.EqualTo((Part.Wheel, 1, FlowScreen.Run)));
        }

        /// <summary>保存し直しに成功すると先頭の項目が消える。続けて押した決定で、もう一度・タイトルへ進まない。</summary>
        [Test]
        public void MashingAfterARetryDoesNotPickAnotherItem([Values(0, 1)] int row)
        {
            var store = new ProbeStore();
            var flow = FailedResult(store);
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Confirm);
            Assert.That((store.WriteCalls, flow.Cursor, flow.SaveFailed), Is.EqualTo((3, 0, true)), "失敗したら同じ行ですぐやり直せる");
            store.Memory.WriteFailure = null;
            Tap(flow, FlowKey.Confirm);
            Assert.That((flow.SaveFailed, flow.CurrentItems[0]), Is.EqualTo((false, Texts.PlayAgain)));
            for (var i = 0; i < 20; i++)
            {
                Click(flow, row);
                Tap(flow, FlowKey.Confirm);
                Wait(flow, 10);
            }

            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Result, 4)));
        }

        /// <summary>全課題を達成したセーブで「つづきから」を連打しても、「もう一度」は選ばれない。間が空けば選べ、読んだだけの記録なので、失うと確かめてから始まる。</summary>
        [Test]
        public void MashingContinueOnAFinishedSaveStaysOnTheResult()
        {
            var flow = NewFlow(new ProbeStore(Saved(true, true, true)));
            for (var i = 0; i < 20; i++)
            {
                Tap(flow, FlowKey.Confirm);
                Wait(flow, 10);
            }

            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Result, 0)));
            Wait(flow);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewRun));
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
        }

        /// <summary>確認を閉じた Esc・Enter の連打は、一時停止を閉じず、次の項目も選ばない。</summary>
        [Test]
        public void MashingAfterCancelStaysOnTheMenu([Values(FlowKey.Back, FlowKey.Confirm)] FlowKey key)
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            Pause(flow, Texts.Save);
            Wait(flow);
            for (var i = 0; i < 20; i++)
            {
                Tap(flow, key);
                Wait(flow, 8);
            }

            Assert.That((flow.Screen, flow.Cursor, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, 1, 0)));
        }

        /// <summary>一時停止で初めて失敗すると項目が増える。前の並びを見て押したクリックと、続けて押した決定は当てない。</summary>
        [Test]
        public void FirstFailureChangesTheItemsAndDropsPendingClicks()
        {
            var store = new ProbeStore(_a);
            var flow = Continue(store);
            store.Memory.WriteFailure = Full;
            Tap(flow, FlowKey.Back);
            var version = flow.ScreenVersion;
            Click(flow, 1);
            Click(flow, 2);
            flow.StepOneTick();
            Assert.That(flow.ScreenVersion, Is.GreaterThan(version), "項目の並びが変わった");
            Assert.That((store.WriteCalls, flow.Screen, flow.CurrentItems.Length), Is.EqualTo((1, FlowScreen.Paused, 4)));
            Tap(flow, FlowKey.Confirm);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        /// <summary>メニューを開いている間の SaveNow で項目が増減しても、選んでいる行は並びの中に収まる。</summary>
        [Test]
        public void SaveNowOnAMenuKeepsTheCursorInTheItems()
        {
            var store = new ProbeStore();
            var flow = FailedResult(store);
            Tap(flow, FlowKey.Up);
            Assert.That(flow.Cursor, Is.EqualTo(2));
            var version = flow.ScreenVersion;
            store.Memory.WriteFailure = null;
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That((flow.CurrentItems.Length, flow.Cursor, flow.ScreenVersion > version), Is.EqualTo((2, 0, true)));
        }

        /// <summary>フォーカスを失う前の入力と、取り戻すためのクリックは、確認の答えにしない。</summary>
        [Test]
        public void LostFocusNeverAnswers()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            Wait(flow);
            Click(flow, 1);
            flow.FocusLost();
            Click(flow, 1);
            flow.DropPendingClicks();
            Wait(flow);
            AssertAsking(flow);
            Click(flow, 1);
            flow.StepOneTick();
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Edit, 0)), "その後のクリックは効く");
        }

        /// <summary>ふだんの保存・再開・編集には、受け付けない時間を入れない。</summary>
        [Test]
        public void OrdinaryMenusHaveNoDelay()
        {
            var flow = NewFlow(new ProbeStore());
            Tap(flow, FlowKey.Confirm);
            Place(flow, 12, 8, Part.Wood);
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That((flow.SaveFailed, flow.Notice), Is.EqualTo((false, Texts.Saved)));
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Place(flow, 13, 8, Part.Wood);
        }

        /// <summary>理由が長くても、案内と確認の文が画面からはみ出すほど長くならない。</summary>
        [Test]
        public void LongReasonsAreCut()
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = new string('長', 5000);
            var flow = NewFlow(store);
            Assert.That(flow.SaveMessage.Length, Is.LessThan(200));
            StartNew(flow);
            Assert.That(flow.SaveMessage.Length, Is.LessThan(200));
        }

        [Test]
        public void PilotRefusesToStartOverAnExistingSave([Values(Broken, Locked, "A")] string now)
        {
            var store = new ProbeStore(now == Broken ? Broken : _a);
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            var flow = NewFlow(store);
            Assert.Throws<InvalidOperationException>(() => _ = new Pilot(flow, store));
        }

        [Test]
        public void BoundaryAnswers([Values] bool oldDirection, [Values] bool oldAnswer,
            [Values] bool together, [Values(0, 300)] int origin)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            flow.Start(origin);
            Pick(flow, Texts.NewRun);
            Wait(flow);
            var reads = store.ReadCalls;
            var now = flow.TimeOf(flow.Tick);
            var before = origin + 0.001;
            var direction = oldDirection ? before : now;
            flow.Key(direction, FlowKey.Down, true, 1);
            flow.Key(direction, FlowKey.Down, false, 1);
            if (!together) { flow.StepOneTick(); }
            var answer = oldAnswer ? before : flow.TimeOf(flow.Tick);
            flow.Key(answer, FlowKey.Confirm, true, 2);
            flow.Key(answer, FlowKey.Confirm, false, 2);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(oldAnswer ? FlowScreen.Confirm :
                oldDirection ? FlowScreen.Title : FlowScreen.Edit));
            if (oldAnswer) { Assert.That(flow.Cursor, Is.EqualTo(oldDirection ? 0 : 1)); }
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, _a)));
            if (!oldDirection && !oldAnswer) { return; }

            Assert.That(store.ReadCalls, Is.EqualTo(reads));
            var restart = NewFlow(store);
            Pick(restart, Texts.Continue);
            Assert.That(Encode(restart), Is.EqualTo(_a));
        }

        [Test]
        public void BoundaryAutoSave([Values("normal", "failure", "replace", "throw")] string path)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            Wait(flow);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(store.WriteCalls, Is.Zero);
            if (path == "replace") { store.Memory.Content = _b; }
            if (path == "failure") { store.Memory.WriteFailure = "失敗"; }
            if (path == "throw") { store.WriteThrows = true; }

            void ReachSave()
            {
                Wait(flow);
                var sample = SampleDesigns.For(flow.Challenge);
                for (var y = 0; y < Machine.Height; y++)
                {
                    for (var x = 0; x < Machine.Width; x++)
                    {
                        var part = sample.At(x, y);
                        if (part != Part.Empty && flow.Machine.At(x, y) != part) { Place(flow, x, y, part); }
                    }
                }

                Solve(flow);
            }

            if (path == "throw") { Assert.Throws<NotSupportedException>(ReachSave); }
            else { ReachSave(); }
            Assert.That(store.WriteCalls, Is.EqualTo(path == "replace" ? 0 : 1));
            Assert.That(store.Memory.Writes, Is.EqualTo(path == "normal" ? 1 : 0));
            if (path == "normal") { Assert.That(store.Memory.Content, Is.Not.EqualTo(_a)); }
            else
            {
                Assert.That(flow.SaveFailed, Is.True);
                Assert.That(store.Memory.Content, Is.EqualTo(path == "replace" ? _b : _a));
            }

            store.Memory.WriteFailure = null;
            store.WriteThrows = false;
            var restart = NewFlow(store);
            Pick(restart, Texts.Continue);
            Assert.That(restart.Screen, Is.EqualTo(FlowScreen.Edit));
            if (path is "failure" or "throw") { Assert.That(Encode(restart), Is.EqualTo(_a)); }
        }

        [Test]
        public void BoundaryGuard([Values(0, 28, 29, 30, 31, 40)] int ticks,
            [Values] bool delayed, [Values] bool click)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            var at = flow.TimeOf(flow.Tick + ticks);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 1);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, false, 1);
            Wait(flow, delayed ? 45 : ticks);
            if (click) { flow.MenuClick(at, 1); }
            else { flow.Key(at, FlowKey.Confirm, true, 2); }
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(ticks < 29 ? FlowScreen.Confirm : FlowScreen.Edit));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void BoundaryDeadline([Values("normal", "extend", "restart", "skip")] string path,
            [Values(-1, 0, 1)] int offset)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            var remaining = 29;
            if (path == "extend")
            {
                Wait(flow, 16);
                flow.MenuClick(flow.TimeOf(flow.Tick), 1);
                flow.StepOneTick();
            }

            if (path == "restart") { flow.Start(300); }
            if (path == "skip")
            {
                var tick = flow.Tick;
                flow.Advance(flow.TimeOf(tick) + 10);
                remaining -= (int)(flow.Tick - tick);
            }

            Wait(flow, remaining);
            var at = flow.TimeOf(flow.Tick) + (offset * 0.0001);
            Wait(flow);
            flow.MenuClick(at, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(offset < 0 ? FlowScreen.Confirm : FlowScreen.Edit));
        }

        [Test]
        public void BoundaryDirection([Values(-1, 0, 1)] int offset,
            [Values(0, 30, 60, 120)] int fps)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            var opened = flow.TimeOf(flow.Tick);
            if (fps == 0) { flow.Advance(opened + 10); }
            else
            {
                for (var i = 1; i <= fps; i++) { flow.Advance(opened + ((double)i / fps)); }
            }

            flow.Key(opened + (offset * 0.0001), FlowKey.Down, true, 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(offset < 0 ? 0 : 1));
            flow.Key(opened - 0.001, FlowKey.Down, false, 1);
            flow.StepOneTick();
            Wait(flow, 60);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(offset < 0 ? 1 : 0));
        }

        [Test]
        public void BoundaryReentry([Values("click", "back", "direction", "between", "restart")] string path)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            Wait(flow);
            var old = flow.TimeOf(flow.Tick);
            Tap(flow, FlowKey.Back);
            Pick(flow, Texts.NewRun);
            if (path == "click") { flow.MenuClick(old, 1); }
            if (path == "back") { flow.Key(old, FlowKey.Back, true, 2); }
            if (path == "direction") { flow.Key(old, FlowKey.Down, true, 1); }
            if (path == "between") { flow.Key(flow.TimeOf(flow.Tick - 1), FlowKey.Down, true, 1); }
            if (path == "restart")
            {
                flow.Key(1.01, FlowKey.Down, true, 1);
                flow.Start(1);
            }

            // 長押しのリピートで一周する前にも調べる。
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.Zero);
            Wait(flow, 28);
            Assert.That(flow.Cursor, Is.Zero);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 3);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Confirm, true, 4);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
        }

        [Test]
        public void BoundaryOverwrite([Values] bool throwing)
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            Pause(flow, Texts.Save);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            Wait(flow);
            flow.MenuClick(0.001, 1);
            flow.StepOneTick();
            Assert.That(store.WriteCalls, Is.Zero);
            Tap(flow, FlowKey.Down);
            store.WriteThrows = throwing;
            var at = flow.TimeOf(flow.Tick);
            flow.Key(at, FlowKey.Confirm, true, 2);
            flow.Key(at, FlowKey.Down, true, 3);
            if (throwing) { Assert.Throws<NotSupportedException>(flow.StepOneTick); }
            else { flow.StepOneTick(); }
            var row = flow.Cursor;
            Wait(flow, 45);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Cursor, Is.EqualTo(row));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            if (throwing) { Assert.That(store.Memory.Content, Is.EqualTo(Broken)); }
        }

        [Test]
        public void BoundaryDiscard([Values] bool restart)
        {
            var store = new ProbeStore();
            var flow = FailedResult(store);
            var progress = Encode(flow);
            var content = store.Memory.Content;
            var calls = store.WriteCalls;
            Pick(flow, restart ? Texts.PlayAgain : Texts.ToTitle);
            Assert.That(flow.Confirming, Is.EqualTo(restart ? ConfirmKind.Restart : ConfirmKind.Leave));
            Wait(flow);
            flow.Key(0.001, FlowKey.Down, true, 1);
            flow.Key(0.001, FlowKey.Confirm, true, 2);
            flow.MenuClick(0.001, 1);
            Wait(flow, 60);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That(Encode(flow), Is.EqualTo(progress));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((calls, content)));
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(restart ? FlowScreen.Edit : FlowScreen.Title));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((calls, content)));
        }

        [Test]
        public void BoundaryRestartClearsHeldAndPending()
        {
            var flow = NewFlow(new ProbeStore(_a));
            flow.Start(300);
            Pick(flow, Texts.NewRun);
            var at = flow.TimeOf(flow.Tick);
            flow.Key(at, FlowKey.Down, true, 1);
            flow.StepOneTick();
            flow.Key(1.1, FlowKey.Up, true, 2);
            flow.Start(1);
            Wait(flow, 45);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Up);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void BoundaryOldPressCannotExtend([Values] bool click)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            var old = flow.TimeOf(flow.Tick) - 0.002;
            Wait(flow, 12);
            if (click) { flow.MenuClick(old, 1); }
            else { flow.Key(old, FlowKey.Confirm, true, 2); }
            Wait(flow, 17);
            Tap(flow, FlowKey.Down);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Confirm, true, 2);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
        }

        [Test]
        public void BoundaryQuestionInputDoesNotReachPlay()
        {
            var flow = NewFlow(new ProbeStore(_a));
            var control = NewFlow(new ProbeStore(_a));
            foreach (var game in new[] { flow, control })
            {
                Pick(game, Texts.NewRun);
                Wait(game);
                Tap(game, FlowKey.Down);
                Tap(game, FlowKey.Confirm);
                Wait(game, 40);
            }

            var old = flow.TimeOf(flow.Tick - 42);
            flow.PartClick(old, Part.Balloon);
            flow.CellClick(old, 2, 0, false);
            flow.Wheel(old, 1);
            Wait(flow, 4);
            Wait(control, 4);
            Assert.That(Encode(flow), Is.EqualTo(Encode(control)));
            Assert.That(flow.Selected, Is.EqualTo(control.Selected));
        }

        [Test]
        public void BoundaryFutureClickKeepsTheReceivingScreen()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            // タイトルの項目 1 と承認の項目 1 を、適用時刻だけでは区別できない。
            flow.MenuClick(flow.TimeOf(100), 1);
            Pick(flow, Texts.NewRun);
            Wait(flow, 110);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(store.WriteCalls, Is.Zero);
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
        }

        [Test]
        public void BoundaryAfterAnswer([Values(false, true)] bool delayed)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            Wait(flow);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            var screen = flow.Screen;
            var at = flow.TimeOf(flow.Tick) + 0.001;
            if (delayed) { Wait(flow, 40); }
            flow.Key(at, FlowKey.Back, true, 1);
            flow.Key(at, FlowKey.Back, false, 1);
            Wait(flow, delayed ? 1 : 41);
            Assert.That(flow.Screen, Is.EqualTo(screen));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void BoundaryDelayedBoard([Values(-1, 0, 1)] int offset)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            Wait(flow);
            flow.MenuClick(flow.TimeOf(flow.Tick), 1);
            flow.StepOneTick();
            var at = flow.TimeOf(flow.Tick + 29) + (offset * 0.0001);
            Wait(flow, 40);
            flow.CellClick(at, 12, 8, false);
            flow.PartClick(at, Part.Balloon);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(12, 8), Is.EqualTo(offset < 0 ? Part.Empty : Part.Wood));
            Assert.That(flow.Selected, Is.EqualTo(offset < 0 ? Part.Wood : Part.Balloon));
        }
    }
}
