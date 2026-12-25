using System;
using System.IO;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>
    /// 正常なセーブ A を失うと確かめて「最初から」を始めた後の、A の扱い。
    /// 同意が効くのは、確かめた A への最初の 1 回の書き込みだけ。失敗したら、次の自動保存は待ち、手動の保存で確かめ直す。
    /// </summary>
    public sealed class NewRunConsentTests
    {
        private const string Gone = "消えた";
        private const string ReadError = "読む例外";

        private static readonly string _a = Saved(true, false, false);
        private static readonly string _b = Saved(false, false, false, 1200);

        /// <summary>A を失うと確かめて始める。まだ何も書いていない。</summary>
        private static ContraptionFlow Begin(ProbeStore store)
        {
            var flow = NewFlow(store);
            Pick(flow, Texts.NewRun);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewRun));
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Edit, false, 0, _a)));
            return flow;
        }

        /// <summary>見本の機械を組んで、今の課題を達成する。達成した Tick に自動保存する。</summary>
        private static void Clear(ContraptionFlow flow)
        {
            var design = SampleDesigns.For(flow.Challenge);
            Wait(flow);
            for (var y = 0; y < Machine.Height; y++)
            {
                for (var x = 0; x < Machine.Width; x++)
                {
                    if (flow.Machine.At(x, y) == design.At(x, y)) { continue; }
                    if (design.At(x, y) != Part.Empty) { Place(flow, x, y, design.At(x, y)); }
                    else if (flow.Machine.At(x, y) != Part.Core) { Cell(flow, x, y, erase: true); }
                }
            }

            Solve(flow);
        }

        /// <summary>保存していない分を作る。</summary>
        private static void Edit(ContraptionFlow flow)
        {
            Wait(flow);
            Place(flow, 1, 5, flow.Machine.At(1, 5) == Part.Wood ? Part.Wheel : Part.Wood);
        }

        private static void Leave(ContraptionFlow flow) => LeaveGoal(flow);

        /// <summary>例外は、進行を止めずに呼び出し元へ伝わる。</summary>
        private static void Clear(ContraptionFlow flow, bool throws)
        {
            if (throws) { Assert.Throws<NotSupportedException>(() => Clear(flow)); }
            else { Clear(flow); }
        }

        private static void Change(ProbeStore store, string now)
        {
            store.ReadFailure = now == Locked ? Locked : null;
            store.ReadThrows = now == ReadError;
            store.Content = now == "B" ? _b : now == Broken ? Broken : now == Gone ? null : store.Content;
        }

        private static void Fix(ProbeStore store) =>
            (store.WriteFailure, store.WriteThrows, store.ReadFailure, store.ReadThrows) = (null, false, null, false);

        private static void FailWrites(ProbeStore store, string kind) =>
            (store.WriteFailure, store.WriteThrows) = (kind == "失敗" ? Full : null, kind == "例外");

        private static void AssertKept(ProbeStore store, ContraptionFlow flow, string? content, int writes, string when)
        {
            Assert.That((store.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((content, writes, 0)), when);
            Assert.That((flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((true, true)), when);
            Assert.That(flow.SaveMessage, Is.Not.Empty, when);
        }

        private static string Current(ContraptionFlow flow) => Encode(flow);

        /// <summary>一時停止を開く。開いた後は、保存しても進行が進まない。</summary>
        private static void OpenPause(ContraptionFlow flow)
        {
            Wait(flow);
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        // ---- 同意したとおりの保存 ----

        /// <summary>書く直前に 1 回だけ読んで A を確かめる。自分のセーブになった後は、今までどおり読まずに書く。</summary>
        [Test]
        public void TheFirstSave_ReplacesTheConfirmedSave()
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            var reads = store.ReadCalls;
            Clear(flow);
            Assert.That((flow.SaveFailed, store.ReadCalls - reads, store.WriteCalls, store.Content), Is.EqualTo((false, 1, 1, Current(flow))));
            Leave(flow);
            Clear(flow);
            Assert.That((flow.SaveFailed, store.ReadCalls - reads, store.WriteCalls, store.Content), Is.EqualTo((false, 1, 2, Current(flow))));
        }

        /// <summary>手動の最初の保存にも同じ同意が効く。確認は重ねない。</summary>
        [Test]
        public void TheFirstManualSave_DoesNotAskAgain()
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Edit(flow);
            Pause(flow, Texts.Save);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Paused, false, 1, Current(flow))));
        }

        // ---- 最初の保存に失敗した後 ----

        [Test]
        public void AfterAFailedFirstSave_TheNextAutoSaveWaitsForANewConfirmation(
            [Values("失敗", "例外")] string kind, [Values(true, false)] bool manual)
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            FailWrites(store, kind);
            if (manual)
            {
                Edit(flow);
                if (kind == "例外") { Assert.Throws<NotSupportedException>(() => Pause(flow, Texts.Save)); }
                else { Pause(flow, Texts.Save); }
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
                AssertKept(store, flow, _a, 1, "手動の保存に失敗");
                Fix(store);
                Pick(flow, Texts.Resume);
            }
            else
            {
                Clear(flow, kind == "例外");
                AssertKept(store, flow, _a, 1, "自動保存に失敗");
                Fix(store);
                Leave(flow);
            }

            Clear(flow);
            AssertKept(store, flow, _a, 1, "次の自動保存は保留");
            Assert.That(flow.SaveMessage.StartsWith(Texts.HeldByTheOldSave, StringComparison.Ordinal), Is.True, flow.SaveMessage);

            Leave(flow);
            OpenPause(flow);
            var current = Current(flow);
            Pick(flow, Texts.Save);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            Assert.That(flow.ConfirmMessage.Contains("失うセーブ", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((_a, 1)), "答えるまで書かない");
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Paused, false, 2, current)));

            var reads = store.ReadCalls;
            Pick(flow, Texts.Resume);
            Edit(flow);
            Assert.That((flow.SaveNow(), store.ReadCalls, store.Content), Is.EqualTo((true, reads, Current(flow))), "置き換えた後は、ふだんの保存に戻る");
        }

        /// <summary>同じ画面で手動の保存をやり直すと、書かずに確かめる。確かめた答えも 1 回だけ。</summary>
        [Test]
        public void EveryRetryNeedsItsOwnConfirmation()
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Edit(flow);
            Pause(flow, Texts.Save);
            for (var writes = 1; writes < 4; writes++)
            {
                AssertKept(store, flow, _a, writes, $"{writes} 回目の失敗");
                Pick(flow, Texts.Save);
                Assert.That((flow.Confirming, store.WriteCalls), Is.EqualTo((ConfirmKind.Overwrite, writes)));
                Yes(flow);
            }

            Fix(store);
            Assert.That(flow.SaveNow(), Is.False);
            AssertKept(store, flow, _a, 4, "失敗した許可を、次の自動保存に使わない");
        }

        /// <summary>書けたのに例外になった。中身が同意した A と違うので、自分が書いた物でも確かめ直す。何も失わない。</summary>
        [Test]
        public void AWriteThatLandedButThrew_IsConfirmedAgain()
        {
            var store = new ProbeStore(_a) { AfterWrite = () => throw new NotSupportedException("書けた後") };
            var flow = Begin(store);
            Clear(flow, throws: true);
            var landed = Current(flow);
            AssertKept(store, flow, landed, 1, "書けた後の例外");
            Leave(flow);
            Clear(flow);
            AssertKept(store, flow, landed, 1, "次の自動保存は保留");
            Leave(flow);
            OpenPause(flow);
            var current = Current(flow);
            Pick(flow, Texts.Save);
            Yes(flow);
            Assert.That((flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((false, 2, current)));
        }

        // ---- A が別の物に変わった ----

        [Test]
        public void ASaveThatIsNotTheConfirmedOne_IsNeverReplaced(
            [Values("B", Broken, Locked, ReadError)] string now,
            [Values("最初の保存の前", "失敗した後", "例外の後")] string when,
            [Values(true, false)] bool manual)
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Edit(flow);
            var writes = 0;
            if (when != "最初の保存の前")
            {
                FailWrites(store, when == "失敗した後" ? "失敗" : "例外");
                if (when == "失敗した後") { Assert.That(flow.SaveNow(), Is.False); }
                else { Assert.Throws<NotSupportedException>(() => flow.SaveNow()); }
                Fix(store);
                writes = 1;
            }

            Change(store, now);
            var content = store.Content;
            if (manual) { OpenPause(flow); }
            var current = Current(flow);
            void Save()
            {
                if (manual) { Pause(flow, Texts.Save); }
                else { Assert.That(flow.SaveNow(), Is.False); }
            }

            if (now == ReadError) { Assert.Throws<NotSupportedException>(Save); }
            else { Save(); }
            AssertKept(store, flow, content, writes, now);
            Assert.That(Current(flow), Is.EqualTo(current), "今の進行は変わらない");
            Assert.That(flow.Confirming, Is.EqualTo(manual && now is "B" or Broken ? ConfirmKind.Overwrite : ConfirmKind.None));

            // 読めるようになっても、続けて呼んでも、確かめるまでは書かない
            Fix(store);
            if (flow.Screen == FlowScreen.Confirm) { No(flow); }
            for (var i = 0; i < 3; i++) { Assert.That(flow.SaveNow(), Is.False); }
            AssertKept(store, flow, content, writes, now + "の後");
        }

        /// <summary>A が消えていれば失う物がないので、始めた進行をそのまま保存する。</summary>
        [Test]
        public void WhenTheConfirmedSaveIsGone_NothingIsLostByWriting([Values(true, false)] bool failedBefore)
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Edit(flow);
            if (failedBefore)
            {
                store.WriteFailure = Full;
                Assert.That(flow.SaveNow(), Is.False);
                Fix(store);
            }

            store.Content = null;
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That(store.Content, Is.EqualTo(Current(flow)));
        }

        /// <summary>消えた・壊れた・読めないのを見た後に A か B が戻っても、始めたときの同意は使わない。</summary>
        [Test]
        public void ASaveThatComesBack_NeedsANewConfirmation([Values(Broken, Gone, Locked)] string seen, [Values("A", "B")] string back)
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Edit(flow);
            store.WriteFailure = Full;
            Change(store, seen);
            Assert.That(flow.SaveNow(), Is.False);
            var writes = store.WriteCalls;
            Fix(store);
            store.Content = back == "A" ? _a : _b;
            Assert.That(flow.SaveNow(), Is.False);
            AssertKept(store, flow, back == "A" ? _a : _b, writes, back);
            Pause(flow, Texts.Save);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
        }

        // ---- 確かめ直し ----

        [Test]
        public void ACancelledConfirmation_LeavesNoPermission([Values("やめる", "Esc", "フォーカス喪失の後に Esc")] string how)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Edit(flow);
            Pause(flow, Texts.Save);
            Fix(store);
            Pick(flow, Texts.SaveAndTitle);
            AssertAsking(flow);
            var (reads, current) = (store.ReadCalls, Current(flow));
            Assert.That((flow.SaveNow(), store.ReadCalls), Is.EqualTo((false, reads)), "確認の間は読み書きしない");
            if (how.StartsWith("フォーカス", StringComparison.Ordinal))
            {
                flow.FocusLost();
                AssertAsking(flow);
            }

            if (how == "やめる") { No(flow); }
            else
            {
                Wait(flow);
                Tap(flow, FlowKey.Back);
            }

            Assert.That((flow.Screen, flow.Confirming, Current(flow)), Is.EqualTo((FlowScreen.Paused, ConfirmKind.None, current)));
            Assert.That(flow.SaveNow(), Is.False);
            AssertKept(store, flow, _a, 1, how);
        }

        [Test]
        public void TheSaveChangedWhileAsking_IsNotReplaced([Values("B", Broken, Gone, Locked, ReadError)] string now)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Edit(flow);
            Pause(flow, Texts.Save);
            Fix(store);
            Pick(flow, Texts.SaveAndTitle);
            Change(store, now);
            var content = store.Content;
            if (now == ReadError) { Assert.Throws<NotSupportedException>(() => Yes(flow)); }
            else { Yes(flow); }
            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((FlowScreen.Paused, ConfirmKind.None)), "タイトルへ抜けない");
            AssertKept(store, flow, content, 1, now);
            Fix(store);
            if (now == Gone) { return; }
            Assert.That(flow.SaveNow(), Is.False);
            AssertKept(store, flow, content, 1, "答えは使い捨て");

            // 今あるセーブを改めて確かめれば書ける
            Pick(flow, Texts.Save);
            Yes(flow);
            Assert.That((flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((false, 2, Current(flow))));
        }

        /// <summary>確認の書き込みに失敗したら、タイトルへ抜けず、進行も失わない。</summary>
        [Test]
        public void AFailedConfirmedWrite_StaysWithTheRun([Values("失敗", "例外")] string kind)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Edit(flow);
            Pause(flow, Texts.Save);
            Pick(flow, Texts.SaveAndTitle);
            FailWrites(store, kind);
            var current = Current(flow);
            if (kind == "例外") { Assert.Throws<NotSupportedException>(() => Yes(flow)); }
            else { Yes(flow); }
            Assert.That((flow.Screen, Current(flow)), Is.EqualTo((FlowScreen.Paused, current)));
            AssertKept(store, flow, _a, 2, kind);
            Fix(store);
            Pick(flow, Texts.SaveAndTitle);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.Content), Is.EqualTo((FlowScreen.Title, false, current)));
        }

        /// <summary>保存の連打は、開いた確認の答えにならない。</summary>
        [Test]
        public void MashingTheRetry_NeverAnswersTheConfirmation([Values(1, 3, 9, 25)] int gap)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Edit(flow);
            Pause(flow, Texts.Save);
            Fix(store);
            Wait(flow);
            for (var i = 0; i < 20; i++)
            {
                Press(flow, FlowKey.Confirm);
                Press(flow, FlowKey.Down);
                Press(flow, FlowKey.Confirm, 0.002);
                Wait(flow, gap);
            }

            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.Overwrite)));
            Assert.That((store.WriteCalls, store.Content), Is.EqualTo((1, _a)));
        }

        // ---- 別の周回 ----

        /// <summary>一度も保存できなかった周回の「もう一度」は、A を失う同意を引き継がず、始めた時から保留を知らせる。</summary>
        [Test]
        public void ARestart_DoesNotInheritThePermission()
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            for (var i = 0; i < 3; i++)
            {
                Clear(flow);
                Leave(flow);
            }

            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Result, 1)));
            Fix(store);
            Pick(flow, Texts.PlayAgain);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Restart));
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Edit, true)));
            Assert.That(flow.SaveMessage.StartsWith(Texts.HeldByTheOldSave, StringComparison.Ordinal), Is.True, flow.SaveMessage);
            Clear(flow);
            AssertKept(store, flow, _a, 1, "次の周回の自動保存");
        }

        /// <summary>保存できた周回の「もう一度」は今までどおり：次の保存は、前の周回の自分のセーブを確かめずに置き換える。</summary>
        [Test]
        public void ARestartOfASavedRun_ReplacesItsOwnSave()
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            for (var i = 0; i < 3; i++)
            {
                Clear(flow);
                Leave(flow);
            }

            var reads = store.ReadCalls;
            Pick(flow, Texts.PlayAgain);
            Assert.That((flow.Screen, flow.SaveFailed), Is.EqualTo((FlowScreen.Edit, false)));
            Clear(flow);
            Assert.That((flow.SaveFailed, store.ReadCalls, store.WriteCalls, store.Content), Is.EqualTo((false, reads, 4, Current(flow))));
        }

        [Test]
        public void TheTitle_ForgetsThePermission([Values(true, false)] bool again)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Edit(flow);
            Pause(flow, Texts.Save);
            Fix(store);
            Pick(flow, Texts.LeaveWithoutSaving);
            Yes(flow);
            Assert.That((flow.Screen, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Title, 1, _a)));
            if (again)
            {
                Pick(flow, Texts.NewRun);
                Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewRun), "改めて確かめる");
                Yes(flow);
            }
            else
            {
                Pick(flow, Texts.Continue);
            }

            // 確かめ直した・引き継いだので、次の保存は待たない
            Edit(flow);
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That((store.WriteCalls, store.Content), Is.EqualTo((2, Current(flow))));
        }

        // ---- 進行と実ファイル ----

        /// <summary>保存の成否は、進行の中身を変えない（保存できないとメニューの項目が増えるので、メニューの Tick は比べない）。</summary>
        [Test]
        public void TheOutcomeOfTheSave_NeverChangesTheRun([Values("失敗", "例外", "B", Locked, ReadError)] string kind)
        {
            string Play(string? trouble)
            {
                var store = new ProbeStore(_a);
                var flow = Begin(store);
                var trace = "";
                for (var i = 0; i < 3; i++)
                {
                    if (trouble is "失敗" or "例外") { FailWrites(store, trouble); }
                    else if (trouble != null) { Change(store, trouble); }
                    Clear(flow, trouble is ReadError || (trouble == "例外" && i == 0));
                    Leave(flow);
                    trace += $"{flow.Screen} {Current(flow)}\n";
                }

                return trace;
            }

            Assert.That(Play(kind), Is.EqualTo(Play(null)));
        }

        /// <summary>専用の一時フォルダの実ファイルでも、入れ替わったセーブと読めないセーブを 1 バイトも変えない。</summary>
        [Test]
        public void RealFile_KeepsTheOtherSave([Values(true, false)] bool locked)
        {
            var folder = Path.Combine(Path.GetTempPath(), "f25-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path = Path.Combine(folder, "save.txt");
                File.WriteAllText(path, _a);
                var flow = NewFlow(new FileSaveStore(path));
                Pick(flow, Texts.NewRun);
                Yes(flow);
                Edit(flow);
                if (!locked) { File.WriteAllText(path, _b); }
                var bytes = File.ReadAllBytes(path);
                using (locked ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None) : null)
                {
                    Assert.That(flow.SaveNow(), Is.False);
                }

                Assert.That(flow.SaveNow(), Is.False);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
                Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(1), "一時ファイルを残さない");
                Pause(flow, Texts.Save);
                Yes(flow);
                Assert.That(File.ReadAllText(path), Is.EqualTo(Current(flow)));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
