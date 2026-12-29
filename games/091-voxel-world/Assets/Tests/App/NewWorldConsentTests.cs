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
    /// 正常なセーブ A を失うと確かめて新しい世界を始めた後の、A の扱い。
    /// 同意が効くのは、確かめた A への最初の 1 回の保存だけ。失敗したら、次の自動保存は待ち、手動の保存で確かめ直す。
    /// </summary>
    public sealed class NewWorldConsentTests
    {
        private const string Gone = "消えた";
        private const string ReadError = "読む例外";
        private const string Full = "容量が足りません";

        private static readonly string _a = World(7);
        private static readonly string _b = World(8);
        private static readonly string _almost = AlmostDone();

        /// <summary>A を失うと確かめて始める。まだ何も書いていない。</summary>
        private static VoxelFlow Begin(ProbeStore store)
        {
            var flow = NewFlow(store);
            Pick(flow, Texts.NewWorld);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewWorld));
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Play, false, 0, _a)));
            return flow;
        }

        /// <summary>
        /// 今の世界を目標の直前まで進んだ物に差し替え、最後の 1 手を実際の入力で行う。達成した Tick に自動保存する。
        /// 新しい世界から達成まで遊ぶ通しは <see cref="PilotTests"/> が見る。保存の守りは世界の中身を見ないので、ここでは途中を省く。
        /// </summary>
        private static void Clear(VoxelFlow flow)
        {
            Wait(flow);
            Assert.That(SaveCodec.TryDecode(_almost, new VoxelConfig(), out var run, out var error), Is.True, error);
            typeof(VoxelFlow).GetProperty(nameof(VoxelFlow.Run))!.SetValue(flow, run);
            LookDown(flow);
            Achieve(flow);
        }

        /// <summary>例外は、進行を止めずに呼び出し元へ伝わる。</summary>
        private static void Clear(VoxelFlow flow, bool throws)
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

        private static void AssertKept(ProbeStore store, VoxelFlow flow, string? content, int writes, string when)
        {
            Assert.That((store.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((content, writes, 0)), when);
            Assert.That((flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((true, true)), when);
            Assert.That(flow.SaveMessage, Is.Not.Empty, when);
        }

        private static string Current(VoxelFlow flow) => Encode(flow.Run!);

        /// <summary>一時停止を開く。開いた後は、保存しても世界が進まない。</summary>
        private static void OpenPause(VoxelFlow flow)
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
            flow.StepOneTick();
            Assert.That((flow.SaveNow(), store.ReadCalls - reads, store.WriteCalls, store.Content), Is.EqualTo((true, 1, 2, Current(flow))));
        }

        /// <summary>手動の最初の保存にも同じ同意が効く。確認は重ねない。</summary>
        [Test]
        public void TheFirstManualSave_DoesNotAskAgain()
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Pause(flow, Texts.Save);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Paused, false, 1, Current(flow))));
        }

        // ---- 最初の保存に失敗した後 ----

        /// <summary>手動か達成の保存に失敗した後、次の達成か自動保存は待ち、確かめ直せば書ける。</summary>
        [Test]
        public void AfterAFailedFirstSave_TheNextAutoSaveWaitsForANewConfirmation(
            [Values("失敗", "例外")] string kind, [Values(true, false)] bool manual)
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            FailWrites(store, kind);
            if (manual)
            {
                if (kind == "例外") { Assert.Throws<NotSupportedException>(() => Pause(flow, Texts.Save)); }
                else { Pause(flow, Texts.Save); }
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
                AssertKept(store, flow, _a, 1, "手動の保存に失敗");
                Fix(store);
                Pick(flow, "つづける");
                Clear(flow);
            }
            else
            {
                Clear(flow, kind == "例外");
                AssertKept(store, flow, _a, 1, "自動保存に失敗");
                Fix(store);
                Assert.That(flow.SaveNow(), Is.False);
            }

            AssertKept(store, flow, _a, 1, "次の自動保存は保留");
            Assert.That(flow.SaveMessage, Is.EqualTo(Texts.HeldForExistingSave));

            OpenPause(flow);
            var current = Current(flow);
            Pick(flow, Texts.Save);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((_a, 1)), "答えるまで書かない");
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Paused, false, 2, current)));

            var reads = store.ReadCalls;
            Pick(flow, "つづける");
            Assert.That((flow.SaveNow(), store.ReadCalls, store.Content), Is.EqualTo((true, reads, Current(flow))), "置き換えた後は、ふだんの保存に戻る");
        }

        /// <summary>同じ画面で手動の保存をやり直すと、書かずに確かめる。確かめた答えも 1 回だけ。</summary>
        [Test]
        public void EveryRetryNeedsItsOwnConfirmation()
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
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
            Wait(flow);
            Assert.That(flow.SaveNow(), Is.False);
            AssertKept(store, flow, landed, 1, "次の自動保存は保留");
            ToResult(flow);
            var current = Current(flow);
            Pick(flow, Texts.RetrySave);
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
            Wait(flow);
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
            Assert.That(Current(flow), Is.EqualTo(current), "今の世界は変わらない");
            Assert.That(flow.Confirming, Is.EqualTo(manual && now is "B" or Broken ? ConfirmKind.Overwrite : ConfirmKind.None));

            // 読めるようになっても、続けて呼んでも、確かめるまでは書かない
            Fix(store);
            if (flow.Screen == FlowScreen.Confirm) { No(flow); }
            for (var i = 0; i < 3; i++) { Assert.That(flow.SaveNow(), Is.False); }
            AssertKept(store, flow, content, writes, now + "の後");
        }

        /// <summary>A が消えていれば失う物がないので、始めた世界をそのまま保存する。</summary>
        [Test]
        public void WhenTheConfirmedSaveIsGone_NothingIsLostByWriting([Values(true, false)] bool failedBefore)
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Wait(flow);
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
            Wait(flow);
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

        /// <summary>確認の書き込みに失敗したら、タイトルへ抜けず、世界も失わない。</summary>
        [Test]
        public void AFailedConfirmedWrite_StaysWithTheWorld([Values("失敗", "例外")] string kind)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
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

        /// <summary>保存の連打（同じフレームの決定 → 下 → 決定）は、開いた確認の答えにならない。</summary>
        [Test]
        public void MashingTheRetry_NeverAnswersTheConfirmation([Values(1, 3, 9, 25)] int gap)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Pause(flow, Texts.Save);
            Fix(store);
            Wait(flow);
            for (var i = 0; i < 20; i++)
            {
                var time = flow.TimeOf(flow.Tick) + 0.001;
                foreach (var key in new[] { FlowKey.Confirm, FlowKey.Down, FlowKey.Confirm })
                {
                    flow.Key(time, key, true);
                    flow.Key(time, key, false);
                }

                Wait(flow, gap);
            }

            Assert.That((flow.Screen, flow.Confirming), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.Overwrite)));
            Assert.That((store.WriteCalls, store.Content), Is.EqualTo((1, _a)));
        }

        /// <summary>確認が開く前の画面を見て押したクリックは、いつ届いても「置き換える」にならない。</summary>
        [Test]
        public void AClickMadeBeforeTheQuestion_DoesNotAnswerIt()
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Pause(flow, Texts.Save);
            Fix(store);
            var version = flow.ScreenVersion;
            Pick(flow, Texts.Save);
            AssertAsking(flow);
            Wait(flow);
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, version, 1);
            flow.StepOneTick();
            AssertAsking(flow);
            AssertKept(store, flow, _a, 1, "古いクリック");
        }

        // ---- 別の世界 ----

        /// <summary>一度も保存できなかった世界の結果から次へ進むには、A を確かめて今の世界を書く。次の世界の同意は、その書いた物への 1 回。</summary>
        [Test]
        public void TheNextWorldAfterAnUnsavedOne_AsksAgain([Values(true, false)] bool replaced)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Clear(flow);
            ToResult(flow);
            AssertKept(store, flow, _a, 1, "達成の保存に失敗");
            Fix(store);
            var finished = Current(flow);
            Pick(flow, Texts.NewWorld);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            No(flow);
            Assert.That((flow.Screen, Current(flow)), Is.EqualTo((FlowScreen.Result, finished)));
            AssertKept(store, flow, _a, 1, "やめた");
            Pick(flow, Texts.NewWorld);
            Yes(flow);
            Assert.That((flow.Confirming, store.WriteCalls, store.Content), Is.EqualTo((ConfirmKind.NewWorld, 2, finished)));
            Yes(flow);
            NextWorld(store, flow, finished, 2, replaced);
        }

        /// <summary>保存できた世界の結果から始めた次の世界も、確かめたセーブへの 1 回だけ。</summary>
        [Test]
        public void TheNextWorldAfterASavedOne_ReplacesOnlyTheConfirmedSave([Values(true, false)] bool replaced)
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Clear(flow);
            ToResult(flow);
            var finished = Current(flow);
            Pick(flow, Texts.NewWorld);
            Assert.That((flow.Confirming, store.WriteCalls, store.Content), Is.EqualTo((ConfirmKind.NewWorld, 2, finished)));
            Yes(flow);
            NextWorld(store, flow, finished, 2, replaced);
        }

        private static void NextWorld(ProbeStore store, VoxelFlow flow, string finished, int writes, bool replaced)
        {
            Assert.That((flow.Screen, flow.SaveFailed, store.Content), Is.EqualTo((FlowScreen.Play, false, finished)));
            if (replaced) { store.Content = _b; }
            Clear(flow);
            if (replaced)
            {
                AssertKept(store, flow, _b, writes, "入れ替わったセーブ");
                return;
            }

            Assert.That((flow.SaveFailed, store.WriteCalls, store.Content), Is.EqualTo((false, writes + 1, Current(flow))));
        }

        /// <summary>結果の画面で気づいた別のセーブ B は、今までどおり、確かめるまで自動でも手動でも置き換えない。</summary>
        [Test]
        public void ASaveFoundOnTheResultScreen_StaysGuarded()
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Clear(flow);
            ToResult(flow);
            Pick(flow, Texts.NewWorld);
            store.Content = _b;
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            AssertKept(store, flow, _b, 2, "気づいた時");
            Pick(flow, "続けて建築する");
            Assert.That(flow.SaveNow(), Is.False);
            AssertKept(store, flow, _b, 2, "続けて遊んだ後の自動保存");
            store.Content = _a;
            Assert.That(flow.SaveNow(), Is.False);
            AssertKept(store, flow, _a, 2, "また替わった");
        }

        [Test]
        public void TheTitle_ForgetsThePermission([Values(true, false)] bool again)
        {
            var store = new ProbeStore(_a) { WriteFailure = Full };
            var flow = Begin(store);
            Pause(flow, Texts.Save);
            Fix(store);
            Pick(flow, Texts.LeaveWithoutSaving);
            Yes(flow);
            Assert.That((flow.Screen, store.WriteCalls, store.Content), Is.EqualTo((FlowScreen.Title, 1, _a)));
            if (again)
            {
                Pick(flow, Texts.NewWorld);
                Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewWorld), "改めて確かめる");
                Yes(flow);
            }
            else
            {
                Pick(flow, Texts.Continue);
            }

            // 確かめ直した・引き継いだので、次の保存は待たない
            Wait(flow);
            Assert.That(flow.SaveNow(), Is.True);
            Assert.That((store.WriteCalls, store.Content), Is.EqualTo((2, Current(flow))));
        }

        // ---- 091 だけの条件：編集が多すぎる世界 ----

        /// <summary>編集が多すぎて書けなかった保存も、同意の 1 回に数える。編集を減らしても、自動保存は確かめるまで待つ。</summary>
        [Test]
        public void AWorldTooLargeToSave_SpendsThePermission()
        {
            var store = new ProbeStore(_a);
            var flow = Begin(store);
            Wait(flow);
            Assert.That(SaveCodec.TryDecode(AlmostDone(42, SaveCodec.MaxEdits), new VoxelConfig(), out var run, out var error), Is.True, error);
            var fresh = flow.Run;
            var property = typeof(VoxelFlow).GetProperty(nameof(VoxelFlow.Run))!;
            property.SetValue(flow, run);
            LookDown(flow);
            Achieve(flow);
            Assert.That((flow.SaveFailed, store.ReadCalls, store.WriteCalls), Is.EqualTo((true, 3, 0)), flow.SaveMessage);
            property.SetValue(flow, fresh);
            Assert.That(flow.SaveNow(), Is.False);
            AssertKept(store, flow, _a, 0, "書けるようになった後の自動保存");
        }

        // ---- 進行と実ファイル ----

        /// <summary>保存の成否は、世界の中身と画面の進みを変えない。</summary>
        [Test]
        public void TheOutcomeOfTheSave_NeverChangesTheWorld([Values("失敗", "例外", "B", Locked, ReadError)] string kind)
        {
            string Play(string? trouble)
            {
                var store = new ProbeStore(_a);
                var flow = Begin(store);
                if (trouble is "失敗" or "例外") { FailWrites(store, trouble); }
                else if (trouble != null) { Change(store, trouble); }
                Clear(flow, trouble is "例外" or ReadError);
                var trace = "";
                for (var i = 0; i < 80; i++)
                {
                    trace += $"{flow.Tick} {flow.Screen} {flow.Run!.StateHash()}\n";
                    flow.StepOneTick();
                }

                return trace + Current(flow);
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
                Pick(flow, Texts.NewWorld);
                Yes(flow);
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

        [Test]
        public void AnswerCompletionOrder([Values("same", "several", "split", "beforeEsc", "afterEsc",
            "equalDown", "equalEscFirst", "equalClickFirst", "direction", "reopen")] string path)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewWorld);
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
            void Answer() => flow.Click(up, version, 1, down);
            if (path == "equalClickFirst") { Answer(); }
            var key = path == "direction" ? FlowKey.Down : FlowKey.Back;
            flow.Key(esc, key, true);
            flow.Key(esc, key, false);
            if (path is "split" or "reopen") { Wait(flow); }
            if (path == "reopen") { Pick(flow, Texts.NewWorld); Wait(flow); }
            if (path != "equalClickFirst") { Answer(); }
            flow.Advance(flow.TimeOf(flow.Tick + 5) + .0001);
            var screen = flow.Screen;
            Assert.That(store.WriteCalls, Is.Zero);
            Wait(flow);
            // 誤承認でも直後には書かない。最初の自動保存と再読込まで追う。
            if (screen == FlowScreen.Play) { Clear(flow); }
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
            Pick(flow, Texts.NewWorld);
            if (extend)
            {
                Wait(flow, 16);
                flow.Click(flow.TimeOf(flow.Tick), flow.ScreenVersion, 1);
                flow.StepOneTick();
            }

            Wait(flow, 28);
            var deadline = flow.TimeOf(flow.Tick + 1);
            var down = deadline + (offset * .0001);
            var up = finishAtDeadline ? Math.Max(deadline, down) : deadline + .002;
            flow.Click(up, flow.ScreenVersion, 1, down);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            flow.StepOneTick();
            if (offset < 0)
            {
                Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
                var now = flow.TimeOf(flow.Tick);
                flow.Click(now, flow.ScreenVersion, 1, now);
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void AnswerIsNotAppliedBeforeRelease()
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewWorld);
            Wait(flow);
            var down = flow.TimeOf(flow.Tick);
            flow.Click(flow.TimeOf(flow.Tick + 2) + .001, flow.ScreenVersion, 1, down);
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
            flow.Click(t + .001, flow.ScreenVersion, 1);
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
            Pick(flow, Texts.NewWorld);
            Wait(flow);
            var at = flow.TimeOf(flow.Tick);
            flow.Click(at, old, 1, at);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
        }

        [TestCase(FlowKey.Back, 12)]
        [TestCase(FlowKey.Confirm, 10)]
        public void StaleKeyDoesNotBlockAnotherKeyboard(FlowKey key, int slot)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            if (key == FlowKey.Confirm) { Tap(flow, FlowKey.Down); }
            var t = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(t, key, true, slot, 1);
            if (key == FlowKey.Back) { flow.Click(t, flow.ScreenVersion, 1); }
            Wait(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            var at = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(at, key, true, slot, 2);
            flow.Click(at, flow.ScreenVersion, 1, at);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Content), Is.EqualTo((0, 0, _a)));
        }

        [TestCase(1, 3)]
        [TestCase(2, 3)]
        [TestCase(1, 2)]
        public void OnlyLastReleaseStopsRepeat(int release, int secondSlot)
        {
            var flow = NewFlow(new ProbeStore(_a));
            var t = flow.TimeOf(flow.Tick) + 0.001;
            var second = secondSlot == 3 ? 2 : 1;
            flow.Key(t, FlowKey.Down, true, 3, 1);
            flow.Key(t, FlowKey.Down, true, 3, 1);
            flow.Key(t, FlowKey.Down, true, secondSlot, second);
            flow.Key(t, FlowKey.Down, false, release == 1 ? 3 : secondSlot, release);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Wait(flow, flow.Settings.RepeatDelayTicks);
            Assert.That(flow.Cursor, Is.EqualTo(2));
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, false, release == 1 ? secondSlot : 3, release == 1 ? second : 1);
            Tap(flow, FlowKey.Up);
            Wait(flow, flow.Settings.RepeatIntervalTicks);
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void OldConnectionCannotReleaseNewKey()
        {
            var flow = NewFlow(new ProbeStore(_a));
            flow.Key(0, FlowKey.Down, true, 3, 1);
            flow.Key(0.002, FlowKey.Down, false, 3, 1);
            flow.Key(0.001, FlowKey.Down, true, 3, 2);
            flow.Key(0.003, FlowKey.Down, true, 3, 2);
            Wait(flow, 1);
            Assert.That(flow.Cursor, Is.EqualTo(1));
            Wait(flow, flow.Settings.RepeatDelayTicks);
            Assert.That(flow.Cursor, Is.EqualTo(2));
        }
    }
}
