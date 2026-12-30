using System;
using System.Collections.Generic;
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
        private static readonly string _a = Fresh(7);
        private static readonly string _b = Fresh(8);

        private static List<FlowEvent> SaveEvents(EchoFlow flow) =>
            flow.TakeEvents().FindAll(x => x is FlowEvent.Saved or FlowEvent.SaveFailed);

        // ---- 新規開始の確認 ----

        [Test]
        public void NewRunOverAReadableSaveAsksAndCancelKeepsEverything()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            AssertAsking(flow);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewRun));
            Assert.That(flow.ConfirmMessage.Contains("失うセーブ：第 1 問の始め、0.0 秒、衝突 0 回", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            No(flow);
            Assert.That((flow.Screen, flow.Cursor, flow.Run, flow.Confirming), Is.EqualTo((FlowScreen.Title, 1, default(EchoRun), ConfirmKind.None)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, _a)));
            Pick(flow, Texts.Continue);
            Assert.That(flow.Run!.Seed, Is.EqualTo(7));
        }

        /// <summary>確かめて始めても、その場では書かない。次の保存は確かめずに書ける。やめた分のシードは飛ばさない。</summary>
        [Test]
        public void ConfirmedNewRunWritesNothingUntilItIsSaved()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store, 42);
            Pick(flow, Texts.NewRun);
            No(flow);
            Pick(flow, Texts.NewRun);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run!.Seed, flow.SaveFailed), Is.EqualTo((FlowScreen.Play, 42, false)));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, _a)));
            Pause(flow, Texts.Save);
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((FlowScreen.Paused, 1, Encode(flow.Run))));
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
            Assert.That((flow.Screen, flow.Run, flow.Confirming), Is.EqualTo((FlowScreen.Title, default(EchoRun), ConfirmKind.None)));
            Assert.That(flow.Notice!.Contains(now == Locked ? "読めなくなりました" : "変わりました", StringComparison.Ordinal), Is.True, flow.Notice);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, content)));

            // 前の答えを流用しない：読めるセーブがあれば、改めて確かめる
            Pick(flow, Texts.NewRun);
            Assert.That(flow.Screen, Is.EqualTo(now == "B" ? FlowScreen.Confirm : FlowScreen.Play));
        }

        /// <summary>始める直前に読めなくなっていたセーブは、始めた後に読めるようになっても、別の中身でも、自動保存で失わない。</summary>
        [TestCase(Broken)]
        [TestCase("B")]
        public void SaveFoundAfterALostReadIsProtected(string later)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            store.Memory.ReadFailure = Locked;
            StartNew(flow);
            Assert.That(flow.SaveFailed, Is.True, "始めた時から保留を知らせる");
            store.Memory.ReadFailure = null;
            var content = store.Memory.Content = later == "B" ? _b : later;
            SolveStage(flow);
            Assert.That((store.WriteCalls, store.Memory.Content, flow.AutoSaveFailures), Is.EqualTo((0, content, 1)));
        }

        // ---- 自動保存・手動保存 ----

        [Test]
        public void SaveNowIsHeldWithoutOpeningAQuestion([Values(Broken, Locked, "B", "消えた")] string now)
        {
            var store = new ProbeStore(now == Broken ? Broken : _a);
            store.Memory.ReadFailure = now == Broken ? null : Locked;
            var flow = NewFlow(store);
            if (now == "消えた")
            {
                store.Memory.ReadFailure = null;
                store.Memory.Content = Broken;
                Pick(flow, Texts.Reread);
            }

            StartNew(flow);
            Wait(flow, 5);
            var content = now switch { "B" => _b, "消えた" => null, _ => store.Memory.Content };
            store.Memory.Content = content;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            flow.TakeEvents();
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((FlowScreen.Play, 0, content)));
            Assert.That((flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((true, true)));
            Assert.That(flow.SaveMessage.Contains("保留", StringComparison.Ordinal), Is.True, flow.SaveMessage);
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
            Pause(flow, Texts.Save);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, true, 0)));
            store.Memory.ReadFailure = null;
            flow.TakeEvents();
            Pick(flow, Texts.SaveAndTitle);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            Assert.That(SaveEvents(flow), Is.Empty, "まだ失敗していない");
            Assert.That(flow.ConfirmMessage.Contains("失うセーブ：第 1 問の始め", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            Assert.That(flow.ConfirmMessage.Contains("保存する探索：第 1 問の途中", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            No(flow);
            Assert.That((flow.Screen, flow.Cursor, store.Memory.Content), Is.EqualTo((FlowScreen.Paused, 2, _a)));
            Pick(flow, Texts.SaveAndTitle);
            var expected = Encode(flow.Run!);
            Yes(flow);
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((FlowScreen.Title, 1, expected)));
            Assert.That((flow.HasSave, flow.FoundSave, flow.SaveMessage), Is.EqualTo((true, false, string.Empty)));
        }

        /// <summary>上書きの確認は、確かめた相手への 1 回だけに効く。確認中の SaveNow は何もしない。クリア・結果・一時停止のどれから開いても同じ。</summary>
        [Test]
        public void OverwriteAppliesOnlyToTheSaveThatWasShown(
            [Values("A", Broken, "消えた")] string asked,
            [Values("A", "B", Broken, Broken2, "消えた", Locked)] string now,
            [Values(FlowScreen.Paused, FlowScreen.StageClear)] FlowScreen from)
        {
            string? Content(string name) => name == "A" ? _a : name == "B" ? _b : name == "消えた" ? null : name;

            var store = new ProbeStore(Broken2);
            var flow = NewFlow(store);
            StartNew(flow);
            if (from == FlowScreen.StageClear)
            {
                SolveStage(flow);
                ToClearScreen(flow);
            }

            store.Memory.Content = Content(asked);
            if (from == FlowScreen.Paused) { Pause(flow, Texts.Save); }
            else { Pick(flow, Texts.RetrySave); }
            AssertAsking(flow);
            var content = now == Locked ? Content(asked) : Content(now);
            store.Memory.Content = content;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            var (reads, message, notice) = (store.ReadCalls, flow.ConfirmMessage, flow.Notice);
            flow.TakeEvents();
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((store.ReadCalls, flow.ConfirmMessage, flow.Notice, flow.TakeEvents().Count), Is.EqualTo((reads, message, notice, 0)));
            Yes(flow);
            var same = asked == now;
            Assert.That((flow.Screen, store.WriteCalls, flow.SaveFailed), Is.EqualTo((from, same ? 1 : 0, !same)));
            Assert.That(store.Memory.Content, Is.EqualTo(same ? Encode(flow.Run!) : content));
            Assert.That(flow.Notice!.Contains(same ? "保存できました" : now == Locked ? "読めません" : "変わりました", StringComparison.Ordinal), Is.True, flow.Notice);
        }

        [Test]
        public void ConfirmationIsGoodForOneWriteOnly()
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            store.Memory.WriteFailure = "容量が足りません";
            Pause(flow, Texts.Save);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, true, 1)));
            store.Memory.WriteFailure = null;
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((1, Broken)));
        }

        /// <summary>守っているセーブは、保存できていない探索を捨てて結果から始め直しても守り続ける。</summary>
        [Test]
        public void RestartKeepsProtectingTheOtherSave()
        {
            var store = new ProbeStore(_b);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            StartNew(flow);
            store.Memory.ReadFailure = null;
            for (var i = 0; i < 3; i++)
            {
                SolveStage(flow);
                ToClearScreen(flow);
                if (i < 2) { Pick(flow, Texts.NextStage); }
            }

            Pick(flow, Texts.PlayAgain);
            Yes(flow);
            Assert.That((flow.Screen, flow.FoundSave, flow.SaveFailed), Is.EqualTo((FlowScreen.Play, true, true)));
            SolveStage(flow);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, _b)));
        }

        // ---- タイトル ----

        [Test]
        public void RereadingNeverWritesOrReportsASave()
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            Pick(flow, Texts.Reread);
            Assert.That((flow.HasSave, flow.CurrentItems[0], flow.Notice), Is.EqualTo((false, Texts.Reread, Texts.StillUnreadable)));
            store.Memory.ReadFailure = null;
            Pick(flow, Texts.Reread);
            Assert.That((flow.Screen, flow.HasSave, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true, true)));
            Assert.That((store.WriteCalls, store.DeleteCalls, SaveEvents(flow).Count), Is.EqualTo((0, 0, 0)));
            Pick(flow, Texts.Continue);
            Assert.That(flow.Run!.Seed, Is.EqualTo(7));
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
            Assert.That((flow.Screen, flow.Run, flow.HasSave), Is.EqualTo((FlowScreen.Title, default(EchoRun), false)));
            Assert.That(flow.Notice, Is.EqualTo(now == "消えた" ? Texts.NoSave : Texts.StillUnreadable));
        }

        // ---- 入力 ----

        /// <summary>同じ Tick の連打・続く Tick の連打のどちらでも、確認の答えや次の項目に当たらない。</summary>
        [Test]
        public void MashingNeverAnswersAQuestion([Values(1, 3, 9, 25)] int gap, [Values(true, false)] bool click)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Tap(flow, FlowKey.Down);
            for (var i = 0; i < 20; i++)
            {
                var time = flow.TimeOf(flow.Tick) + 0.001;
                for (var n = 0; n < 2; n++)
                {
                    if (click)
                    {
                        flow.MenuClick(time, flow.ScreenVersion, 1);
                    }
                    else
                    {
                        flow.Key(time, FlowKey.Confirm, true, 4 + n);
                        flow.Key(time, FlowKey.Confirm, false, 4 + n);
                    }
                }

                Wait(flow, gap);
            }

            Assert.That((flow.Screen, flow.Confirming, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.NewRun, 0)));
            Wait(flow);
            Click(flow, flow.ScreenVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "間を空ければ押せる");
        }

        [Test]
        public void MashingAfterARereadDoesNotStart([Values(true, false)] bool click)
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            store.Memory.ReadFailure = null;
            for (var i = 0; i < 20; i++)
            {
                if (click)
                {
                    Click(flow, flow.ScreenVersion, 0);
                    flow.StepOneTick();
                }
                else
                {
                    Tap(flow, FlowKey.Confirm);
                }

                Wait(flow, 8);
            }

            Assert.That((flow.Screen, flow.HasSave), Is.EqualTo((FlowScreen.Title, true)));
        }

        /// <summary>続きからを選んだらセーブが消えていた。同じ行に来た「最初から」を、続けて押した決定で選ばない。</summary>
        [Test]
        public void MashingAfterAFailedContinueDoesNotStartOver()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            store.Memory.Content = null;
            for (var i = 0; i < 20; i++)
            {
                Tap(flow, FlowKey.Confirm);
                Click(flow, flow.ScreenVersion, 0);
                Wait(flow, 8);
            }

            Assert.That((flow.Screen, flow.CurrentItems[0]), Is.EqualTo((FlowScreen.Title, Texts.NewRun)));
        }

        /// <summary>
        /// 全問クリア済みのセーブの「つづきから」は、結果の画面の先頭が「もう一度」になる。
        /// 続けて押した決定で、確かめずに新しい探索を始めない。
        /// </summary>
        [Test]
        public void MashingContinueOnAFinishedSaveStaysOnTheResult(
            [Values("Enter", "2 つの Enter", "クリック", "Enter とクリック")] string input,
            [Values(0, 3, 9, 25)] int gap,
            [Values("起動", "結果からタイトルへ", "読み直し", "後から見つけた")] string from)
        {
            var finished = AllCleared();
            var store = new ProbeStore(from == "後から見つけた" ? null : finished);
            store.Memory.ReadFailure = from is "読み直し" or "後から見つけた" ? Locked : null;
            var flow = NewFlow(store);
            store.Memory.ReadFailure = null;
            store.Memory.Content = finished;
            if (from is "読み直し" or "後から見つけた") { Pick(flow, Texts.Reread); }
            if (from == "結果からタイトルへ")
            {
                Pick(flow, Texts.Continue);
                Pick(flow, Texts.ToTitle);
            }

            Assert.That((flow.Screen, flow.CurrentItems[flow.Cursor]), Is.EqualTo((FlowScreen.Title, Texts.Continue)));
            if (from is "読み直し" or "後から見つけた") { Wait(flow); }
            flow.TakeEvents();
            for (var i = 0; i < 40; i++)
            {
                if (input == "クリック" || (input == "Enter とクリック" && i % 2 == 1))
                {
                    Click(flow, flow.ScreenVersion, 0);
                }
                else
                {
                    var (time, source) = (flow.TimeOf(flow.Tick) + 0.001, input == "2 つの Enter" ? 40 + (i % 2) : 40);
                    flow.Key(time, FlowKey.Confirm, true, source);
                    flow.Key(time, FlowKey.Confirm, false, source);
                }

                Wait(flow, gap + 1);
            }

            Assert.That((flow.Screen, flow.Cursor, flow.Run!.Finished), Is.EqualTo((FlowScreen.Result, 0, true)));
            Assert.That((Encode(flow.Run), store.Memory.Content, store.WriteCalls), Is.EqualTo((finished, finished, 0)));
            Assert.That(flow.TakeEvents(), Is.EqualTo(new[] { FlowEvent.MenuConfirm, FlowEvent.Loaded }));

            // カーソルは動かせる。間を空けて選んだ「もう一度」は、続きから読んだだけの記録なので、失うと確かめてから始まる
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Pick(flow, Texts.PlayAgain);
            Assert.That((flow.Confirming, store.Memory.Content), Is.EqualTo((ConfirmKind.NewRun, finished)));
            Yes(flow);
            Assert.That((flow.Screen, flow.Run.Stage, store.Memory.Content), Is.EqualTo((FlowScreen.Play, 0, finished)));
        }

        /// <summary>途中の探索の「つづきから」と、結果からの「もう一度」には、待つ時間を入れない。</summary>
        [Test]
        public void PlayAcceptsEverythingRightAfterStarting([Values(true, false)] bool restart)
        {
            var flow = NewFlow(new ProbeStore(restart ? AlmostClear(2) : Fresh(7)));
            Tap(flow, FlowKey.Confirm);
            if (restart)
            {
                // この周回で書いた記録からの「もう一度」は、確かめずに始まる
                StepIntoTheGoal(flow);
                ToClearScreen(flow);
                Pick(flow, Texts.PlayAgain);
            }

            var (z, x, yaw) = (flow.Run!.PlayerZ, flow.Run.PlayerX, flow.Run.Yaw);
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Look(time, 700);
            Hold(flow, FlowKey.Up, true);
            Press(flow, FlowKey.Ping);
            Tap(flow, FlowKey.Assist);
            Assert.That((flow.Run.Yaw, flow.PingLog.Count, flow.Assist), Is.EqualTo((yaw + 700, 1, true)));
            Assert.That((flow.Run.PlayerX, flow.Run.PlayerZ), Is.Not.EqualTo((x, z)));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        /// <summary>メニューを開いている間の自動の保存で項目が増減しても、選んでいる行は並びの中に収まり、前の並びへのクリックは当たらない。</summary>
        [Test]
        public void SaveNowOnAMenuKeepsTheCursorInTheItems([Values(0, 2)] int stage)
        {
            var store = new ProbeStore(AlmostClear(stage));
            var flow = Continue(store);
            store.Memory.WriteFailure = "disk full";
            StepIntoTheGoal(flow);
            ToClearScreen(flow);
            var screen = flow.Screen;
            var last = flow.CurrentItems.Length - 1;
            Wait(flow);
            while (flow.Cursor < last) { Tap(flow, FlowKey.Down); }
            var old = flow.ScreenVersion;
            store.Memory.WriteFailure = null;
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That((flow.CurrentItems.Length, flow.Cursor), Is.EqualTo((last, 0)));
            Click(flow, old, 0);
            Tap(flow, FlowKey.Down);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((screen, 1 % last)));
        }

        /// <summary>やり直しに成功すると項目が減る。続けて押した決定で、次の問・もう一度・タイトルへ進まない。</summary>
        [Test]
        public void MashingAfterARetryDoesNotPickAnotherItem([Values(0, 1, 2)] int row, [Values(0, 2)] int stage)
        {
            var store = new ProbeStore(AlmostClear(stage));
            var flow = Continue(store);
            store.Memory.WriteFailure = "disk full";
            StepIntoTheGoal(flow);
            ToClearScreen(flow);
            var screen = flow.Screen;
            Pick(flow, Texts.RetrySave);
            Assert.That((flow.Screen, flow.CurrentItems[flow.Cursor]), Is.EqualTo((screen, Texts.RetrySave)), "失敗したら同じ行でやり直せる");
            store.Memory.WriteFailure = null;
            Pick(flow, Texts.RetrySave);
            Assert.That((flow.SaveFailed, flow.Cursor), Is.EqualTo((false, 0)));
            for (var i = 0; i < 20; i++)
            {
                Click(flow, flow.ScreenVersion, row);
                Tap(flow, FlowKey.Confirm);
                Wait(flow, 10);
            }

            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((screen, 3)));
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

        /// <summary>確かめて始めた直後の連打では止めないが、連打していても決まった間だけ。歩き・ピン・補助表示はすぐ効く。</summary>
        [Test]
        public void GuardInPlayHoldsBackOnlyThePauseAndEnds()
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            flow.TakePings();
            Press(flow, FlowKey.Assist);
            Press(flow, FlowKey.Ping);
            var z = flow.Run!.PlayerZ + flow.Run.PlayerX;
            Hold(flow, FlowKey.Up, true);
            Hold(flow, FlowKey.Right, true);
            flow.StepOneTick();
            Assert.That((flow.Assist, flow.TakePings().Count, flow.Run.PlayerZ + flow.Run.PlayerX > z), Is.EqualTo((true, 1, true)));
            for (var i = 0; i < EchoFlow.GuardTicks - 2; i++) { Tap(flow, FlowKey.Back); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        /// <summary>決定を受け付けない間も、選ぶキーは効く。</summary>
        [Test]
        public void GuardStillLetsTheCursorMove()
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            AssertAsking(flow);
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm), "決定だけを捨てる");
        }

        /// <summary>項目が替わる前の並びを見て押したクリックは、間が空いた後に届いても当たらない。</summary>
        [Test]
        public void ClickAimedAtTheOldItemsIsDropped()
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            store.Memory.ReadFailure = null;
            Wait(flow);
            var old = flow.ScreenVersion;
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.HasSave, Is.True);
            Wait(flow);
            Click(flow, old, 0);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>フォーカスを失う前の入力と、取り戻すためのクリックは、確認の答えにしない。</summary>
        [Test]
        public void LostFocusNeverAnswers()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            Wait(flow);
            Click(flow, flow.ScreenVersion, 1);
            Hold(flow, FlowKey.Down, true);
            flow.FocusLost();
            Click(flow, flow.ScreenVersion, 1);
            flow.DropPendingClicks();
            Wait(flow);
            AssertAsking(flow);
            flow.AudioReset();
            AssertAsking(flow);
            Click(flow, flow.ScreenVersion, 1);
            flow.StepOneTick();
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Play, 0)), "その後のクリックは効く");
        }

        /// <summary>ふだんの保存・再開・次の問には、受け付けない時間を入れない。</summary>
        [Test]
        public void OrdinaryMenusHaveNoDelay()
        {
            var flow = NewFlow(new ProbeStore());
            Tap(flow, FlowKey.Confirm);
            SolveStage(flow);
            ToClearScreen(flow);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That((flow.SaveFailed, flow.Notice), Is.EqualTo((false, Texts.Saved)));
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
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
                oldDirection ? FlowScreen.Title : FlowScreen.Play));
            if (oldAnswer) { Assert.That(flow.Cursor, Is.EqualTo(oldDirection ? 0 : 1)); }
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, _a)));
            if (!oldDirection && !oldAnswer) { return; }

            Assert.That(store.ReadCalls, Is.EqualTo(reads));
            var restart = NewFlow(store);
            Pick(restart, Texts.Continue);
            Assert.That(restart.Run!.Seed, Is.EqualTo(7));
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
                SolveStage(flow);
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
            Assert.That(restart.Screen, Is.EqualTo(FlowScreen.Play));
            if (path is "failure" or "throw") { Assert.That(restart.Run!.Seed, Is.EqualTo(7)); }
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
            if (click) { flow.MenuClick(at, flow.ScreenVersion, 1); }
            else { flow.Key(at, FlowKey.Confirm, true, 2); }
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(ticks < 29 ? FlowScreen.Confirm : FlowScreen.Play));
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
                flow.MenuClick(flow.TimeOf(flow.Tick), flow.ScreenVersion, 1);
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
            flow.MenuClick(at, flow.ScreenVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(offset < 0 ? FlowScreen.Confirm : FlowScreen.Play));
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
            if (path == "click") { flow.MenuClick(old, flow.ScreenVersion, 1); }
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
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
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
            flow.MenuClick(0.001, flow.ScreenVersion, 1);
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
            var store = new ProbeStore(AlmostClear(2));
            var flow = Continue(store);
            store.Memory.WriteFailure = "失敗";
            StepIntoTheGoal(flow);
            ToClearScreen(flow);
            var progress = Encode(flow.Run!);
            var content = store.Memory.Content;
            var calls = store.WriteCalls;
            Pick(flow, restart ? Texts.PlayAgain : Texts.ToTitle);
            Assert.That(flow.Confirming, Is.EqualTo(restart ? ConfirmKind.Restart : ConfirmKind.Leave));
            Wait(flow);
            flow.Key(0.001, FlowKey.Down, true, 1);
            flow.Key(0.001, FlowKey.Confirm, true, 2);
            flow.MenuClick(0.001, flow.ScreenVersion, 1);
            Wait(flow, 60);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That(Encode(flow.Run!), Is.EqualTo(progress));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((calls, content)));
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(restart ? FlowScreen.Play : FlowScreen.Title));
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
            if (click) { flow.MenuClick(old, flow.ScreenVersion, 1); }
            else { flow.Key(old, FlowKey.Confirm, true, 2); }
            Wait(flow, 17);
            Tap(flow, FlowKey.Down);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Confirm, true, 2);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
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
            flow.Look(old, 2000);
            flow.Key(old, FlowKey.Up, true, 1);
            Wait(flow, 4);
            Wait(control, 4);
            Assert.That(Encode(flow.Run!), Is.EqualTo(Encode(control.Run!)));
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
        public void AnswerCompletionOrder([Values("same", "several", "split", "beforeEsc", "afterEsc",
            "equalDown", "equalEscFirst", "equalClickFirst", "direction", "reopen")] string path)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            Wait(flow);
            var version = flow.ScreenVersion;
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
            var key = path == "direction" ? FlowKey.Down : FlowKey.Back;
            flow.Key(esc, key, true);
            flow.Key(esc, key, false);
            if (path is "split" or "reopen") { Wait(flow); }
            if (path == "reopen") { Pick(flow, Texts.NewRun); Wait(flow); }
            if (path != "equalClickFirst") { Answer(); }
            flow.Advance(flow.TimeOf(flow.Tick + 5) + .0001);
            var screen = flow.Screen;
            Assert.That(store.WriteCalls, Is.Zero);
            Wait(flow);
            // 誤承認でも直後には書かない。最初の自動保存と再読込まで追う。
            if (screen == FlowScreen.Play) { SolveStage(flow); }
            var accepted = path is "beforeEsc" or "equalClickFirst" or "direction";
            Assert.That(store.WriteCalls, Is.EqualTo(accepted ? 1 : 0));
            Assert.That(store.DeleteCalls, Is.Zero);
            Assert.That(store.Content == _a, Is.EqualTo(!accepted));
            Assert.That(screen, Is.EqualTo(accepted ? FlowScreen.Play :
                path == "reopen" ? FlowScreen.Confirm : FlowScreen.Title));
            Assert.That(NewFlow(store).HasSave, Is.True);
        }

        [Test]
        public void AnswerPressDeadline([Values(false, true)] bool extend,
            [Values(-1, 0, 1)] int offset, [Values(false, true)] bool finishAtDeadline)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            if (extend)
            {
                Wait(flow, 16);
                flow.MenuClick(flow.TimeOf(flow.Tick), flow.ScreenVersion, 1);
                flow.StepOneTick();
            }

            Wait(flow, 28);
            var deadline = flow.TimeOf(flow.Tick + 1);
            var down = deadline + (offset * .0001);
            var up = finishAtDeadline ? Math.Max(deadline, down) : deadline + .002;
            flow.MenuClick(up, flow.ScreenVersion, 1, down);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            flow.StepOneTick();
            if (offset < 0)
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                var now = flow.TimeOf(flow.Tick);
                flow.MenuClick(now, flow.ScreenVersion, 1, now);
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void AnswerIsNotAppliedBeforeRelease()
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewRun);
            Wait(flow);
            var down = flow.TimeOf(flow.Tick);
            flow.MenuClick(flow.TimeOf(flow.Tick + 2) + .001, flow.ScreenVersion, 1, down);
            Wait(flow, 2);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void AnswerKeepsOldRelease()
        {
            var flow = NewFlow(new ProbeStore(_a));
            Wait(flow);
            var t = flow.TimeOf(flow.Tick);
            flow.Key(t, FlowKey.Down, true);
            flow.MenuClick(t + .001, flow.ScreenVersion, 1);
            flow.Key(t + .002, FlowKey.Down, false);
            Wait(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void AnswerRequiresCurrentVersion()
        {
            var flow = NewFlow(new ProbeStore(_a));
            var old = flow.ScreenVersion;
            Pick(flow, Texts.NewRun);
            Wait(flow);
            var at = flow.TimeOf(flow.Tick);
            flow.MenuClick(at, old, 1, at);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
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
            var store = new SaveText.TestSupport.ProbeStore(SaveSteps.Fresh(7));
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Wait(flow);
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
            SaveSteps.Wait(flow);
            var original = store.Memory.Content;
            var move = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(move, FlowKey.Down, true, 2, 1);
            flow.Key(move, FlowKey.Down, false, 2, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.EqualTo(1));
            var first = flow.TimeOf(flow.Tick) + 0.001;
            var answer = path == "boundary" ? flow.TimeOf(flow.Tick + 1) : path == "same" ? first : first + 0.003;
            flow.UncertainDirection(first);
            if (path == "split") { flow.StepOneTick(); }
            if (path == "focus") { flow.StepOneTick(); flow.FocusLost(); }
            if (path == "disable") { flow.ResetInput(); }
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
                flow.Key(first + 0.001, FlowKey.Up, true, 0, 3);
                flow.Key(first + 0.002, FlowKey.Down, true, 2, 3);
            }

            if (path == "both") { flow.UncertainDirection(first + 0.001); }
            flow.Key(answer, FlowKey.Confirm, true, 4, 2);
            if (path == "after") { flow.Key(answer + 0.001, FlowKey.Down, true, 2, 3); }
            if (path is not ("focus" or "disable"))
            {
                flow.UncertainDirection(path == "resolved" ? answer - 0.0005 : answer + 0.001);
            }

            flow.StepOneTick();
            if (path == "boundary") { flow.StepOneTick(); }
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, original)));
            // フォーカスを失うと選択が「やめる」へ戻るので、続く決定は取消になる。
            Assert.That(flow.Screen, Is.EqualTo(path == "focus" ? FlowScreen.Title : FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.EqualTo(path is "after" or "focus" ? 1 : 0));
        }
    }
}
