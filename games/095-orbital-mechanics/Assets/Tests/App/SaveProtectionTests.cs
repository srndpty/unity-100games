using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>既存のセーブと、保存していない進行の保護（F02・F18）。</summary>
    public sealed class SaveProtectionTests
    {
        private static readonly string _a = Cleared(2);
        private static readonly string _b = Cleared(1, flying: true);

        // ---- 重点シナリオ ----

        /// <summary>A：読めなかったセーブが復旧しても、新しい進行の達成で上書きしない。確かめた後にだけ書く。</summary>
        [Test]
        public void ScenarioA_RecoveredSaveIsNotOverwrittenByAutosave()
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            Assert.That(flow.Notice!.Contains(Locked.TrimEnd('。'), StringComparison.Ordinal), Is.True);
            StartNew(flow);
            Achieve(flow);
            Assert.That((flow.UnsavedRecords, flow.SaveFailed, flow.FoundSave), Is.EqualTo((1, true, false)));
            Assert.That(flow.Notice!.Contains("保留", StringComparison.Ordinal), Is.True);
            Next(flow);

            store.Memory.ReadFailure = null;
            Achieve(flow);
            Assert.That((flow.UnsavedRecords, flow.SaveFailed, flow.FoundSave), Is.EqualTo((2, true, true)));
            Next(flow);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, _a)));

            // 今の進行は、同じ操作を普通に保存できたときと同じ
            var normal = NewFlow(new MemorySaveStore());
            StartNew(normal);
            AchieveAndNext(normal);
            AchieveAndNext(normal);
            AssertSameWorld(flow, normal);

            Pause(flow, PauseSave);
            No(flow);
            Assert.That((flow.Screen, flow.Cursor), Is.EqualTo((FlowScreen.Paused, PauseSave)));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, _a)));
            AssertSameWorld(flow, normal);

            Pause(flow, PauseSave);
            Yes(flow);
            Assert.That((store.WriteCalls, flow.UnsavedRecords, flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((1, 0, false, false)));
            AssertSameWorld(Restart(store), normal);
        }

        /// <summary>B：書けない間も進み、達成も機体も最新のものがまとめて残る。</summary>
        [Test]
        public void ScenarioB_ProgressMadeWhileWritesFailIsAllSaved()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            StartNew(flow);
            store.Memory.WriteFailure = "容量が足りません";
            AchieveAndNext(flow);
            AchieveAndNext(flow);
            Assert.That((store.WriteCalls, flow.UnsavedRecords), Is.EqualTo((2, 2)));
            Launch(flow);
            for (var i = 0; i < 20; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(store.WriteCalls, Is.EqualTo(2), "失敗しても Tick ごとに書き直さない");
            for (var i = 0; i < 3; i++)
            {
                Pause(flow, PauseSave);
                Assert.That((flow.Screen, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((FlowScreen.Paused, true, 2)));
            }

            store.Memory.WriteFailure = null;
            Pause(flow, PauseSave);
            var saved = store.Memory.Content;
            Assert.That((flow.SaveFailed, flow.UnsavedRecords, flow.Notice), Is.EqualTo((false, 0, "保存しました。")));
            var resumed = Restart(store);
            Resume(flow);
            AssertSameWorld(resumed, flow);
            Pause(flow, PauseSave);
            saved = store.Memory.Content;
            Pause(flow, PauseSave);
            Assert.That(store.Memory.Content, Is.EqualTo(saved), "同じ進行をもう一度保存しても変わらない");
            Assert.That((flow.RecordAt(0) != null, flow.RecordAt(1) != null, flow.RecordAt(2) == null), Is.EqualTo((true, true, true)));
        }

        /// <summary>C：新しい進行を捨てても、既存のセーブはそのまま続けられる。</summary>
        [Test]
        public void ScenarioC_DiscardingTheNewProgressKeepsTheOldSave()
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            store.Memory.ReadFailure = null;
            var mine = flow.RecordAt(0)!;
            Pause(flow, PauseTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
            Assert.That(flow.ConfirmMessage.Contains("未保存の達成：1 件", StringComparison.Ordinal), Is.True);
            No(flow);
            Assert.That((flow.Screen, flow.UnsavedRecords), Is.EqualTo((FlowScreen.Paused, 1)));
            Assert.That(flow.RecordAt(0)!.SameState(mine), Is.True);

            Pause(flow, PauseTitle);
            Yes(flow);
            Assert.That((flow.Screen, flow.HasSave, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true, true)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, _a)));
            Pick(flow, Texts.Continue);
            AssertSameWorld(flow, Restart(new MemorySaveStore { Content = _a }));
            Assert.That(flow.FoundSave, Is.False, "続きから始めたら自分のセーブ");
            Pause(flow, PauseSave);
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, 1)), "確かめずに保存できる");
        }

        // ---- 起動と復旧 ----

        [Test]
        public void TitleShowsWhatWasFound()
        {
            void Check(string? content, string? failure, ExistingSave existing, string first, bool notice)
            {
                var store = new ProbeStore(content);
                store.Memory.ReadFailure = failure;
                var flow = NewFlow(store);
                Assert.That((flow.Existing, flow.CurrentItems[0]), Is.EqualTo((existing, first)));
                Assert.That(string.IsNullOrEmpty(flow.Notice), Is.EqualTo(!notice), flow.Notice);
                Assert.That(flow.TakeEvents(), Is.Empty, "読んだだけでは何も知らせない");
                Assert.That((store.ReadCalls, store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 0, 0)));
            }

            Check(null, null, ExistingSave.Missing, Texts.NewGame, false);
            Check(_a, null, ExistingSave.Valid, Texts.Continue, false);
            Check(_a, Locked, ExistingSave.Unreadable, Texts.Reread, true);
            Check(Broken, null, ExistingSave.Rejected, Texts.Reread, true);
        }

        [Test]
        public void RereadOnTheTitleRecoversWithoutRestarting()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            Pick(flow, Texts.Reread);
            Assert.That((flow.Screen, flow.Existing), Is.EqualTo((FlowScreen.Title, ExistingSave.Unreadable)));
            store.ReadFailure = null;
            Pick(flow, Texts.Reread);
            Assert.That((flow.Screen, flow.HasSave, flow.FoundSave), Is.EqualTo((FlowScreen.Title, true, true)));
            Assert.That(flow.Notice!.Contains("見つかりました", StringComparison.Ordinal), Is.True);
            Assert.That(flow.Notice.Contains(Locked, StringComparison.Ordinal), Is.False, "前の失敗の理由を残さない");
            Pick(flow, Texts.Continue);
            AssertSameWorld(flow, Restart(new MemorySaveStore { Content = _a }));
        }

        [Test]
        public void VanishedSaveIsNotTreatedAsMissing()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            store.ReadFailure = null;
            store.Content = null;
            Pick(flow, Texts.Reread);
            Assert.That(flow.Existing, Is.EqualTo(ExistingSave.Vanished));
            StartNew(flow);
            AchieveAndNext(flow);
            Assert.That((store.Content, flow.UnsavedRecords), Is.EqualTo((default(string), 1)));
            Pause(flow, PauseSave);
            Yes(flow);
            AssertSameWorld(Restart(store), flow);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SaveThatAppearsAfterTheStartIsProtected(bool broken)
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            StartNew(flow);
            Assert.That(flow.Notice, Is.Null, "無いだけなら知らせない");
            store.Content = broken ? Broken : _a;
            AchieveAndNext(flow);
            Assert.That((store.Writes, flow.UnsavedRecords, flow.FoundSave), Is.EqualTo((0, 1, !broken)));
            Pause(flow, PauseSave);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm));
        }

        /// <summary>起動から読めていたセーブは、「最初から」で確かめた後、最初の達成で置き換わる。</summary>
        [Test]
        public void KnownSaveIsReplacedByTheNewGameOnceConfirmed()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            StartOver(flow);
            Assert.That((flow.Notice, store.WriteCalls), Is.EqualTo((default(string), 0)));
            Achieve(flow);
            Assert.That((store.ReadCalls, store.WriteCalls, flow.SaveFailed), Is.EqualTo((4, 1, false)), "起動・確認を開く・決める・書く直前に読む");
            Next(flow);
            AssertSameWorld(Restart(store), flow);
        }

        // ---- 自動保存 ----

        [TestCase(Locked)]
        [TestCase(Broken)]
        [TestCase("書けない")]
        public void HeldAutosaveDoesNotRepeatOrInterrupt(string cause)
        {
            var store = new ProbeStore(cause == Broken ? Broken : cause == Locked ? _a : null);
            store.Memory.ReadFailure = cause == Locked ? Locked : null;
            store.Memory.WriteFailure = cause == "書けない" ? cause : null;
            var content = store.Memory.Content;
            var flow = NewFlow(store);
            StartNew(flow);
            flow.TakeEvents();
            Achieve(flow);
            var (reads, writes) = (store.ReadCalls, store.WriteCalls);
            var failures = 0;
            for (var i = 0; i < 300; i++)
            {
                flow.StepOneTick();
                failures += flow.TakeEvents().FindAll(e => e == FlowEvent.SaveFailed).Count;
            }

            Assert.That((failures, store.ReadCalls, store.WriteCalls), Is.EqualTo((1, reads, writes)), "達成 1 回につき 1 回だけ試して知らせる");
            Next(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Flight), "確認の画面で遮らない");
            Assert.That(string.IsNullOrEmpty(flow.Notice), Is.False, "次の発射台でも知らせている");
            Launch(flow);
            Assert.That((flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((true, 1)));
            Tap(flow, FlowKey.Retry);
            Assert.That((flow.SaveFailed, flow.UnsavedRecords, flow.RecordAt(0) != null), Is.EqualTo((true, 1, true)), "リトライで失うのは今の飛行だけ");
            Assert.That(store.Memory.Content, Is.EqualTo(content));
            AchieveAndNext(flow);
            Assert.That(flow.UnsavedRecords, Is.EqualTo(2));
        }

        [Test]
        public void SuccessfulAutosaveWritesOnceAndNotifiesOnce()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            StartNew(flow);
            flow.TakeEvents();
            Achieve(flow);
            Assert.That(flow.TakeEvents().FindAll(e => e is FlowEvent.Saved or FlowEvent.SaveFailed), Is.EqualTo(new[] { FlowEvent.Saved }));
            Assert.That((store.WriteCalls, flow.UnsavedRecords, flow.HasUnsaved), Is.EqualTo((1, 0, false)));
            Next(flow);
            Assert.That(flow.HasUnsaved, Is.False, "次の発射台へ移っただけでは未保存にならない");
            Pause(flow, PauseTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title), "失うものがなければ確かめない");
        }

        // ---- 手動の保存 ----

        [Test]
        public void UnreadableSaveIsNeverOverwrittenByHand([Values(PauseSave, PauseSaveAndTitle)] int item)
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            StartNew(flow);
            Pause(flow, item);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, true, 0)));
            Assert.That(flow.Notice!.Contains("読めません", StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void FailedSaveAndTitleStaysPaused([Values(true, false)] bool confirm)
        {
            var store = new MemorySaveStore { Content = confirm ? Broken : null, WriteFailure = "容量が足りません" };
            var flow = NewFlow(store);
            StartNew(flow);
            Launch(flow);
            Pause(flow, PauseSaveAndTitle);
            if (confirm)
            {
                Yes(flow);
            }

            Assert.That((flow.Screen, flow.SaveFailed, store.Content), Is.EqualTo((FlowScreen.Paused, true, confirm ? Broken : null)));
            Assert.That(flow.Notice!.Contains("容量が足りません", StringComparison.Ordinal), Is.True);
            var expected = NewFlow(new MemorySaveStore());
            StartNew(expected);
            Launch(expected);
            AssertSameWorld(flow, expected);
            Resume(flow);
            store.WriteFailure = null;
            Pause(flow, PauseSaveAndTitle);
            if (confirm)
            {
                Yes(flow);
            }

            Assert.That((flow.Screen, flow.HasSave), Is.EqualTo((FlowScreen.Title, true)));
            Assert.That(flow.Notice, Is.Null, "前の失敗の理由を残さない");
        }

        /// <summary>確認を開いたときのセーブと、決めるときのセーブ（null は無い、<see cref="Locked"/> は読めない）。</summary>
        private static IEnumerable<TestCaseData> Replacements()
        {
            var body = _a.Substring(0, _a.LastIndexOf("checksum=", StringComparison.Ordinal));
            var version = SaveLines.Sign(body.Replace("version=3\n", "version=2\n", StringComparison.Ordinal));
            var kind = SaveLines.Sign(body.Replace("kind=orbital-mechanics\n", "kind=other\n", StringComparison.Ordinal));
            var one = Cleared(1);
            var cases = new (string Name, string? Asked, string? Now)[]
            {
                ("壊れた→別の壊れた（理由は同じ）", Broken, Broken2),
                ("版違い→種類違い", version, kind),
                ("壊れた→読める", Broken, _a),
                ("壊れた→読めない", Broken, Locked),
                ("壊れた→消えた", Broken, null),
                ("読める→別の読める", _a, one),
                ("読める→壊れた", _a, Broken),
                ("読める→読めない", _a, Locked),
                ("消えた→読める", null, _a),
                ("消えた→壊れた", null, Broken),
            };
            foreach (var c in cases)
            {
                foreach (var leave in new[] { false, true })
                {
                    yield return new TestCaseData(c.Asked, c.Now, leave).SetName($"ReplacedDuringTheQuestion({c.Name}, {(leave ? "保存してタイトルへ" : "保存する")})");
                }
            }
        }

        [TestCaseSource(nameof(Replacements))]
        public void ReplacedDuringTheQuestion(string? asked, string? now, bool leave)
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            var expected = NewFlow(new MemorySaveStore());
            StartNew(expected);
            AchieveAndNext(expected);
            store.Memory.ReadFailure = null;
            store.Memory.Content = asked;
            var item = leave ? PauseSaveAndTitle : PauseSave;
            Pause(flow, item);
            AssertAsking(flow);

            var content = now == Locked ? asked : now;
            store.Memory.Content = content;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            Yes(flow);
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, content)));
            Assert.That((flow.Screen, flow.Cursor, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((FlowScreen.Paused, item, true, 1)));
            Assert.That(flow.Notice!.Contains(now == Locked ? "読めません" : "変わりました", StringComparison.Ordinal), Is.True);
            AssertSameWorld(flow, expected);

            store.Memory.ReadFailure = null;
            Pause(flow, item);
            No(flow);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, content)));
            Pause(flow, item);
            Yes(flow);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(flow.Screen, Is.EqualTo(leave ? FlowScreen.Title : FlowScreen.Paused));
            AssertSameWorld(Restart(store), expected);
        }

        [Test]
        public void ConfirmationIsGoodForOneWriteOnly()
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            store.Memory.WriteFailure = "容量が足りません";
            Pause(flow, PauseSave);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls), Is.EqualTo((FlowScreen.Paused, true, 1)));
            store.Memory.WriteFailure = null;
            Resume(flow);
            AchieveAndNext(flow);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((1, Broken)), "失敗した確認を、次の自動保存に使わない");
            Pause(flow, PauseTitle);
            Yes(flow);
            Assert.That((flow.Screen, store.Memory.Content), Is.EqualTo((FlowScreen.Title, Broken)), "破棄の確認で上書きしない");
        }

        /// <summary>
        /// 確認を開いた後に相手が変わり、さらに SaveNow が呼ばれても、確かめた相手だけを上書きする。
        /// 確認を待つ間の SaveNow は、読み書きも知らせもしない。
        /// </summary>
        [Test]
        public void SaveNowDuringTheQuestionDoesNotReplaceTheTarget(
            [Values("A", Broken, "消えた")] string asked,
            [Values("A", "B", Broken, Broken2, "消えた", Locked)] string now,
            [Values(true, false)] bool leave)
        {
            string? Content(string name) => name == "A" ? _a : name == "B" ? _b : name == "消えた" ? null : name;

            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            store.Memory.ReadFailure = null;
            store.Memory.Content = Content(asked);
            var item = leave ? PauseSaveAndTitle : PauseSave;
            Pause(flow, item);
            AssertAsking(flow);
            var message = flow.ConfirmMessage;

            var content = now == Locked ? Content(asked) : Content(now);
            store.Memory.Content = content;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            flow.TakeEvents();
            var reads = store.ReadCalls;
            for (var i = 0; i < 2; i++)
            {
                Assert.That(flow.SaveNow(), Is.False);
            }

            Assert.That((store.ReadCalls, store.WriteCalls, store.Memory.Content), Is.EqualTo((reads, 0, content)));
            Assert.That((flow.Screen, flow.ConfirmMessage, flow.Notice), Is.EqualTo((FlowScreen.OverwriteConfirm, message, default(string))));
            Assert.That(flow.TakeEvents(), Is.Empty);

            Yes(flow);
            var same = asked == now;
            Assert.That(store.WriteCalls, Is.EqualTo(same ? 1 : 0));
            if (!same)
            {
                Assert.That(store.Memory.Content, Is.EqualTo(content));
                Assert.That((flow.Screen, flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((FlowScreen.Paused, true, 1)));
                store.Memory.ReadFailure = null;
                if (content != null || asked != "A")
                {
                    // 新しい相手で確かめ直す：やめれば書かず、書けなければ次もまた確かめる
                    Pause(flow, item);
                    No(flow);
                    Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, content)));
                    store.Memory.WriteFailure = "容量が足りません";
                    Pause(flow, item);
                    Yes(flow);
                    Assert.That((store.WriteCalls, store.Memory.Content, flow.Screen), Is.EqualTo((1, content, FlowScreen.Paused)));
                    store.Memory.WriteFailure = null;
                    Pause(flow, item);
                    Yes(flow);
                }
                else
                {
                    Pause(flow, item);
                }
            }

            Assert.That(flow.Screen, Is.EqualTo(leave ? FlowScreen.Title : FlowScreen.Paused));
            Assert.That(Restart(store).RecordAt(0), Is.Not.Null);
        }

        /// <summary>レビューの操作列：確認を開く → 相手が変わる → SaveNow → 「はい」。説明していない相手の中身が残る。</summary>
        [Test]
        public void OnlyTheExplainedSaveIsOverwritten(
            [Values("A", Broken, "消えた")] string asked, [Values("A", "B", Broken, Broken2, "消えた")] string now)
        {
            if (asked == now)
            {
                return;
            }

            string? Content(string name) => name == "A" ? _a : name == "B" ? _b : name == "消えた" ? null : name;

            Assert.That(_b, Is.Not.EqualTo(Cleared(1)), "B は今の進行とも違う");
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            (store.ReadFailure, store.Content) = (null, Content(asked));
            Pause(flow, PauseSave);
            store.Content = Content(now);
            flow.SaveNow();
            Yes(flow);
            Assert.That(store.Content, Is.EqualTo(Content(now)));
        }

        /// <summary>破棄を確かめている間の SaveNow も何もしない（「捨てる」と読んだ進行が、保存されていたことにならない）。</summary>
        [Test]
        public void SaveNowDuringTheDiscardQuestionDoesNothing()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            StartNew(flow);
            Launch(flow);
            Pause(flow, PauseTitle);
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((flow.Screen, store.WriteCalls, flow.HasUnsaved), Is.EqualTo((FlowScreen.DiscardConfirm, 0, true)));
        }

        // ---- 読み直しの後 ----

        /// <summary>読み直しに成功した所を押し続けても・連打しても始まらない。書き込みも削除もせず、見つけた印も残る。</summary>
        [Test]
        public void RepeatingTheRereadDoesNotStartTheGame([Values("長押し", "連打", "同じフレーム", "クリック")] string way)
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            store.Memory.ReadFailure = null;
            var reads = store.ReadCalls;
            flow.TakeEvents();
            var time = flow.TimeOf(flow.Tick) + 0.001;
            for (var i = 0; i < 5; i++)
            {
                switch (way)
                {
                    case "長押し" when i == 0:
                        flow.Key(time, FlowKey.Confirm, true);
                        break;
                    case "連打":
                        Tap(flow, FlowKey.Confirm);
                        break;
                    case "同じフレーム":
                        flow.Key(time, FlowKey.Confirm, true, i);
                        flow.Key(time, FlowKey.Confirm, false, i);
                        flow.MenuClick(time, 0);
                        break;
                    case "クリック":
                        flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, 0);
                        flow.StepOneTick();
                        break;
                }
            }

            for (var i = 0; i < 120; i++)
            {
                flow.StepOneTick();
            }

            Assert.That((flow.Screen, flow.Cursor, flow.FoundSave, flow.HasSave), Is.EqualTo((FlowScreen.Title, 0, true, true)));
            Assert.That((store.ReadCalls, store.WriteCalls, store.DeleteCalls), Is.EqualTo((reads + 1, 0, 0)));
            Assert.That(flow.TakeEvents(), Is.EqualTo(new[] { FlowEvent.MenuConfirm }));
            Assert.That(flow.CurrentItems, Is.EqualTo(new[] { "読み直しました", Texts.Continue, Texts.NewGame, Texts.HowTo }));

            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Confirm, false);
            Pick(flow, Texts.Continue);
            AssertSameWorld(flow, Restart(new MemorySaveStore { Content = _a }));
            Assert.That(flow.FoundSave, Is.False);
        }

        [Test]
        public void RereadRowLeavesWithTheTitle()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            store.ReadFailure = null;
            Pick(flow, Texts.Reread);
            Pick(flow, Texts.HowTo);
            Tap(flow, FlowKey.Back);
            Assert.That((flow.CurrentItems[0], flow.FoundSave), Is.EqualTo((Texts.Continue, true)));
        }

        // ---- やめた後の案内 ----

        [Test]
        public void CancellingBringsBackTheFailureReason([Values("やめる", "Esc", "クリック")] string way, [Values(true, false)] bool result)
        {
            var store = new MemorySaveStore { WriteFailure = "容量が足りません" };
            var flow = NewFlow(store);
            StartNew(flow);
            for (var i = 0; i < (result ? 3 : 1); i++)
            {
                AchieveAndNext(flow);
            }

            if (!result)
            {
                Pause(flow, PauseSave);
            }

            var notice = flow.Notice;
            Assert.That(notice!.Contains("容量が足りません", StringComparison.Ordinal), Is.True);
            for (var i = 0; i < 2; i++)
            {
                Pick(flow, result ? 1 : PauseTitle);
                Assert.That((flow.Screen, flow.Notice), Is.EqualTo((FlowScreen.DiscardConfirm, default(string))));
                Cancel(flow, way);
                Assert.That((flow.Screen, flow.Notice), Is.EqualTo((result ? FlowScreen.Result : FlowScreen.Paused, notice)));
            }

            store.WriteFailure = null;
            Pick(flow, result ? 0 : PauseSave);
            Assert.That(flow.Notice!.Contains("容量", StringComparison.Ordinal), Is.False, "保存できたら古い理由を出さない");
        }

        [Test]
        public void CancellingTheOverwriteKeepsOnlyReasonsThatStillHold([Values("やめる", "Esc", "クリック")] string way)
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            store.WriteFailure = "容量が足りません";
            Pause(flow, PauseSave);
            Yes(flow);
            var notice = flow.Notice;
            Pause(flow, PauseSave);
            Cancel(flow, way);
            Assert.That(flow.Notice, Is.EqualTo(notice), "相手が同じなら、書けなかった理由は残る");

            store.ReadFailure = Locked;
            Pause(flow, PauseSave);
            Assert.That(flow.Notice!.Contains("読めません", StringComparison.Ordinal), Is.True);
            store.ReadFailure = null;
            store.Content = _a;
            Pause(flow, PauseSave);
            Cancel(flow, way);
            Assert.That(flow.Notice, Is.Null, "読めるようになったら「読めません」を出さない");
            Assert.That((flow.SaveFailed, flow.UnsavedRecords), Is.EqualTo((true, 1)));
        }

        /// <summary>読み込みの結果を予定した保存先。予定より多く読むと例外になる。</summary>
        private static ProbeStore Scripted(params ScriptedRead[] reads)
        {
            var script = new ScriptedReadStore(new MemorySaveStore());
            script.Script(reads);
            return new ProbeStore(script);
        }

        /// <summary>「つづきから」で 1 回読めなければ、続けて読めたとしても始めない。次の操作で復旧できる。</summary>
        [TestCase("読めない", ExistingSave.Unreadable)]
        [TestCase("壊れた", ExistingSave.Rejected)]
        [TestCase("消えた", ExistingSave.Missing)]
        public void FailedContinueReadsOnceAndStaysOnTheTitle(string second, ExistingSave expected)
        {
            var valid = ScriptedRead.Loaded(_a);
            var store = Scripted(
                valid,
                second switch
                {
                    "読めない" => ScriptedRead.Failed(Locked),
                    "壊れた" => ScriptedRead.Loaded(Broken),
                    _ => ScriptedRead.Missing,
                },
                valid,
                valid);
            var flow = NewFlow(store);
            Pick(flow, Texts.Continue);
            Assert.That((store.ReadCalls, flow.Screen, flow.Existing), Is.EqualTo((2, FlowScreen.Title, expected)));
            var reason = expected switch
            {
                ExistingSave.Unreadable => "使用中です",
                ExistingSave.Rejected => "読めません",
                _ => "セーブデータがありません",
            };
            Assert.That(flow.Notice!.Contains(reason, StringComparison.Ordinal), Is.True, flow.Notice);
            Assert.That(flow.TakeEvents(), Has.No.Member(FlowEvent.Loaded));

            if (expected == ExistingSave.Missing)
            {
                // 無いときは読み直しの行がない。タイトルへ入り直すと見つかる
                Pick(flow, Texts.HowTo);
                Tap(flow, FlowKey.Back);
            }
            else
            {
                Pick(flow, Texts.Reread);
            }

            Assert.That((store.ReadCalls, flow.Screen, flow.FoundSave), Is.EqualTo((3, FlowScreen.Title, true)));
            Pick(flow, Texts.Continue);
            Assert.That((store.ReadCalls, flow.Screen, flow.FoundSave), Is.EqualTo((4, FlowScreen.Flight, false)));
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((0, 0)));
        }

        /// <summary>正常な「つづきから」と、見つけたセーブの「つづきから」も、読むのは 1 回。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void SuccessfulContinueReadsOnce(bool found)
        {
            var first = found ? ScriptedRead.Failed(Locked) : ScriptedRead.Loaded(_a);
            var valid = ScriptedRead.Loaded(_a);
            var store = found ? Scripted(first, valid, valid) : Scripted(first, valid);
            var flow = NewFlow(store);
            if (found)
            {
                Pick(flow, Texts.Reread);
            }

            Assert.That(flow.FoundSave, Is.EqualTo(found));
            var reads = store.ReadCalls;
            Pick(flow, Texts.Continue);
            Assert.That((store.ReadCalls - reads, flow.Screen, flow.FoundSave), Is.EqualTo((1, FlowScreen.Flight, false)));
            Assert.That((store.WriteCalls, store.DeleteCalls), Is.EqualTo((0, 0)));
        }

        /// <summary>見つけたセーブが「つづきから」でまた読めなくなっても、1 回だけ読んで留まる。</summary>
        [Test]
        public void FailedContinueOfAFoundSaveReadsOnce()
        {
            var store = Scripted(ScriptedRead.Failed(Locked), ScriptedRead.Loaded(_a), ScriptedRead.Failed(Locked), ScriptedRead.Loaded(_a), ScriptedRead.Loaded(_a));
            var flow = NewFlow(store);
            Pick(flow, Texts.Reread);
            Pick(flow, Texts.Continue);
            Assert.That((store.ReadCalls, flow.Screen, flow.Existing), Is.EqualTo((3, FlowScreen.Title, ExistingSave.Unreadable)));
            Assert.That(flow.Notice!.Contains("使用中です", StringComparison.Ordinal), Is.True, flow.Notice);
            Pick(flow, Texts.Reread);
            Pick(flow, Texts.Continue);
            Assert.That((store.ReadCalls, flow.Screen), Is.EqualTo((5, FlowScreen.Flight)));
        }

        /// <summary>既存のセーブを守ったまま始めると、自動保存を保留することを始めに知らせる。守るものがなければ出さない。</summary>
        [TestCase(Locked, false, true)]
        [TestCase(null, true, true)]
        [TestCase(null, false, false)]
        public void StartingOverAProtectedSaveSaysAutosaveIsHeld(string? readFailure, bool broken, bool held)
        {
            var store = new MemorySaveStore { Content = broken ? Broken : _a, ReadFailure = readFailure };
            var flow = NewFlow(store);
            if (held) { StartNew(flow); }
            else { StartOver(flow); }
            Assert.That(flow.Notice, Is.EqualTo(held ? Texts.HoldingFromStart : null));
        }

        /// <summary>保存と関係のない案内（墜落とリトライ）は、相手が変わっても残る。</summary>
        [Test]
        public void CancellingKeepsTheCrashNotice()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = Locked };
            var flow = NewFlow(store);
            StartNew(flow);
            Pause(flow, PauseSave);
            Resume(flow);
            Launch(flow);
            for (var i = 0; i < 3000 && !flow.Ship.Stopped; i++)
            {
                flow.StepOneTick();
            }

            var notice = flow.Notice;
            Assert.That(notice!.Contains("衝突", StringComparison.Ordinal), Is.True);
            store.ReadFailure = null;
            Pause(flow, PauseSave);
            No(flow);
            Assert.That(flow.Notice, Is.EqualTo(notice));
        }

        private static void Cancel(OrbitFlow flow, string way)
        {
            AssertAsking(flow);
            if (way == "クリック")
            {
                flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, 0);
                flow.StepOneTick();
            }
            else
            {
                Tap(flow, way == "Esc" ? FlowKey.Back : FlowKey.Confirm);
            }
        }

        // ---- 結果画面 ----

        [TestCase(true)]
        [TestCase(false)]
        public void ResultRetryAsksAndThenKeepsItsPlace(bool found)
        {
            var store = new ProbeStore(found ? _a : null);
            store.Memory.ReadFailure = found ? Locked : null;
            store.Memory.WriteFailure = found ? null : "容量が足りません";
            var flow = NewFlow(store);
            StartNew(flow);
            for (var i = 0; i < 3; i++)
            {
                AchieveAndNext(flow);
            }

            Assert.That((flow.Screen, flow.UnsavedRecords), Is.EqualTo((FlowScreen.Result, 3)));
            store.Memory.ReadFailure = store.Memory.WriteFailure = null;
            Pick(flow, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
            Tap(flow, FlowKey.Back);
            Assert.That((flow.Screen, flow.UnsavedRecords), Is.EqualTo((FlowScreen.Result, 3)));
            Pick(flow, 0);
            if (found)
            {
                Yes(flow);
            }

            Assert.That((flow.SaveFailed, flow.Cursor, flow.CurrentItems.Length), Is.EqualTo((false, 0, 3)));
            flow.TakeEvents();
            var writes = store.WriteCalls;
            for (var i = 0; i < 3; i++)
            {
                Tap(flow, FlowKey.Confirm);
            }

            Assert.That((flow.Screen, store.WriteCalls, flow.TakeEvents().Count), Is.EqualTo((FlowScreen.Result, writes, 0)), "続けて押しても何も起きない");
            AssertSameWorld(Restart(store), flow);
            Pick(flow, "もう一度");
            Assert.That((flow.Screen, flow.RecordAt(0)), Is.EqualTo((FlowScreen.Flight, default(Spacecraft))));
        }

        [Test]
        public void ResultCanBeDiscardedOnlyAfterAsking()
        {
            var store = new MemorySaveStore { WriteFailure = "容量が足りません" };
            var flow = NewFlow(store);
            StartNew(flow);
            for (var i = 0; i < 3; i++)
            {
                AchieveAndNext(flow);
            }

            Pick(flow, 1);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, flow.UnsavedRecords, store.Content), Is.EqualTo((FlowScreen.Title, false, 0, default(string))));
            Assert.That(flow.Notice!.Contains("保存していません", StringComparison.Ordinal), Is.True);
        }

        // ---- 未保存の判定 ----

        [Test]
        public void OnlySavedStateMakesItUnsaved()
        {
            var flow = NewFlow(new MemorySaveStore());
            StartNew(flow);
            Tap(flow, FlowKey.Warp2);
            Tap(flow, FlowKey.Prediction);
            Tap(flow, FlowKey.ThrottleDown);
            Assert.That(flow.HasUnsaved, Is.False, "倍速・予測線・スロットルは保存しない");
            Launch(flow);
            Assert.That(flow.HasUnsaved, Is.True, "飛んだ分は保存の対象");
            Pause(flow, PauseSave);
            Assert.That(flow.HasUnsaved, Is.False);
        }

        [Test]
        public void LoadedWorldIsIndependentOfTheFile()
        {
            var store = new MemorySaveStore { Content = _a };
            var flow = NewFlow(store);
            Pick(flow, Texts.Continue);
            Assert.That(flow.HasUnsaved, Is.False);
            Launch(flow);
            Assert.That(store.Content, Is.EqualTo(_a));
            AssertSameWorld(Restart(store), Restart(new MemorySaveStore { Content = _a }));
        }

        // ---- 知らせの数と入力 ----

        [Test]
        public void EachOperationNotifiesOnce()
        {
            var store = new MemorySaveStore { Content = Broken };
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            Tap(flow, FlowKey.Back);
            void Expect(int item, params FlowEvent[] events)
            {
                while (flow.Cursor != item)
                {
                    Tap(flow, FlowKey.Down);
                }

                flow.TakeEvents();
                Tap(flow, FlowKey.Confirm);
                Assert.That(flow.TakeEvents(), Is.EqualTo(events));
            }

            Expect(PauseTitle, FlowEvent.MenuConfirm);
            Expect(0, FlowEvent.MenuConfirm);
            Expect(PauseSave, FlowEvent.MenuConfirm);
            Tap(flow, FlowKey.Back);
            Assert.That(flow.TakeEvents(), Is.EqualTo(new[] { FlowEvent.MenuBack }));
            Expect(PauseSave, FlowEvent.MenuConfirm);
            store.Content = Broken2;
            Expect(1, FlowEvent.MenuConfirm, FlowEvent.SaveFailed);
            Expect(PauseSave, FlowEvent.MenuConfirm);
            Expect(1, FlowEvent.MenuConfirm, FlowEvent.Saved);
            Expect(PauseSave, FlowEvent.MenuConfirm, FlowEvent.Saved);
            Expect(PauseTitle, FlowEvent.MenuConfirm);
            Expect(0, FlowEvent.MenuConfirm, FlowEvent.Loaded);
        }

        /// <summary>確認を開いた決定・クリックを同じフレームに重ねても、長押ししても、確認を通り抜けない。</summary>
        [Test]
        public void OpeningInputDoesNotPassThroughTheQuestion([Values(PauseSave, PauseTitle)] int item, [Values(true, false)] bool mouse)
        {
            var store = new ProbeStore(Broken);
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            Tap(flow, FlowKey.Back);
            while (flow.Cursor != item)
            {
                Tap(flow, FlowKey.Down);
            }

            var time = flow.TimeOf(flow.Tick) + 0.001;
            for (var i = 0; i < 3; i++)
            {
                if (mouse)
                {
                    flow.MenuClick(time, i == 0 ? item : 1);
                }
                else
                {
                    flow.Key(time, FlowKey.Confirm, true, i);
                    flow.Key(time, FlowKey.Right, true, 10 + i);
                }
            }

            for (var i = 0; i < 120; i++)
            {
                flow.StepOneTick();
            }

            AssertAsking(flow);
            Assert.That((store.WriteCalls, flow.UnsavedRecords), Is.EqualTo((0, 1)));
            flow.FocusLost();
            flow.DropPendingClicks();
            flow.StepOneTick();
            AssertAsking(flow);
        }

        [Test]
        public void LongReasonIsCut()
        {
            var store = new MemorySaveStore { Content = _a, ReadFailure = new string('長', 1000) + "\n2 行目" };
            var flow = NewFlow(store);
            Assert.That(flow.Notice!.Length, Is.LessThan(Texts.MaxReason + 100));
            StartNew(flow);
            Pause(flow, PauseSave);
            Assert.That(flow.Notice!.Length, Is.LessThan(Texts.MaxReason + 100));
        }

        // ---- ゲームへの影響 ----

        /// <summary>同じ操縦を、保存の成否だけを変えて通す。毎 Tick の機体・達成・画面が一致する。</summary>
        [Test]
        public void SavingNeverChangesTheFlight()
        {
            List<string> Fly(MemorySaveStore store)
            {
                var flow = NewFlow(store);
                var pilot = new Pilot(flow);
                var trace = new List<string>();
                while (flow.Screen != FlowScreen.Result)
                {
                    Assert.That(trace.Count, Is.LessThan(60 * 900));
                    pilot.Step();
                    if (flow.Screen != FlowScreen.Title)
                    {
                        trace.Add($"{flow.Screen},{flow.Mission},{flow.Ship.Hash()},{flow.TotalFlightTicks},{flow.HoldCount},{flow.ThrustOn},{flow.ThrottlePermille}");
                    }
                }

                return trace;
            }

            var saved = Fly(new MemorySaveStore());
            Assert.That(Fly(new MemorySaveStore { WriteFailure = "書けない" }), Is.EqualTo(saved), "書き込み失敗");
            Assert.That(Fly(new MemorySaveStore { Content = _a, ReadFailure = Locked }), Is.EqualTo(saved), "読み込み失敗");
            Assert.That(Fly(new MemorySaveStore { Content = Broken }), Is.EqualTo(saved), "保存の保留");
        }

        [Test]
        public void DelayedDiscardCannotLoseTheAchievement([Values(true, false)] bool oldDirection,
            [Values(true, false)] bool oldDecision)
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            StartNew(flow);
            AchieveAndNext(flow);
            store.Memory.ReadFailure = null;
            var mine = flow.RecordAt(0)!;
            Pause(flow, PauseTitle);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.DiscardConfirm));
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }

            void Send(FlowKey key, bool delayed)
            {
                var time = delayed ? 0.001 : flow.TimeOf(flow.Tick);
                flow.Key(time, key, true);
                flow.Key(time, key, false);
                flow.StepOneTick();
            }

            Send(FlowKey.Down, oldDirection);
            Assert.That(flow.Cursor, Is.EqualTo(oldDirection ? 0 : 1));
            Send(FlowKey.Confirm, oldDecision);
            var expected = oldDecision ? FlowScreen.DiscardConfirm :
                oldDirection ? FlowScreen.Paused : FlowScreen.Title;
            Assert.That(flow.Screen, Is.EqualTo(expected));
            if (oldDecision || oldDirection)
            {
                Assert.That(flow.UnsavedRecords, Is.EqualTo(1));
                Assert.That(flow.RecordAt(0)!.SameState(mine), Is.True);
            }

            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.Memory.Content, Is.EqualTo(_a));
            Assert.That(NewFlow(store).HasSave, Is.True);
        }

        [Test]
        public void QuestionUsesTheOpeningTickEnd([Values(0, 300)] int origin,
            [Values(30, 60, 120)] int fps, [Values(-1, 0, 1)] int offset)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            flow.Start(origin);
            Pick(flow, Texts.NewGame);
            var opened = flow.TimeOf(flow.Tick);
            for (var frame = 1; frame <= fps; frame++) { flow.Advance(opened + ((double)frame / fps)); }

            flow.Key(opened + (offset * 0.0001), FlowKey.Down, true, (int)FlowKey.Down + 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(offset < 0 ? 0 : 1));
            flow.Key(opened - 0.01, FlowKey.Down, false, (int)FlowKey.Down + 1);
            flow.StepOneTick();
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(offset < 0 ? 1 : 0));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void ReopenedQuestionRejectsPreviousClickAndHeldDirection()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewGame);
            var previous = flow.TimeOf(flow.Tick);
            Tap(flow, FlowKey.Back);
            Pick(flow, Texts.NewGame);
            for (var i = 0; i < 40; i++) { flow.StepOneTick(); }
            flow.MenuClick(previous, 1);
            flow.Key(previous, FlowKey.Down, true);
            flow.Key(previous, FlowKey.Back, true);
            flow.StepOneTick();
            flow.Advance(flow.TimeOf(flow.Tick) + 10);
            for (var i = 0; i < 60; i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(store.WriteCalls, Is.Zero);
            flow.FocusLost();
            Tap(flow, FlowKey.Down);
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void RegisteredBeforeOpeningCannotSelectEvenAtTheBoundary()
        {
            var flow = NewFlow(new ProbeStore(_a));
            var end = flow.TimeOf(flow.Tick + 1);
            flow.MenuClick(flow.TimeOf(flow.Tick), Array.IndexOf(flow.CurrentItems, Texts.NewGame));
            flow.Key(end, FlowKey.Down, true, 4);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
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
        public void FreshApprovalStillChecksTheOriginalSave()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewGame);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
            store.Memory.Content = _b;
            Pick(flow, 1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.Memory.Content, Is.EqualTo(_b));
        }

        [Test]
        public void RestartClockWhileConfirming()
        {
            var flow = NewFlow(new ProbeStore(_a));
            flow.Start(300);
            Pick(flow, Texts.NewGame);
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
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            flow.Start(301 - origin);
            Pick(flow, Texts.NewGame);
            var question = flow.CurrentItems;
            if (path == "held")
            {
                flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 2);
                flow.StepOneTick();
                Assert.That(flow.Cursor, Is.EqualTo(1));
            }
            else if (path == "click")
            {
                flow.MenuClick(origin + 1.1, 1);
            }
            else
            {
                flow.Key(origin + (path == "early" ? 0.1 : 1.1), FlowKey.Down, true, 2);
                flow.Key(origin + (path == "early" ? 0.1 : 1.1), FlowKey.Confirm, true, 3);
            }

            flow.Start(origin);
            Assert.That(flow.CurrentItems, Is.EqualTo(question));
            for (var i = 0; i < (path == "held" ? 15 : 72); i++) { flow.StepOneTick(); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.NewGameConfirm));
            Assert.That(flow.Cursor, Is.EqualTo(path == "held" ? 1 : 0));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(store.Memory.Content, Is.EqualTo(_a));
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 2);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(path == "held" ? 0 : 1));
        }
    }
}
