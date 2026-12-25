using System;
using Game.Core.Save;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>クイックセーブと既読の記録は別のファイル：失敗・保護・確認・案内を互いに持ち込まない。例外でも画面と進行をそろえる。</summary>
    public sealed class SaveIndependenceTests
    {
        private const string BrokenRead = "kind=read\nversion=1\nbroken\n";

        [Test]
        public void BothFail_ThenEachRecoversAlone([Values(true, false)] bool quickFirst)
        {
            var a = SaveSteps.QuickAt(0);
            var old = SaveSteps.ReadAfter("bad");
            var quick = new ProbeStore(a) { ReadFailure = "クイックの失敗" };
            var read = new ProbeStore(old) { ReadFailure = "既読の失敗" };
            var f = SaveSteps.Started(quick, read);
            AppLab.ToChoice(f);
            AppLab.Choose(f, 0);
            SaveSteps.Now(f, InputButton.QuickSave);
            Assert.That(f.Notice, Does.Contain("クイックの失敗").And.Contain("既読の失敗"));
            Assert.That((quick.WriteCalls, read.WriteCalls), Is.EqualTo((0, 0)));

            if (quickFirst)
            {
                quick.ReadFailure = null;
                SaveSteps.AskOverwrite(f);
                SaveSteps.Click(f, NovelFlow.OverwriteYes);
                Assert.That(quick.Content, Is.EqualTo(SaveSteps.Story(f)));
                Assert.That(f.Notice, Does.Contain("クイックセーブしました").And.Contain("既読の失敗"), "既読の失敗の案内は残る");
                Assert.That((read.Content, read.WriteCalls), Is.EqualTo((old, 0)));
                read.ReadFailure = null;
                f.SaveReadLog();
                Assert.That(read.WriteCalls, Is.EqualTo(1));
            }
            else
            {
                read.ReadFailure = null;
                f.SaveReadLog();
                Assert.That(SaveSteps.Decode(read.Content).ReadCount, Is.EqualTo(f.ReadCount));
                Assert.That(f.Notice, Does.Contain("クイックの失敗").And.Not.Contain("既読の失敗"), "直った方の案内だけを消す");
                Assert.That((quick.Content, quick.WriteCalls), Is.EqualTo((a, 0)));
                quick.ReadFailure = null;
                SaveSteps.AskOverwrite(f);
            }

            Assert.That(SaveSteps.Decode(read.Content).EndingsReached, Is.EqualTo(1));
        }

        [Test]
        public void ConfirmingOneNeverWritesTheOther()
        {
            var quick = new ProbeStore(SaveSteps.Broken);
            var read = new ProbeStore(BrokenRead);
            var f = SaveSteps.Started(quick, read);
            AppLab.Next(f);
            SaveSteps.AskOverwrite(f);
            SaveSteps.Click(f, NovelFlow.OverwriteYes);
            Assert.That((quick.WriteCalls, read.WriteCalls, read.Content), Is.EqualTo((1, 0, BrokenRead)));
            f.SaveReadLog();
            Assert.That(read.WriteCalls, Is.Zero, "クイックセーブの確認を、既読の記録に使わない");

            quick.Content = SaveSteps.Broken2;
            SaveSteps.ToTitle(f);
            SaveSteps.Click(f, NovelFlow.TitleRemake);
            SaveSteps.Click(f, NovelFlow.RemakeYes);
            Assert.That((quick.WriteCalls, quick.Content, read.WriteCalls), Is.EqualTo((1, SaveSteps.Broken2, 1)));
            SaveSteps.Click(f, NovelFlow.TitleNew);
            SaveSteps.AskOverwrite(f);
        }

        [Test]
        public void LoadingAnOldQuickSaveKeepsLaterReadsAndEndings()
        {
            var quick = new ProbeStore();
            var read = new ProbeStore();
            var f = SaveSteps.Started(quick, read);
            SaveSteps.Key(f, InputButton.QuickSave);
            var start = SaveSteps.Story(f);
            SaveSteps.ToTitle(f);
            new ChoicePilot(AppLab.Route("truth")).RunToEnd(f);
            var (count, content) = (f.ReadCount, read.Content);
            Assert.That(count, Is.GreaterThan(100));
            SaveSteps.Key(f, InputButton.Confirm);
            SaveSteps.Key(f, InputButton.QuickLoad);
            Assert.That(SaveSteps.Story(f), Is.EqualTo(start));
            Assert.That((f.ReadCount, f.EndingsReached, f.IsCurrentRead, read.Content), Is.EqualTo((count, 1, true, content)));
            SaveSteps.ToTitle(f);
            Assert.That(read.Content, Is.EqualTo(content));
        }

        [Test]
        public void RepeatedFailureAndRecoveryNeitherLosesNorMultiplies()
        {
            var old = SaveSteps.Decode(SaveSteps.ReadAfter("bad"));
            var read = new ProbeStore(SaveSteps.ReadAfter("bad"));
            var f = SaveSteps.Started(new ProbeStore(), read);
            var mine = new System.Collections.Generic.HashSet<string>(old.ReadIdsInOrder(), StringComparer.Ordinal);
            for (int i = 0; i < 12; i++)
            {
                (read.ReadFailure, read.WriteFailure) = i % 3 == 0 ? (SaveSteps.Locked, null) : i % 3 == 1 ? (null, "容量が足りません") : ((string?)null, (string?)null);
                mine.Add(f.Runner!.Current.TextId);
                AppLab.Next(f);
                f.SaveReadLog();
                f.SaveReadLog();
                Assert.That(f.ReadCount, Is.EqualTo(mine.Count));
                if (i % 3 == 2) { Assert.That(SaveSteps.Decode(read.Content).ReadCount, Is.EqualTo(mine.Count)); }
            }

            var writes = read.WriteCalls;
            f.SaveReadLog();
            Assert.That(read.WriteCalls, Is.EqualTo(writes), "変わっていなければ書かない");
        }

        [Test]
        public void RereadingWithNothingUnsavedWritesNothing()
        {
            // 改行が CRLF の正しい記録（書き直すとバイトが変わる）
            var text = SaveSteps.ReadAfter("bad").Replace("\n", "\r\n", StringComparison.Ordinal);
            var read = new ProbeStore(text) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.NewFlow(new ProbeStore(), read);
            read.ReadFailure = null;
            f.SaveReadLog();
            Assert.That((f.EndingsReached, read.Content, read.WriteCalls), Is.EqualTo((1, text, 0)));

            read.Content = BrokenRead;
            var g = SaveSteps.NewFlow(new ProbeStore(), read);
            SaveSteps.Click(g, NovelFlow.TitleRemake);
            read.Content = text;
            SaveSteps.Click(g, NovelFlow.RemakeYes);
            Assert.That((g.EndingsReached, read.Content, read.WriteCalls), Is.EqualTo((1, text, 0)), "確認の間に戻った記録");
        }

        /// <summary>読めるようになったら、足す既読がなくても「読めなかった」の案内を消す。クイックセーブの案内は残す。</summary>
        [Test]
        public void RecoveredReadLogClearsItsOldNoticeOnly([Values(true, false)] bool unsaved, [Values(true, false)] bool byTitle)
        {
            var text = SaveSteps.ReadAfter("bad");
            var read = new ProbeStore(text) { ReadFailure = SaveSteps.Locked };
            var quick = new ProbeStore { WriteFailure = "容量が足りません" };
            var f = SaveSteps.Started(quick, read);
            if (unsaved) { AppLab.Next(f); }
            SaveSteps.Now(f, InputButton.QuickSave);
            Assert.That(f.Notice, Does.Contain("容量が足りません").And.Contain("既読の記録を読めなかった"));

            f.SaveReadLog();
            Assert.That(f.Notice, Does.Contain("既読の記録を読め"), "まだ読めない");
            read.ReadFailure = null;
            if (byTitle) { SaveSteps.ToTitle(f); }
            else { f.SaveReadLog(); }
            Assert.That(f.Notice, Is.EqualTo("クイックセーブできませんでした：容量が足りません"));
            Assert.That(f.EndingsReached, Is.EqualTo(1));
        }

        /// <summary>読めた後の書き込みが例外なら、「読めなかった」ではなく「保存できませんでした」と出す（F23。以前は何も出さなかった）。書けるまで残す。</summary>
        [Test]
        public void ReadNoticeFollowsTheLastFailure()
        {
            var read = new ProbeStore(SaveSteps.ReadAfter("bad")) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.Started(new ProbeStore(), read);
            AppLab.Next(f);
            (read.ReadFailure, read.WriteThrows) = (null, true);
            Assert.That(Assert.Catch(f.SaveReadLog), Is.SameAs(read.LastInjected));
            Assert.That(f.Notice, Does.Contain("既読の記録を保存できませんでした").And.Not.Contain("読めなかった"));

            (read.WriteThrows, read.WriteFailure) = (false, "容量が足りません");
            f.SaveReadLog();
            Assert.That(f.Notice, Does.Contain("既読の記録を保存できませんでした"));
            (read.WriteFailure, read.WriteThrows) = (null, true);
            Assert.That(Assert.Catch(f.SaveReadLog), Is.SameAs(read.LastInjected));
            Assert.That(f.Notice, Does.Contain("既読の記録を保存できませんでした").And.Not.Contain("容量が足りません"), "まだ保存できていない。前の理由は、今の理由ではない");
        }

        [Test]
        public void ReadLogThatAppearsLaterIsMerged()
        {
            var read = new ProbeStore();
            var f = SaveSteps.Started(new ProbeStore(), read);
            read.Content = SaveSteps.ReadAfter("bad");
            AppLab.Next(f);
            f.SaveReadLog();
            Assert.That(SaveSteps.Decode(read.Content).EndingsReached, Is.EqualTo(1));
        }

        [Test]
        public void SaveAtQuitMergesOrProtects([Values(true, false)] bool locked)
        {
            var old = SaveSteps.ReadAfter("bad");
            var read = new ProbeStore(old) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.Started(new ProbeStore(), read);
            AppLab.Next(f);
            read.ReadFailure = locked ? SaveSteps.Locked : null;
            f.SaveReadLog(); // ウィンドウを閉じる
            if (locked) { Assert.That((read.Content, read.WriteCalls), Is.EqualTo((old, 0))); }
            else { Assert.That(SaveSteps.Decode(read.Content).EndingsReached, Is.EqualTo(1)); }
        }

        // ---- 保存領域の例外 ----

        [Test]
        public void ExceptionsOnTheWayToTheTitleLeaveACompleteTitle([Values("既読を読む", "既読を書く", "クイックを読む")] string where)
        {
            var quick = new ProbeStore();
            var old = new ReadLog(AppLab.Script);
            old.MarkEnding(0);
            var read = new ProbeStore(NovelSaveCodec.EncodeRead(old));
            var f = SaveSteps.Started(quick, read);
            AppLab.ToChoice(f);
            AppLab.Choose(f, 0);
            AppLab.Next(f);
            SaveSteps.Key(f, InputButton.QuickSave);
            SaveSteps.Key(f, InputButton.Cancel);
            if (where == "既読を読む") { read.ThrowAtRead = 1; }
            else if (where == "既読を書く") { read.ThrowAtWrite = 1; }
            else { quick.ThrowAtRead = 1; }
            Assert.Throws<NotSupportedException>(() => SaveSteps.Click(f, NovelFlow.PauseTitle));
            Assert.That((f.Screen, f.InStory, f.StoryHash, f.TitleItems.Count), Is.EqualTo((FlowScreen.Title, false, 0u, 4)));
            Assert.That(f.TitleItems[NovelFlow.TitleContinue].Enabled, Is.EqualTo(where != "クイックを読む"));
            Assert.That(f.TitleItems[NovelFlow.TitleContinue].Detail, where == "クイックを読む" ? Does.StartWith("クイックセーブを読めませんでした") : Is.Empty);

            // 原因がなくなれば、読んだ分も書け、続きからも始められる
            f.SaveReadLog();
            var saved = SaveSteps.Decode(read.Content);
            Assert.That((saved.ReadCount, saved.EndingsReached), Is.EqualTo((f.ReadCount, 1)));
            SaveSteps.Key(f, InputButton.QuickLoad);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Reading));
        }

        [Test]
        public void ExceptionAtTheEndingStillShowsTheResult()
        {
            var read = new ProbeStore();
            var f = SaveSteps.NewFlow(new ProbeStore(), read);
            var pilot = new ChoicePilot(AppLab.Route("truth"));
            var thrown = 0;
            read.WriteThrows = true;
            for (int i = 0; i < 20 && f.Screen != FlowScreen.Result; i++)
            {
                try { pilot.RunToEnd(f); }
                catch (NotSupportedException) { thrown++; }
            }

            Assert.That((f.Screen, f.EndingName, f.EndingsReached), Is.EqualTo((FlowScreen.Result, "灯は戻る", 1)));
            Assert.That(thrown, Is.GreaterThan(0));
            read.WriteThrows = false;
            SaveSteps.Key(f, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(SaveSteps.Decode(read.Content).EndingsReached, Is.EqualTo(1), "失敗しても未保存の分を失わない");
        }

        [Test]
        public void ExceptionWhileRemakingReturnsToTheTitle([Values(true, false)] bool atRead)
        {
            var read = new ProbeStore(BrokenRead);
            var f = SaveSteps.NewFlow(new ProbeStore(), read);
            SaveSteps.Click(f, NovelFlow.TitleRemake);
            if (atRead) { read.ThrowAtRead = 1; }
            else { read.ThrowAtWrite = 1; }
            Assert.Throws<NotSupportedException>(() => SaveSteps.Click(f, NovelFlow.RemakeYes));
            Assert.That((f.Screen, read.Content), Is.EqualTo((FlowScreen.Title, BrokenRead)));
            f.SaveReadLog();
            Assert.That((read.Content, f.TitleItems.Count >= 4), Is.EqualTo((BrokenRead, true)), "許可は残らない");
        }

        [Test]
        public void QuitWorksEvenIfSavingThrows()
        {
            var read = new ProbeStore(BrokenRead);
            var f = SaveSteps.NewFlow(new ProbeStore(), read);
            read.ReadThrows = true;
            Assert.Throws<NotSupportedException>(() => SaveSteps.Click(f, NovelFlow.TitleQuit));
            Assert.That((f.QuitRequested, read.Content, read.WriteCalls), Is.EqualTo((true, BrokenRead, 0)));
        }

        [Test]
        public void RemakeDoubleClickNeitherRemakesNorStartsAStory()
        {
            var read = new ProbeStore(BrokenRead);
            var f = SaveSteps.NewFlow(new ProbeStore(), read);
            SaveSteps.Click(f, NovelFlow.TitleRemake);
            f.StepTicks(1);
            f.Click(NovelFlow.RemakeYes);
            f.StepTicks(1);
            Assert.That((f.Screen, read.WriteCalls), Is.EqualTo((FlowScreen.ReadLogConfirm, 0)));
            SaveSteps.Click(f, NovelFlow.RemakeCancel);
            f.StepTicks(1);
            f.Click(NovelFlow.TitleNew);
            f.Tap(InputButton.Confirm);
            f.StepTicks(1);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void VanishedReadLogSaysSo()
        {
            var read = new ProbeStore(SaveSteps.ReadAfter("bad")) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.Started(new ProbeStore(), read);
            read.ReadFailure = null;
            read.Content = null;
            SaveSteps.ToTitle(f);
            Assert.That(f.ReadLogFailure, Is.EqualTo("読めなかった記録が見つからなくなりました"));
            Assert.That(read.TryRead(out _, out _), Is.EqualTo(SaveReadStatus.Missing));
        }
    }
}
