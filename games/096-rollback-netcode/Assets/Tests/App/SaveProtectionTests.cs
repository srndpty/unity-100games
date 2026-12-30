using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>元の記録の保護、読み直し、つくりなおし、案内と連打。</summary>
    public sealed class SaveProtectionTests
    {
        private const string Locked = "ロック中";
        private const string NoWrite = "書き込み不可";

        // ---- 読み直し ----

        [Test]
        public void RereadNeverWrites([Values("正常", "破損", "消失", "失敗")] string found)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake), "一時的な失敗ではつくりなおせない");
            if (found != "失敗") { store.Memory.ReadFailure = null; }
            store.Memory.Content = found switch { "破損" => SaveSteps.Broken, "消失" => null, _ => store.Content };
            var before = store.Content;
            SaveSteps.Choose(flow, SaveSteps.Reread);
            Assert.That(store.WriteCalls + store.DeleteCalls, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(before));
            Assert.That(SaveSteps.SaveEvents(flow), Is.Empty);
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(flow.Outcome, Is.EqualTo(found == "正常" ? Texts.ReadBack : null));
            Assert.That(flow.IsProtected, Is.EqualTo(found != "正常"));
            Assert.That(flow.CurrentItems.Contains(SaveSteps.Remake), Is.EqualTo(found is "破損" or "消失"));
            Assert.That(flow.CurrentItems.Contains(SaveSteps.Reread), Is.EqualTo(found == "失敗"));
        }

        [Test]
        public void MissingRecordIsCreatedWithoutAsking()
        {
            var store = new ProbeStore();
            var flow = SaveSteps.NewFlow(store);
            Assert.That(flow.CurrentItems, Is.EqualTo(Texts.TitleItems));
            Assert.That(flow.Notice, Is.Null);
            SaveSteps.Win(flow, won: false);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((0, 1)));
            Assert.That(flow.CurrentItems, Is.EqualTo(Texts.ResultItems));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(flow.Outcome, Is.Null, "ふだんの決着では知らせない");
        }

        // ---- つくりなおし ----

        [Test]
        public void RemakeAsksAndDefaultsToCancel([Values("決定", "Esc")] string leave, [Values(true, false)] bool fromTitle)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            if (!fromTitle) { SaveSteps.Win(flow, won: false); }
            var screen = flow.Screen;
            SaveSteps.Choose(flow, SaveSteps.Remake);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(SaveSteps.Cancel));
            SaveSteps.Rest(flow);
            SaveSteps.Tap(flow, leave == "Esc" ? FlowKey.Back : FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(screen));
            Assert.That(flow.CurrentItems, Has.Member(SaveSteps.Remake));
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Broken));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        /// <summary>確認の間に正常な記録が戻った：足す勝敗がなければ読むだけ、あれば合算する。</summary>
        [Test]
        public void RecordRecoveredDuringTheQuestionIsKept([Values(true, false)] bool unsaved)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            if (unsaved) { SaveSteps.Win(flow, won: false); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            store.Memory.Content = SaveSteps.Saved(7, 3);
            flow.TakeEvents();
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo(unsaved ? (7, 4) : (7, 3)));
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo(unsaved ? (7, 4) : (7, 3)));
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(7, unsaved ? 4 : 3)), "回線の設定も戻った記録のまま");
            Assert.That(SaveSteps.Link(flow), Is.EqualTo(SaveSteps.Tuned));
            Assert.That(store.WriteCalls, Is.EqualTo(unsaved ? 1 : 0), "足す分がなければ書き直さない");
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(unsaved ? new[] { FlowEvent.Saved } : Array.Empty<FlowEvent>()));
            Assert.That(flow.Outcome, Is.EqualTo(unsaved ? Texts.Saved : Texts.ReadBack));
        }

        [Test]
        public void RecordLockedDuringTheQuestionIsNotOverwritten([Values(true, false)] bool unsaved)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            if (unsaved) { SaveSteps.Win(flow, won: false); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            store.Memory.ReadFailure = Locked;
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake));
            Assert.That(flow.CurrentItems, Has.Member(unsaved ? SaveSteps.Retry : SaveSteps.Reread));
            Assert.That(SaveSteps.Has(flow.Notice, Locked), Is.True);
        }

        [Test]
        public void RemakeWithoutAnyWinStartsFromZero([Values(SaveSteps.Broken, null)] string? found)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.Memory.Content = found;
            SaveSteps.Choose(flow, SaveSteps.Reread);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((0, 0)));
            Assert.That(flow.CurrentItems, Is.EqualTo(Texts.TitleItems));
            SaveSteps.Win(flow, won: false);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((0, 1)));
        }

        [Test]
        public void FailedRemakeKeepsEverythingAndNeedsAskingAgain()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: false);
            store.Memory.WriteFailure = NoWrite;
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Has(flow.Notice, NoWrite), Is.True);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Broken), "前の確認は使い回さない");
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((0, 1)));
        }

        // ---- 値が変わらない保存 ----

        /// <summary>上限に届いた陣営の勝ちでは表示が変わらない。それでも未保存と分かり、もう片方は数え続ける。</summary>
        [Test]
        public void WinAtTheLimitIsStillUnsaved()
        {
            var store = new ProbeStore(SaveSteps.Saved(1000000, 3));
            var flow = SaveSteps.NewFlow(store);
            store.Memory.WriteFailure = NoWrite;
            SaveSteps.Win(flow, won: true);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((1000000, 3)));
            Assert.That(flow.HasUnsaved, Is.True);
            SaveSteps.Win(flow, won: false);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((1000000, 4)));
        }

        // ---- 案内 ----

        [Test]
        public void ReasonsAreShownOnceAndSurviveAReplay()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: false);
            AssertUnsavedReason(flow);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            AssertUnsavedReason(flow);
            SaveSteps.Begin(flow);
            Assert.That(flow.Notice, Is.EqualTo("未保存の成績があります。"));
            SaveSteps.Tap(flow, FlowKey.Back);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            AssertUnsavedReason(flow);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.Notice, Is.Null, "成功したら古い理由を残さない");
            Assert.That(flow.Outcome, Is.EqualTo(Texts.Saved));
            SaveSteps.Win(flow, won: false);
            Assert.That(flow.Outcome, Is.Null);
        }

        private static void AssertUnsavedReason(RallyFlow flow)
        {
            var lines = flow.Notice!.Split('\n');
            Assert.That(lines, Has.Length.EqualTo(2), flow.Notice);
            Assert.That(lines[0], Is.EqualTo("未保存の成績があります。このまま終了すると失われます。"));
            Assert.That(lines[1], Is.EqualTo("保存できませんでした：" + NoWrite));
        }

        /// <summary>失敗したら成功とは知らせず、失敗の出来事を 1 回だけ出す。</summary>
        [Test]
        public void EachFailedSaveIsReportedOnce()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: false);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
            Assert.That(flow.Outcome, Is.Null);
        }

        /// <summary>保存できた知らせは、別の画面へ移ると消える。</summary>
        [Test]
        public void SuccessMessageIsGoneAfterLeavingTheScreen()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(flow.Outcome, Is.EqualTo(Texts.Saved));
            SaveSteps.Choose(flow, "あそびかた");
            Assert.That(flow.Outcome, Is.Null);
            SaveSteps.Choose(flow, "戻る");
            Assert.That(flow.Outcome, Is.Null);
        }

        /// <summary>書けなかった理由は、その後に読めなくなったときや読み直せたときに残さない。</summary>
        [Test]
        public void OldWriteFailureIsGoneAfterReading()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Has(flow.Notice, NoWrite), Is.True, flow.Notice);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }), "書けなければ、足す分がなくても失敗");
            store.Memory.ReadFailure = Locked;
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Has(flow.Notice, NoWrite), Is.False, flow.Notice);
            Assert.That(SaveSteps.Has(flow.Notice, Locked), Is.True, flow.Notice);
        }

        /// <summary>読めないのか書けないのかが分かれ、直近の理由だけが残る。</summary>
        [Test]
        public void ReadAndWriteFailuresAreToldApart()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: false);
            Assert.That(SaveSteps.Has(flow.Notice, "成績を読み込めませんでした：" + Locked), Is.True, flow.Notice);
            Assert.That(SaveSteps.Has(flow.Notice, "保存できませんでした"), Is.False, flow.Notice);
            store.Memory.ReadFailure = null;
            store.Memory.WriteFailure = NoWrite;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Has(flow.Notice, "保存できませんでした：" + NoWrite), Is.True, flow.Notice);
            Assert.That(SaveSteps.Has(flow.Notice, Locked), Is.False, flow.Notice);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((7, 4)));
        }

        /// <summary>読めない間の数字は今回の起動ぶんと示し、長い理由は縮める。</summary>
        [Test]
        public void PartialTotalsAndLongReasonsAreLabelled()
        {
            Assert.That(Texts.RecordLine(2, 1), Is.EqualTo("通算 2勝 1敗"));
            Assert.That(Texts.RecordLine(2, 1, unsaved: true), Is.EqualTo("通算 2勝 1敗（未保存分を含む）"));
            Assert.That(Texts.RecordLine(2, 1, partial: true, unsaved: true), Is.EqualTo("今回の起動ぶん：2勝 1敗"));
            var question = Texts.RemakeQuestion(0, 1);
            Assert.That(SaveSteps.Has(question, "失われるもの：読めない記録に入っていた成績と疑似回線の設定（設定は既定に戻ります）"), Is.True);
            Assert.That(SaveSteps.Has(question, "残るもの：今回の起動ぶん：0勝 1敗"), Is.True);
            Assert.That(SaveSteps.Has(Texts.RemakeQuestion(0, 0), "残るもの：なし"), Is.True);
            var notice = Texts.SaveNotice(false, "頭" + new string('長', 500) + "\r\n末", null)!;
            Assert.That(notice.Length, Is.LessThan(140));
            Assert.That(notice.EndsWith(" 末", StringComparison.Ordinal), Is.True);
            Assert.That(notice.Contains('\n'), Is.False);
        }

        // ---- 連打・長押し・古い画面の入力 ----

        /// <summary>どの保存の操作も、続けて押した決定やクリックが次の項目に効かない。</summary>
        [Test]
        public void MashingAfterASaveActionDoesNothing(
            [Values("再試行の成功", "再試行の失敗", "読み直し", "確認を開く", "確認をやめる", "つくりなおす")] string action,
            [Values("キー", "クリック", "混在")] string how, [Values(true, false)] bool fromTitle)
        {
            if (action == "読み直し" && !fromTitle) { return; }
            var store = new ProbeStore(action switch
            {
                "再試行の成功" or "再試行の失敗" or "読み直し" => SaveSteps.Saved(7, 3),
                _ => SaveSteps.Broken,
            });
            if (action.StartsWith("再試行", StringComparison.Ordinal)) { store.Memory.WriteFailure = NoWrite; }
            if (action == "読み直し") { store.Memory.ReadFailure = Locked; }
            var flow = SaveSteps.NewFlow(store);
            if (action != "読み直し")
            {
                SaveSteps.Win(flow, won: false);
                if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            }

            if (action == "再試行の成功") { store.Memory.WriteFailure = null; }
            store.Memory.ReadFailure = null;
            if (action is "確認をやめる" or "つくりなおす") { SaveSteps.Choose(flow, SaveSteps.Remake); }
            SaveSteps.Rest(flow);
            var label = action switch
            {
                "読み直し" => SaveSteps.Reread,
                "確認を開く" => SaveSteps.Remake,
                "確認をやめる" => SaveSteps.Cancel,
                "つくりなおす" => SaveSteps.RemakeYes,
                _ => SaveSteps.Retry,
            };
            SaveSteps.MoveTo(flow, label);
            Press(flow, how, 0);
            var after = (flow.Screen, string.Join("|", flow.CurrentItems), store.WriteCalls, store.ReadCalls, store.Content);
            for (var i = 1; i < 40; i++)
            {
                for (var wait = 0; wait < i % 20; wait++) { flow.StepOneTick(); }
                Press(flow, how, i);
                Assert.That(
                    (flow.Screen, string.Join("|", flow.CurrentItems), store.WriteCalls, store.ReadCalls, store.Content),
                    Is.EqualTo(after), $"{i} 回目");
            }

            // 手を休めれば、選んだ項目が動く
            SaveSteps.Rest(flow);
            var cursor = flow.CurrentItems[flow.Cursor];
            SaveSteps.Tap(flow, FlowKey.Confirm);
            var acted = (flow.Screen, string.Join("|", flow.CurrentItems), store.WriteCalls, store.ReadCalls, store.Content);
            Assert.That(acted, Is.Not.EqualTo(after), cursor);
        }

        /// <summary>
        /// 描いた時の版だけの確認。連打を捨てる時間が過ぎてから届いても、古い項目のクリックは効かない。今の項目なら効く。
        /// </summary>
        [Test]
        public void ClickOnAnOldMenuIsIgnoredEvenAfterTheGuard(
            [Values("再試行", "確認を開く", "確認をやめる", "つくりなおす")] string action, [Values(true, false)] bool fromTitle)
        {
            var store = new ProbeStore(action == "再試行" ? SaveSteps.Saved(7, 3) : SaveSteps.Broken);
            if (action == "再試行") { store.Memory.WriteFailure = NoWrite; }
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: false);
            if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            store.Memory.WriteFailure = null;
            if (action is "確認をやめる" or "つくりなおす") { SaveSteps.Choose(flow, SaveSteps.Remake); }
            var old = flow.MenuVersion;
            SaveSteps.Choose(flow, action switch
            {
                "再試行" => SaveSteps.Retry,
                "確認を開く" => SaveSteps.Remake,
                "確認をやめる" => SaveSteps.Cancel,
                _ => SaveSteps.RemakeYes,
            });
            SaveSteps.Rest(flow);
            var before = (flow.Screen, flow.Cursor, flow.MenuVersion, store.ReadCalls, store.WriteCalls);
            for (var index = 0; index < 5; index++)
            {
                flow.MenuClick(SaveSteps.Now(flow), old, index);
                flow.StepOneTick();
                Assert.That((flow.Screen, flow.Cursor, flow.MenuVersion, store.ReadCalls, store.WriteCalls), Is.EqualTo(before), $"{index} 番目");
            }

            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 0);
            flow.StepOneTick();
            Assert.That(flow.MenuVersion, Is.GreaterThan(before.MenuVersion), "古いクリックで、今の項目を待たせない");
        }

        private static void Press(RallyFlow flow, string how, int turn)
        {
            if (how == "クリック" || (how == "混在" && turn % 2 == 1))
            {
                // 同じ Tick の 2 回と、別の項目へのずれも混ぜる
                flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, turn == 0 ? flow.Cursor : turn % flow.CurrentItems.Length);
                flow.MenuClick(SaveSteps.Now(flow) + 0.001, flow.MenuVersion, 0);
                flow.StepOneTick();
                return;
            }

            var time = SaveSteps.Now(flow);
            for (var i = 0; i < 2; i++)
            {
                flow.Key(time + (i * 0.002), FlowKey.Confirm, true, 1);
                flow.Key(time + (i * 0.002) + 0.001, FlowKey.Confirm, false, 1);
            }

            flow.StepOneTick();
        }

        /// <summary>決着の直後の「もう一度」、遊びの中の入力、カーソルは待たせない。</summary>
        [Test]
        public void OtherInputIsNotDelayed()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: true);
            SaveSteps.Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "決着の直後の「再戦」は待たせない");
            SaveSteps.Tap(flow, FlowKey.Back);
            SaveSteps.Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "一時停止の出入りも待たせない");
            SaveSteps.Tap(flow, FlowKey.Back);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            var cursor = flow.Cursor;
            SaveSteps.Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.Not.EqualTo(cursor), "カーソルは待たせない");
        }

        /// <summary>長押しは 1 回だけ。離して押し直すと次が効く。</summary>
        [Test]
        public void HoldingConfirmActsOnce()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: false);
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            var writes = store.WriteCalls;
            flow.Key(SaveSteps.Now(flow), FlowKey.Confirm, true, 1);
            for (var i = 0; i < 200; i++)
            {
                flow.StepOneTick();
                flow.Key(SaveSteps.Now(flow), FlowKey.Confirm, true, 1);
            }

            Assert.That(store.WriteCalls, Is.EqualTo(writes + 1));
            flow.Key(SaveSteps.Now(flow), FlowKey.Confirm, false, 1);
            flow.StepOneTick();
            SaveSteps.Tap(flow, FlowKey.Confirm);
            Assert.That(store.WriteCalls, Is.EqualTo(writes + 2));
        }

        /// <summary>フォーカスを失うと待っていた入力は消え、戻って押し直せば効く。確認の画面はそのまま残る。</summary>
        [Test]
        public void FocusLossDropsPendingSaveInput()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: false);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.RemakeYes);
            flow.Key(SaveSteps.Now(flow), FlowKey.Confirm, true, 1);
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
            flow.FocusLost();
            SaveSteps.Rest(flow);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)), "選択は「やめる」へ戻る");
            Assert.That(store.WriteCalls, Is.Zero);
            SaveSteps.Tap(flow, FlowKey.Down);
            SaveSteps.Tap(flow, FlowKey.Confirm);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((0, 1)));
        }

        [Test]
        public void DelayedRemakeCannotReplaceRecord([Values(true, false)] bool oldDirection,
            [Values(true, false)] bool oldDecision, [Values(true, false)] bool split)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            var old = SaveSteps.Now(flow);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            void Send(FlowKey key, bool delayed)
            {
                var time = delayed ? old : SaveSteps.Now(flow);
                flow.Key(time, key, true);
                flow.Key(time, key, false);
            }

            Send(FlowKey.Down, oldDirection);
            if (split) { flow.StepOneTick(); }
            Send(FlowKey.Confirm, oldDecision);
            flow.StepOneTick();
            var remake = !oldDirection && !oldDecision;
            Assert.That(store.WriteCalls, Is.EqualTo(remake ? 1 : 0));
            Assert.That(flow.Screen, Is.EqualTo(oldDecision ? FlowScreen.RemakeConfirm : FlowScreen.Title));
            if (oldDecision) { Assert.That(flow.Cursor, Is.EqualTo(oldDirection ? 0 : 1)); }
            if (!remake) { Assert.That(store.Memory.Content, Is.EqualTo(SaveSteps.Broken)); }
            Assert.That(SaveSteps.NewFlow(store).IsProtected, Is.EqualTo(!remake));
        }

        [Test]
        public void QuestionUsesTheOpeningTickEnd([Values(0, 300)] int origin,
            [Values(30, 60, 120)] int fps, [Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            flow.Start(origin);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var opened = flow.TimeOf(flow.Tick);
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
        public void RemakeGuardCountsOpeningTick([Values(28, 29, 30)] int wait)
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
        public void SkippedPressCannotRepeatAfterAnotherSourceReleases()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var now = flow.TimeOf(flow.Tick);
            flow.Key(now + 1, FlowKey.Down, true, 3);
            flow.Advance(now + 10);
            SaveSteps.Tap(flow, FlowKey.Down);
            for (var i = 0; i < 14; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(1));
            flow.Key(now, FlowKey.Down, false, 3);
            flow.StepOneTick();
            flow.Key(SaveSteps.Now(flow), FlowKey.Down, true, 3);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.Zero);
        }

        [Test]
        public void RegisteredBeforeOpeningCannotSelectEvenAtTheBoundary()
        {
            var flow = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Broken));
            SaveSteps.Rest(flow);
            var end = flow.TimeOf(flow.Tick + 1);
            flow.MenuClick(flow.TimeOf(flow.Tick), flow.MenuVersion, Array.IndexOf(flow.CurrentItems, SaveSteps.Remake));
            flow.Key(end, FlowKey.Down, true, 4);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.Zero);

            // 無効な長押しは別のキーを離してもリピートを引き継がない。
            flow.Key(end, FlowKey.Down, true, 5);
            flow.Key(end, FlowKey.Down, false, 5);
            flow.StepOneTick();
            for (var i = 0; i < 14; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(1));
            flow.Key(end - 0.001, FlowKey.Down, false, 4);
            flow.StepOneTick();
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 4);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.Zero);
        }

        [Test]
        public void RestartClockWhileConfirming()
        {
            var flow = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Broken));
            flow.Start(300);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            flow.Start(1);
            flow.Key(0.99, FlowKey.Down, true, 2);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.Zero);
            flow.Key(1, FlowKey.Down, true, 3);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void ClockChangeDropsPendingAnswers([Values(1, 300)] int origin,
            [Values("key", "early", "click", "held")] string path)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            flow.Start(301 - origin);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var question = flow.CurrentItems;
            if (path == "held")
            {
                flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 2);
                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }
            else if (path == "click")
            {
                flow.MenuClick(origin + 1.1, flow.MenuVersion, 1);
            }
            else
            {
                flow.Key(origin + (path == "early" ? 0.1 : 1.1), FlowKey.Down, true, 2);
                flow.Key(origin + (path == "early" ? 0.1 : 1.1), FlowKey.Confirm, true, 3);
            }

            flow.Start(origin);
            Assert.That(flow.CurrentItems, Is.EqualTo(question));
            for (var i = 0; i < (path == "held" ? 15 : 72); i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(flow.Cursor, Is.EqualTo(path == "held" ? 1 : 0));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.Memory.Content, Is.EqualTo(SaveSteps.Broken));
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 2);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(path == "held" ? 0 : 1));
        }

        [Test]
        public void AnswerDelivery([Values] bool click, [Values] bool late, [Values(1, 40)] int delay)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var opened = flow.Tick;
            var at = flow.TimeOf(opened + delay) + 0.001;
            flow.Key(flow.TimeOf(opened), FlowKey.Down, true);
            flow.Key(flow.TimeOf(opened), FlowKey.Down, false);
            if (late) { SaveSteps.Rest(flow); }
            SendAnswer(flow, click, at);
            for (var i = 0; i < 42; i++) { flow.StepOneTick(); }
            CheckAnswer(flow, store, delay == 40);
            if (delay == 1)
            {
                SendAnswer(flow, click, SaveSteps.Now(flow));
                flow.StepOneTick();
                CheckAnswer(flow, store, true);
            }
        }

        [Test]
        public void AnswerDeadline([Values("open", "extend", "skip", "restart", "focus", "again")] string path,
            [Values] bool click, [Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            flow.Start(300);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            if (path == "again")
            {
                SaveSteps.Rest(flow);
                SaveSteps.Tap(flow, FlowKey.Back);
                SaveSteps.Choose(flow, SaveSteps.Remake);
            }

            var remaining = RallyFlow.GuardTicks - 1;
            if (path == "restart") { flow.Start(1); }
            if (path == "focus") { flow.FocusLost(); }
            if (path == "extend")
            {
                for (var i = 0; i < 15; i++) { flow.StepOneTick(); }
                SendAnswer(flow, click, SaveSteps.Now(flow));
                flow.StepOneTick();
            }

            if (path == "skip")
            {
                var before = flow.Tick;
                flow.Advance(SaveSteps.Now(flow) + 10);
                remaining -= (int)(flow.Tick - before);
                Assert.That(remaining, Is.Positive);
            }

            SaveSteps.Tap(flow, FlowKey.Down);
            for (var i = 1; i < remaining; i++) { flow.StepOneTick(); }
            var at = flow.TimeOf(flow.Tick) + (offset * 0.0001);
            SaveSteps.Rest(flow);
            SendAnswer(flow, click, at);
            flow.StepOneTick();
            CheckAnswer(flow, store, offset >= 0);
        }

        private static void SendAnswer(RallyFlow flow, bool click, double at)
        {
            if (click) { flow.MenuClick(at, flow.MenuVersion, 1); }
            else
            {
                flow.Key(at, FlowKey.Confirm, true);
                flow.Key(at, FlowKey.Confirm, false);
            }
        }

        private static void CheckAnswer(RallyFlow flow, ProbeStore store, bool approved)
        {
            Assert.That(store.WriteCalls, Is.EqualTo(approved ? 1 : 0));
            Assert.That(store.DeleteCalls, Is.Zero);
            Assert.That((flow.Wins, flow.Losses, flow.HasUnsaved), Is.EqualTo((0, 0, false)));
            if (approved)
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
                Assert.That(SaveSteps.Stored(store.Memory.Content), Is.EqualTo((0, 0)));
            }
            else
            {
                Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 1)));
                Assert.That(store.Memory.Content, Is.EqualTo(SaveSteps.Broken));
            }
        }

        [Test]
        public void AnswerReleaseAndFirstNewPress()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var opened = flow.Tick;
            SaveSteps.Tap(flow, FlowKey.Down);
            var old = SaveSteps.Now(flow);
            var ready = flow.TimeOf(opened + RallyFlow.GuardTicks - 1);
            SaveSteps.Rest(flow);
            SendAnswer(flow, false, old);
            flow.StepOneTick();
            CheckAnswer(flow, store, false);
            SendAnswer(flow, false, ready);
            flow.StepOneTick();
            CheckAnswer(flow, store, true);
        }

        [Test]
        public void AnswerAfterChangingExpiredClock()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            flow.Start(300);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            flow.Start(1);
            flow.MenuClick(1, flow.MenuVersion, 1);
            flow.StepOneTick();
            CheckAnswer(flow, store, true);
        }

        [Test]
        public void AnswerDoesNotLosePendingWin()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            Assert.That(SaveSteps.Win(flow, true), Is.Null);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            var old = SaveSteps.Now(flow);
            SaveSteps.Rest(flow);
            SendAnswer(flow, true, old);
            flow.StepOneTick();
            Assert.That((flow.InConfirm, flow.HasUnsaved, flow.Wins, flow.Losses), Is.EqualTo((true, true, 1, 0)));
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((0, 0)));
            Assert.That(store.Memory.Content, Is.EqualTo(SaveSteps.Broken));
            SendAnswer(flow, true, SaveSteps.Now(flow));
            flow.StepOneTick();
            Assert.That(SaveSteps.Stored(store.Memory.Content), Is.EqualTo((1, 0)));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(flow.HasUnsaved, Is.False);
        }

        [Test]
        public void AnswerClickKeepsCompletionOrder()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            var at = SaveSteps.Now(flow);
            flow.MenuClick(at + 0.002, flow.MenuVersion, 1, at);
            flow.Key(at + 0.001, FlowKey.Back, true);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.Memory.Content, Is.EqualTo(SaveSteps.Broken));
        }

        [TestCase("stale")]
        [TestCase("skip")]
        public void DeviceCannotReviveAnotherHold(string path)
        {
            var flow = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Broken));
            if (path == "stale")
            {
                flow.Key(SaveSteps.Now(flow), FlowKey.Down, true, 2, 8);
                flow.StepOneTick();
            }

            SaveSteps.Choose(flow, SaveSteps.Remake);
            if (path == "skip")
            {
                var now = SaveSteps.Now(flow);
                flow.Key(now + 1, FlowKey.Down, true, 2, 8);
                flow.Advance(now + 10);
            }

            flow.Key(SaveSteps.Now(flow), FlowKey.Down, true, 2, 9);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
            flow.Key(SaveSteps.Now(flow), FlowKey.Down, false, 2, 9);
            for (var i = 0; i < 15; i++) { flow.StepOneTick(); }
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [TestCase("broken")]
        [TestCase("missing")]
        [TestCase("restore")]
        public void DeviceCancelProtectsPendingWin(string path)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            Assert.That(SaveSteps.Win(flow, true), Is.Null);
            SaveSteps.Rest(flow);
            flow.Key(SaveSteps.Now(flow), FlowKey.Back, true, 6, 1);
            flow.StepOneTick();
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            var good = SaveSteps.Saved(7, 3, SaveSteps.Tuned);
            if (path == "missing") { store.Memory.Content = null; }
            if (path == "restore") { store.Memory.Content = good; }
            var original = store.Memory.Content;
            var now = SaveSteps.Now(flow);
            flow.Key(now, FlowKey.Back, true, 6, 2);
            flow.MenuClick(now, flow.MenuVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((0, 0)));
            Assert.That(store.Memory.Content, Is.EqualTo(original));

            store.Memory.Content = good;
            SaveSteps.Rest(flow);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            var again = SaveSteps.NewFlow(store);
            Assert.That(SaveSteps.Shown(again), Is.EqualTo((8, 3)));
            Assert.That(SaveSteps.Link(again), Is.EqualTo(SaveSteps.Tuned));
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0)));
            Assert.That(flow.HasUnsaved, Is.False);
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
            var store = new SaveText.TestSupport.ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            var original = store.Memory.Content;
            var move = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(move, FlowKey.Down, true, 2, 1);
            flow.Key(move, FlowKey.Down, false, 2, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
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
            // フォーカスを失うと選択が「やめる」へ戻るので、続く決定は取消になり、つくりなおす項目へ戻る。
            Assert.That(flow.Screen, Is.EqualTo(path == "focus" ? FlowScreen.Title : FlowScreen.RemakeConfirm));
            Assert.That(flow.CurrentItems[flow.Cursor], Is.EqualTo(path == "focus" ? SaveSteps.Remake : path == "after" ? SaveSteps.RemakeYes : SaveSteps.Cancel));
        }
    }
}
