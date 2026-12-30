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
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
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
            SaveSteps.Clear(flow, 5000);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, 1)));
            Assert.That(flow.CurrentItems, Is.EqualTo(Texts.ResultItems));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(flow.Outcome, Is.Null, "ふだんのクリアでは知らせない");
        }

        // ---- つくりなおし ----

        [Test]
        public void RemakeAsksAndDefaultsToCancel([Values("決定", "Esc")] string leave, [Values(true, false)] bool fromTitle)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            if (!fromTitle) { SaveSteps.Clear(flow, 5000); }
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

        /// <summary>確認の間に正常な記録が戻った：足すクリアがなければ読むだけ、あれば合算する。</summary>
        [Test]
        public void RecordRecoveredDuringTheQuestionIsKept([Values(true, false)] bool unsaved)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            if (unsaved) { SaveSteps.Clear(flow, 5000); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            store.Memory.Content = SaveSteps.Saved(3000, 7);
            flow.TakeEvents();
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((3000L, unsaved ? 8 : 7)));
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3000L, unsaved ? 8 : 7)));
            Assert.That(store.WriteCalls, Is.EqualTo(unsaved ? 1 : 0), "足す分がなければ書き直さない");
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(unsaved ? new[] { FlowEvent.Saved } : Array.Empty<FlowEvent>()));
            Assert.That(flow.Outcome, Is.EqualTo(unsaved ? Texts.Saved : Texts.ReadBack));
        }

        [Test]
        public void RecordLockedDuringTheQuestionIsNotOverwritten([Values(true, false)] bool unsaved)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            if (unsaved) { SaveSteps.Clear(flow, 5000); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            store.Memory.ReadFailure = Locked;
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(flow.CurrentItems, Has.No.Member(SaveSteps.Remake));
            Assert.That(flow.CurrentItems, Has.Member(unsaved ? SaveSteps.Retry : SaveSteps.Reread));
            Assert.That(SaveSteps.Says(flow, Locked), Is.True);
        }

        [Test]
        public void RemakeWithoutAnyClearStartsFromZero([Values(SaveSteps.Broken, null)] string? found)
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.Memory.Content = found;
            SaveSteps.Choose(flow, SaveSteps.Reread);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((0L, 0)));
            Assert.That(flow.CurrentItems, Is.EqualTo(Texts.TitleItems));
            SaveSteps.Clear(flow, 5000);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, 1)));
        }

        [Test]
        public void FailedRemakeKeepsEverythingAndNeedsAskingAgain()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            store.Memory.WriteFailure = NoWrite;
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Says(flow, NoWrite), Is.True);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Broken), "前の確認は使い回さない");
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, 1)));
        }

        // ---- 値が変わらない保存 ----

        /// <summary>上限に届いた回数・同じタイムでは表示が変わらない。それでも未保存と分かり、1 回だけ書く。</summary>
        [Test]
        public void UnchangedTotalsAreStillUnsaved()
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 1000000));
            var flow = SaveSteps.NewFlow(store);
            store.Memory.WriteFailure = NoWrite;
            SaveSteps.Clear(flow, 3000);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3000L, 1000000)));
            Assert.That(flow.HasUnsaved, Is.True);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((3000L, 1000000)));
        }

        [Test]
        public void NewBestIsSavedEvenWhenClearsAreAtTheLimit()
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 1000000));
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 2000);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((2000L, 1000000)));
        }

        /// <summary>1 プレイで 1 回。タイトルへ戻って遊び直したクリアは新しく数える。</summary>
        [Test]
        public void EachRunCountsOnce()
        {
            var store = new ProbeStore();
            var flow = SaveSteps.NewFlow(store);
            for (var run = 1; run <= 3; run++)
            {
                SaveSteps.Clear(flow, 5000);
                for (var i = 0; i < 3; i++) { flow.ObserveSection(2, 900 + i); }
                Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, run)));
                Assert.That(store.WriteCalls, Is.EqualTo(run));
                SaveSteps.Choose(flow, SaveSteps.ToTitle);
            }
        }

        // ---- 案内 ----

        [Test]
        public void ReasonsAreShownOnceAndSurviveAReplay()
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            AssertUnsavedReason(flow);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            AssertUnsavedReason(flow);
            SaveSteps.Begin(flow);
            Assert.That(flow.Notice, Is.EqualTo("未保存のクリアがあります。"));
            SaveSteps.Tap(flow, FlowKey.Back);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            AssertUnsavedReason(flow);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(flow.Notice, Is.Null, "成功したら古い理由を残さない");
            Assert.That(flow.Outcome, Is.EqualTo(Texts.Saved));
            SaveSteps.Clear(flow, 5000);
            Assert.That(flow.Outcome, Is.Null);
        }

        private static void AssertUnsavedReason(GripFlow flow)
        {
            var lines = flow.Notice!.Split('\n');
            Assert.That(lines, Has.Length.EqualTo(2), flow.Notice);
            Assert.That(lines[0], Is.EqualTo("未保存のクリアとタイムがあります。このまま終了すると失われます。"));
            Assert.That(lines[1], Is.EqualTo("保存できませんでした：" + NoWrite));
        }

        /// <summary>失敗したら成功とは知らせず、失敗の出来事を 1 回だけ出す。</summary>
        [Test]
        public void EachFailedSaveIsReportedOnce()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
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
            Assert.That(SaveSteps.Says(flow, NoWrite), Is.True, flow.Notice);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }), "書けなければ、足す分がなくても失敗");
            store.Memory.ReadFailure = Locked;
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Says(flow, NoWrite), Is.False, flow.Notice);
            Assert.That(SaveSteps.Says(flow, Locked), Is.True, flow.Notice);
        }

        /// <summary>読めないのか書けないのかが分かれ、直近の理由だけが残る。</summary>
        [Test]
        public void ReadAndWriteFailuresAreToldApart()
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            Assert.That(SaveSteps.Says(flow, "記録を読み込めませんでした：" + Locked), Is.True, flow.Notice);
            Assert.That(SaveSteps.Says(flow, "保存できませんでした"), Is.False, flow.Notice);
            store.Memory.ReadFailure = null;
            store.Memory.WriteFailure = NoWrite;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Says(flow, "保存できませんでした：" + NoWrite), Is.True, flow.Notice);
            Assert.That(SaveSteps.Says(flow, Locked), Is.False, flow.Notice);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3000L, 8)));
        }

        /// <summary>結果の画面で、保存できた累計・未保存分を含む累計・今回の起動ぶんだけを見分けられる。</summary>
        [TestCase(false, false, "ベスト 60.0秒／通算2回")]
        [TestCase(false, true, "ベスト 60.0秒／通算2回（未保存分を含む）")]
        [TestCase(true, false, "今回の起動ぶん：ベスト 60.0秒／クリア2回")]
        [TestCase(true, true, "今回の起動ぶん：ベスト 60.0秒／クリア2回")]
        public void ResultTellsUnsavedTotalsApart(bool partial, bool unsaved, string record) =>
            Assert.That(
                Texts.ResultLines(3900, 3600, 2, partial, unsaved),
                Is.EqualTo(new[] { "クリア！", "タイム 65.0秒", record }));

        /// <summary>読めない間の数字は今回の起動ぶんと示し、長い理由は縮める。</summary>
        [Test]
        public void PartialTotalsAndLongReasonsAreLabelled()
        {
            Assert.That(Texts.RecordLine(3600, 2, true), Is.EqualTo("今回の起動ぶん：ベスト 60.0秒／クリア2回"));
            Assert.That(Texts.RecordLine(3600, 2, false), Is.EqualTo("ベスト 60.0秒／通算2回"));
            Assert.That(Texts.RecordLine(0, 0, false), Is.EqualTo("通算0回"));
            var question = Texts.RemakeQuestion(3600, 2);
            Assert.That(question.Contains("残るもの：今回の起動ぶん：ベスト 60.0秒／クリア2回", StringComparison.Ordinal), Is.True);
            Assert.That(Texts.RemakeQuestion(0, 0).Contains("残るもの：なし", StringComparison.Ordinal), Is.True);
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
                "再試行の成功" or "再試行の失敗" or "読み直し" => SaveSteps.Saved(3000, 7),
                _ => SaveSteps.Broken,
            });
            if (action.StartsWith("再試行", StringComparison.Ordinal)) { store.Memory.WriteFailure = NoWrite; }
            if (action == "読み直し") { store.Memory.ReadFailure = Locked; }
            var flow = SaveSteps.NewFlow(store);
            if (action != "読み直し")
            {
                SaveSteps.Clear(flow, 5000);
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
        /// 描いた時の版だけの確認。連打を捨てる時間が過ぎてから届いても、古い項目のクリックは効かない。今の項目なら効く（レビュー P3-2）。
        /// </summary>
        [Test]
        public void ClickOnAnOldMenuIsIgnoredEvenAfterTheGuard(
            [Values("再試行", "確認を開く", "確認をやめる", "つくりなおす")] string action, [Values(true, false)] bool fromTitle)
        {
            var store = new ProbeStore(action == "再試行" ? SaveSteps.Saved(3000, 7) : SaveSteps.Broken);
            if (action == "再試行") { store.Memory.WriteFailure = NoWrite; }
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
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

        private static void Press(GripFlow flow, string how, int turn)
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

        /// <summary>長押しは 1 回だけ。離して押し直すと次が効く。</summary>
        [Test]
        public void HoldingConfirmActsOnce()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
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
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.RemakeYes);
            flow.Key(SaveSteps.Now(flow), FlowKey.Confirm, true, 1);
            flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
            flow.FocusLost(SaveSteps.Now(flow));
            SaveSteps.Rest(flow);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.RemakeConfirm, 0)), "選択は「やめる」へ戻る");
            Assert.That(store.WriteCalls, Is.Zero);
            SaveSteps.Tap(flow, FlowKey.Down);
            SaveSteps.Tap(flow, FlowKey.Confirm);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, 1)));
        }
    }
}
