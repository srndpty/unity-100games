using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;
using static Game.App.Tests.SaveSteps;

namespace Game.App.Tests
{
    /// <summary>既存のセーブの保護、新規開始・上書き・破棄の確認、保存できない世界の扱い、確認の前後の入力。</summary>
    public sealed class SaveProtectionTests
    {
        private static readonly string _a = World(7);
        private static readonly string _b = World(8);
        private static readonly string _almost = AlmostDone();

        private static List<FlowEvent> SaveEvents(VoxelFlow flow) =>
            new List<FlowEvent>(flow.TakeEvents()).FindAll(x => x is FlowEvent.Saved or FlowEvent.SaveFailed);

        // ---- 新規開始の確認 ----

        [Test]
        public void NewWorldOverAReadableSaveAsksAndCancelKeepsEverything()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewWorld);
            AssertAsking(flow);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.NewWorld));
            Assert.That(flow.ConfirmMessage.Contains("失うセーブ：0.0 秒", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            No(flow);
            Assert.That((flow.Screen, flow.Cursor, flow.Run, flow.Confirming), Is.EqualTo((FlowScreen.Title, 1, default(VoxelRun), ConfirmKind.None)));
            Assert.That((store.WriteCalls, store.DeleteCalls, store.Memory.Content), Is.EqualTo((0, 0, _a)));
            Pick(flow, Texts.Continue);
            Assert.That(flow.Run!.Seed, Is.EqualTo(7));
        }

        /// <summary>確かめて始めても、その場では書かない。次の保存は確かめずに書ける。やめた分のシードは飛ばさない。</summary>
        [Test]
        public void ConfirmedNewWorldWritesNothingUntilItIsSaved()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store, 42);
            Pick(flow, Texts.NewWorld);
            No(flow);
            Pick(flow, Texts.NewWorld);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run!.Seed, flow.SaveFailed), Is.EqualTo((FlowScreen.Play, 42, false)));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, _a)));
            Pause(flow, Texts.Save);
            Assert.That((flow.Screen, store.WriteCalls, store.Memory.Content), Is.EqualTo((FlowScreen.Paused, 1, Encode(flow.Run!))));
        }

        [Test]
        public void NewWorldStopsWhenTheSaveChangesDuringTheQuestion([Values("B", Broken, "消えた", Locked)] string now)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewWorld);
            var content = now == "B" ? _b : now == "消えた" ? null : now == Locked ? _a : now;
            store.Memory.Content = content;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            Yes(flow);
            Assert.That((flow.Screen, flow.Run, flow.Confirming), Is.EqualTo((FlowScreen.Title, default(VoxelRun), ConfirmKind.None)));
            Assert.That(flow.Notice.Contains(now == Locked ? "読めなくなりました" : "変わりました", StringComparison.Ordinal), Is.True, flow.Notice);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, content)));

            // 前の答えを流用しない：読めるセーブがあれば、改めて確かめる
            Pick(flow, Texts.NewWorld);
            Assert.That(flow.Screen, Is.EqualTo(now == "B" ? FlowScreen.Confirm : FlowScreen.Play));
        }

        /// <summary>確認の答えは、始めた後に現れた別のセーブには効かない。</summary>
        [TestCase(Broken)]
        [TestCase("B")]
        public void AnswerDoesNotCoverASaveFoundAfterALostRead(string later)
        {
            var store = new ProbeStore(_almost);
            var flow = NewFlow(store);
            store.Memory.ReadFailure = Locked;
            StartNew(flow);
            Assert.That(flow.SaveFailed, Is.True, "始めた時から保留を知らせる");
            store.Memory.ReadFailure = null;
            var content = store.Memory.Content = later == "B" ? _b : later;
            Assert.That(flow.SaveNow(), Is.False);
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((0, content)));
        }

        [Test]
        public void NewWorldFromTheResultAsksAboutTheWorldJustFinished()
        {
            var store = new ProbeStore(_almost);
            var flow = Finished(store);
            var finished = Encode(flow.Run!);
            Pick(flow, Texts.NewWorld);
            AssertAsking(flow);
            Assert.That(flow.ConfirmMessage.Contains("目標達成", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            No(flow);
            Assert.That((flow.Screen, flow.Cursor, store.Memory.Content), Is.EqualTo((FlowScreen.Result, 1, finished)));
            Pick(flow, Texts.NewWorld);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run!.Tick, store.Memory.Content), Is.EqualTo((FlowScreen.Play, 0L, finished)));
        }

        /// <summary>結果の画面で確かめている間に、今の世界を保存したファイルが別のセーブに替わった：それも確かめずに失わない。</summary>
        [TestCase("B")]
        [TestCase(Broken)]
        [TestCase(Locked)]
        public void ReplacedSaveIsProtectedFromTheResult(string now)
        {
            var store = new ProbeStore(_almost);
            var flow = Finished(store);
            Pick(flow, Texts.NewWorld);
            var content = store.Memory.Content = now == Locked ? _b : now == "B" ? _b : now;
            store.Memory.ReadFailure = now == Locked ? Locked : null;
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((FlowScreen.Result, true, true)));
            store.Memory.ReadFailure = null;
            Assert.That(flow.SaveNow(), Is.False);
            var writes = store.WriteCalls;
            foreach (var item in new[] { Texts.RetrySave, Texts.NewWorld, "タイトルへ" })
            {
                Pick(flow, item);
                Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite), item);
                No(flow);
            }

            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((writes, content)));
            Pick(flow, Texts.RetrySave);
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, flow.HasUnsaved), Is.EqualTo((FlowScreen.Result, false, false)));
            Assert.That(store.Memory.Content, Is.EqualTo(Encode(flow.Run!)));
        }

        /// <summary>入れ替わったセーブを確かめている間に、さらに替わったら書かない。</summary>
        [TestCase("A")]
        [TestCase(Broken)]
        [TestCase("消えた")]
        [TestCase(Locked)]
        public void ReplacedSaveIsCheckedAgainWhenAnswering(string later)
        {
            var store = new ProbeStore(_almost);
            var flow = Finished(store);
            Pick(flow, Texts.NewWorld);
            store.Memory.Content = _b;
            Yes(flow);
            Pick(flow, Texts.RetrySave);
            var writes = store.WriteCalls;
            var content = store.Memory.Content = later == "A" ? _a : later == "消えた" ? null : later == Locked ? _b : later;
            store.Memory.ReadFailure = later == Locked ? Locked : null;
            Yes(flow);
            Assert.That((flow.Screen, flow.SaveFailed, store.WriteCalls, store.Memory.Content), Is.EqualTo((FlowScreen.Result, true, writes, content)));
            store.Memory.ReadFailure = null;
            Pick(flow, Texts.RetrySave);
            Assert.That(flow.Screen, Is.EqualTo(later == "消えた" ? FlowScreen.Result : FlowScreen.Confirm));
            Assert.That(store.Memory.Content == content, Is.EqualTo(later != "消えた"));
        }

        // ---- 自動保存・手動保存 ----

        [Test]
        public void AutosaveIsHeldWithoutOpeningAQuestion([Values(Broken, Locked, "B", "消えた")] string now)
        {
            var store = new ProbeStore(now == Broken ? Broken : _almost);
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
            Pick(flow, Texts.SaveAndTitle);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Overwrite));
            No(flow);
            Assert.That((flow.Screen, store.Memory.Content), Is.EqualTo((FlowScreen.Paused, _a)));
            Pick(flow, Texts.SaveAndTitle);
            var expected = Encode(flow.Run!);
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
            store.Memory.Content = Content(asked);
            Pause(flow, Texts.Save);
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
            Assert.That((flow.Screen, store.WriteCalls, flow.SaveFailed), Is.EqualTo((FlowScreen.Paused, same ? 1 : 0, !same)));
            if (!same) { Assert.That(store.Memory.Content, Is.EqualTo(content)); }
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

        // ---- 失敗と復旧 ----

        /// <summary>結果の画面でのやり直しは、その時の世界を書く。項目が元に戻り、続けて押した決定は次の項目に当たらない。</summary>
        [Test]
        public void RetryOnTheResultWritesTheCurrentWorld()
        {
            var store = new ProbeStore(_almost);
            store.Memory.WriteFailure = "disk full";
            var flow = Finished(store);
            Assert.That(flow.Items, Is.EqualTo(new[] { "続けて建築する", Texts.NewWorld, "タイトルへ", Texts.RetrySave, Texts.LeaveWithoutSaving }));
            Pick(flow, "続けて建築する");
            Wait(flow, 50);
            Assert.That(flow.SaveMessage.Contains("disk full", StringComparison.Ordinal), Is.True, "期限のある案内が消えても理由は残る");
            Wait(flow, FlowSettings.TickRate * 5);
            Assert.That((flow.NoticeShown, flow.SaveMessage.Length > 0), Is.EqualTo((false, true)));
            store.Memory.WriteFailure = null;
            flow.TakeEvents();
            Pause(flow, Texts.Save);
            Assert.That(store.Memory.Content, Is.EqualTo(Encode(flow.Run!)));
            Assert.That((flow.SaveFailed, flow.HasUnsaved, flow.SaveMessage), Is.EqualTo((false, false, string.Empty)));
            Assert.That(flow.Items.Count, Is.EqualTo(3));
            Assert.That(SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.Saved }));
        }

        [TestCase("タイトルへ")]
        [TestCase(Texts.NewWorld)]
        public void FailedSaveNeverLeavesTheResult(string item)
        {
            var store = new ProbeStore(_almost);
            var flow = Continue(store);
            store.Memory.WriteFailure = "disk full";
            Achieve(flow);
            ToResult(flow);
            var run = flow.Run;
            Pick(flow, item);
            Assert.That((flow.Screen, flow.Run), Is.EqualTo((FlowScreen.Result, run)));
            Pick(flow, Texts.LeaveWithoutSaving);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Leave));
            Assert.That(flow.ConfirmMessage.Contains("掘った 1、置いた 0", StringComparison.Ordinal), Is.True, flow.ConfirmMessage);
            No(flow);
            Assert.That((flow.Screen, flow.Run), Is.EqualTo((FlowScreen.Result, run)));
            Pick(flow, Texts.LeaveWithoutSaving);
            Yes(flow);
            Assert.That((flow.Screen, flow.Run, store.Memory.Content), Is.EqualTo((FlowScreen.Title, default(VoxelRun), _almost)));
            Assert.That((flow.SaveFailed, flow.HasUnsaved, flow.SaveMessage), Is.EqualTo((false, false, string.Empty)));
        }

        [Test]
        public void RereadingNeverWritesOrReportsASave()
        {
            var store = new ProbeStore(_a);
            store.Memory.ReadFailure = Locked;
            var flow = NewFlow(store);
            Pick(flow, Texts.Reread);
            Assert.That((flow.HasSave, flow.Items[0]), Is.EqualTo((false, Texts.Reread)));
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
            Assert.That((flow.Screen, flow.Run, flow.HasSave), Is.EqualTo((FlowScreen.Title, default(VoxelRun), false)));
            Assert.That(flow.Notice, Is.EqualTo(now == "消えた" ? Texts.NoSave : Texts.StillUnreadable));
        }

        /// <summary>編集が多すぎて書けない世界でも、理由が残り、遊びも離れることもでき、編集を減らせば保存できる。</summary>
        [Test]
        public void TooManyEditsKeepTheWorldUntilTheyAreReduced()
        {
            var full = AlmostDone(42, SaveCodec.MaxEdits);
            var store = new ProbeStore(full);
            var flow = Continue(store);
            Achieve(flow);
            Assert.That(flow.Run!.Edits.Count, Is.EqualTo(SaveCodec.MaxEdits + 1));
            Assert.That((flow.SaveFailed, store.WriteCalls), Is.EqualTo((true, 0)));
            Assert.That(flow.SaveMessage.Contains("編集が多すぎて", StringComparison.Ordinal), Is.True);
            ToResult(flow);
            Pick(flow, "タイトルへ");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Pick(flow, "続けて建築する");
            Pause(flow, Texts.LeaveWithoutSaving);
            Yes(flow);
            Assert.That((flow.Screen, store.Memory.Content), Is.EqualTo((FlowScreen.Title, full)));
        }

        // ---- 未保存の判定 ----

        /// <summary>Tick での判定が、保存する文字列の比較といつも一致する（編集を元に戻す・視点だけ動かす・止めているだけも）。</summary>
        [Test]
        public void UnsavedMatchesTheEncodedContent()
        {
            var store = new ProbeStore();
            var flow = NewFlow(store);
            StartNew(flow);
            var kept = Encode(flow.Run!);
            void Check(bool unsaved, string when)
            {
                Assert.That(flow.HasUnsaved, Is.EqualTo(unsaved), when);
                Assert.That(Encode(flow.Run!) != kept, Is.EqualTo(unsaved), when);
            }

            Check(false, "始めた時");
            Wait(flow, 120);
            Check(true, "時間が進んだ");
            Pause(flow, Texts.Save);
            kept = Encode(flow.Run!);
            Check(false, "保存した");
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Up);
            Wait(flow, 60);
            Check(false, "止めている間・カーソル");
            Pick(flow, "つづける");
            LookDown(flow);
            var hash = flow.Run!.WorldHash();
            var edits = flow.Run.Edits.Count;
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Mine, true);
            flow.StepOneTick();
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Mine, false);
            Assert.That(flow.Run.MinedCount, Is.EqualTo(1));
            Assert.That((flow.Run.WorldHash() == hash, flow.Run.Edits.Count), Is.EqualTo((false, edits + 1)));
            Check(true, "掘った");
            Assert.That(flow.SaveNow(), Is.True);
            kept = Encode(flow.Run);
            Check(false, "自動で保存した");
            store.Memory.WriteFailure = "容量が足りません";
            flow.StepOneTick();
            Assert.That(flow.SaveNow(), Is.False);
            Check(true, "失敗では解除しない");
        }

        /// <summary>置いて掘り戻し、差分が元に戻っても、数と時間は変わっているので未保存のまま。</summary>
        [Test]
        public void UndoneEditIsStillUnsaved()
        {
            var store = new ProbeStore(_almost);
            var flow = Continue(store);
            Wait(flow, 60);
            flow.Look(flow.TimeOf(flow.Tick) + 0.001, 0, 250);
            flow.StepOneTick();
            Assert.That(flow.SaveNow(), Is.True);
            store.Memory.WriteFailure = "容量が足りません"; // 掘り戻すと目標がそろうので、達成の自動保存を止める
            var world = flow.Run!.WorldHash();
            Tap(flow, FlowKey.Place);
            Assert.That(flow.Run.WorldHash(), Is.Not.EqualTo(world), "置けた");
            Wait(flow, 20);
            Tap(flow, FlowKey.Mine);
            Assert.That((flow.Run.WorldHash(), flow.Run.Edits.Count), Is.EqualTo((world, 0)), "元の地形に戻った");
            Assert.That((flow.HasUnsaved, Encode(flow.Run) != store.Memory.Content), Is.EqualTo((true, true)));
        }

        /// <summary>保存の成功・失敗・保留のどれでも、同じ入力なら世界の動きが同じ。</summary>
        [Test]
        public void SaveResultsNeverChangeTheWorld()
        {
            var stores = new[] { new ProbeStore(_almost), new ProbeStore(_almost), new ProbeStore(_almost) };
            var flows = Array.ConvertAll(stores, Continue);
            stores[1].Memory.WriteFailure = "容量が足りません";
            void Same(string when)
            {
                foreach (var flow in flows)
                {
                    Assert.That((flow.Tick, flow.Screen, flow.Run!.StateHash()), Is.EqualTo((flows[0].Tick, flows[0].Screen, flows[0].Run!.StateHash())), when);
                }
            }

            // 3 つ目は、結果の画面で確かめている間にセーブが入れ替わったための保留
            foreach (var flow in flows)
            {
                Achieve(flow);
                ToResult(flow);
            }

            Same("結果");
            Assert.That((flows[0].SaveFailed, flows[1].SaveFailed), Is.EqualTo((false, true)));
            Pick(flows[2], Texts.NewWorld);
            stores[2].Memory.Content = _b;
            Yes(flows[2]);
            Assert.That(flows[2].SaveFailed, Is.True);
            Tap(flows[2], FlowKey.Up);
            var ticks = Math.Max(flows[0].Tick, flows[2].Tick);
            foreach (var flow in flows)
            {
                Wait(flow, (int)(ticks - flow.Tick));
                Assert.That(flow.Cursor, Is.Zero);
                Pick(flow, "続けて建築する");
            }

            for (var i = 0; i < 200; i++)
            {
                foreach (var flow in flows)
                {
                    var time = flow.TimeOf(flow.Tick) + 0.001;
                    if (i % 40 == 5) { flow.Key(time, FlowKey.Up, true); }
                    if (i % 40 == 25) { flow.Key(time, FlowKey.Up, false); }
                    if (i % 30 == 7) { flow.Key(time, FlowKey.Mine, true); flow.Key(time, FlowKey.Mine, false); }
                    if (i % 9 == 0) { flow.Look(time, i, 3); }
                    flow.StepOneTick();
                    if (i % 50 == 30) { flow.SaveNow(); }
                }

                Same($"{i}");
            }
        }

        // ---- 入力 ----

        /// <summary>同じ Tick の連打・続く Tick の連打・押したままのどれでも、確認の答えや次の項目に当たらない。</summary>
        [Test]
        public void MashingNeverAnswersAQuestion([Values(1, 3, 9, 25)] int gap, [Values(true, false)] bool click)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Down);
            for (var i = 0; i < 20; i++)
            {
                var time = flow.TimeOf(flow.Tick) + 0.001;
                for (var n = 0; n < 2; n++)
                {
                    if (click)
                    {
                        flow.Click(time, flow.ScreenVersion, 1);
                    }
                    else
                    {
                        flow.Key(time, n == 0 ? FlowKey.Confirm : FlowKey.Jump, true, 1 + n);
                        flow.Key(time, n == 0 ? FlowKey.Confirm : FlowKey.Jump, false, 1 + n);
                    }
                }

                Wait(flow, gap);
            }

            Assert.That((flow.Screen, flow.Confirming, flow.Cursor), Is.EqualTo((FlowScreen.Confirm, ConfirmKind.NewWorld, 0)));
            Wait(flow);
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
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
                    flow.Click(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 0);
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

        [Test]
        public void MashingAfterARetryDoesNotPickAnotherItem([Values(0, 1, 2, 3)] int row)
        {
            var store = new ProbeStore(_almost);
            store.Memory.WriteFailure = "disk full";
            var flow = Finished(store);
            Pick(flow, Texts.RetrySave);
            store.Memory.WriteFailure = null;
            Pick(flow, Texts.RetrySave);
            Assert.That((flow.SaveFailed, flow.Cursor), Is.EqualTo((false, 0)));
            for (var i = 0; i < 20; i++)
            {
                flow.Click(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, row);
                Tap(flow, FlowKey.Confirm);
                Wait(flow, 10);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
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

        /// <summary>確かめて始めた直後の連打では掘らないが、押し続けていても決まった間だけで、遊びを止め続けない。</summary>
        [Test]
        public void GuardEndsInPlayEvenWhileMashing()
        {
            var store = new ProbeStore(_almost);
            var flow = Finished(store);
            Pick(flow, Texts.NewWorld);
            Yes(flow);
            LookDown(flow);
            for (var i = 0; i < VoxelFlow.GuardTicks - 5; i++) { Tap(flow, FlowKey.Mine); }
            Assert.That(flow.Run!.MinedCount, Is.Zero);
            for (var i = 0; i < 60; i++) { Tap(flow, FlowKey.Mine); }
            Assert.That(flow.Run.MinedCount, Is.GreaterThan(0));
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
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, old, 0);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>前の画面を見て押したクリックと、フォーカスを失う前の入力は、確認に当たらない。</summary>
        [Test]
        public void StaleClicksAndLostFocusNeverAnswer()
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            var before = flow.ScreenVersion;
            Pick(flow, Texts.NewWorld);
            Wait(flow);
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, before, 1);
            flow.StepOneTick();
            AssertAsking(flow);
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Down, true);
            flow.FocusLost();
            Wait(flow);
            AssertAsking(flow);
            Tap(flow, FlowKey.Back);
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Title, 0)));
        }

        /// <summary>ふだんの保存・再開・一時停止には、受け付けない時間を入れない。</summary>
        [Test]
        public void OrdinaryMenusHaveNoDelay()
        {
            var flow = NewFlow(new ProbeStore());
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.SaveFailed, Is.False);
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
        public void BoundaryAnswers([Values] bool oldDirection, [Values] bool oldAnswer,
            [Values] bool together, [Values(0, 300)] int origin)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            flow.Start(origin);
            Pick(flow, Texts.NewWorld);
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
        public void BoundaryGuard([Values(0, 28, 29, 30, 31, 40)] int ticks,
            [Values] bool delayed, [Values] bool click)
        {
            var store = new ProbeStore(_a);
            var flow = NewFlow(store);
            Pick(flow, Texts.NewWorld);
            var at = flow.TimeOf(flow.Tick + ticks);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 1);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, false, 1);
            Wait(flow, delayed ? 45 : ticks);
            if (click) { flow.Click(at, flow.ScreenVersion, 1); }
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
            Pick(flow, Texts.NewWorld);
            var remaining = 29;
            if (path == "extend")
            {
                Wait(flow, 16);
                flow.Click(flow.TimeOf(flow.Tick), flow.ScreenVersion, 1);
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
            flow.Click(at, flow.ScreenVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(offset < 0 ? FlowScreen.Confirm : FlowScreen.Play));
        }

        [Test]
        public void BoundaryDirection([Values(-1, 0, 1)] int offset,
            [Values(0, 30, 60, 120)] int fps)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewWorld);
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
            Tap(flow, FlowKey.Up);
            flow.Key(flow.TimeOf(flow.Tick), FlowKey.Down, true, 1);
            flow.StepOneTick();
            Assert.That(flow.Cursor, Is.EqualTo(1));
        }

        [Test]
        public void BoundaryReentry([Values("click", "back", "direction", "between", "restart")] string path)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewWorld);
            Wait(flow);
            var old = flow.TimeOf(flow.Tick);
            Tap(flow, FlowKey.Back);
            Pick(flow, Texts.NewWorld);
            if (path == "click") { flow.Click(old, flow.ScreenVersion, 1); }
            if (path == "back") { flow.Key(old, FlowKey.Back, true, 2); }
            if (path == "direction") { flow.Key(old, FlowKey.Down, true, 1); }
            if (path == "between") { flow.Key(flow.TimeOf(flow.Tick - 1), FlowKey.Down, true, 1); }
            if (path == "restart")
            {
                flow.Key(1.01, FlowKey.Down, true, 1);
                flow.Start(1);
            }

            Wait(flow, 29);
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
            flow.Click(0.001, flow.ScreenVersion, 1);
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
        public void BoundaryDiscard()
        {
            var store = new ProbeStore(_almost);
            var flow = Continue(store);
            store.Memory.WriteFailure = "失敗";
            Achieve(flow);
            ToResult(flow);
            var progress = Encode(flow.Run!);
            var content = store.Memory.Content;
            var calls = store.WriteCalls;
            Pick(flow, Texts.LeaveWithoutSaving);
            Assert.That(flow.Confirming, Is.EqualTo(ConfirmKind.Leave));
            Wait(flow);
            flow.Key(0.001, FlowKey.Down, true, 1);
            flow.Key(0.001, FlowKey.Confirm, true, 2);
            flow.Click(0.001, flow.ScreenVersion, 1);
            Wait(flow, 60);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Confirm));
            Assert.That(flow.Cursor, Is.Zero);
            Assert.That(flow.HasUnsaved, Is.True);
            Assert.That(Encode(flow.Run!), Is.EqualTo(progress));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((calls, content)));
            Yes(flow);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That((store.WriteCalls, store.Memory.Content), Is.EqualTo((calls, content)));
        }

        [Test]
        public void BoundaryRestartClearsHeldAndPending()
        {
            var flow = NewFlow(new ProbeStore(_a));
            flow.Start(300);
            Pick(flow, Texts.NewWorld);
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
            Pick(flow, Texts.NewWorld);
            var old = flow.TimeOf(flow.Tick) - 0.002;
            Wait(flow, 12);
            if (click) { flow.Click(old, flow.ScreenVersion, 1); }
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
                Pick(game, Texts.NewWorld);
                Wait(game);
                Tap(game, FlowKey.Down);
                Tap(game, FlowKey.Confirm);
                Wait(game, 40);
            }

            var old = flow.TimeOf(flow.Tick - 42);
            flow.Look(old, 32, 17);
            flow.Wheel(old, 1);
            flow.Key(old, FlowKey.Mine, true, 1);
            Wait(flow, 4);
            Wait(control, 4);
            Assert.That(Encode(flow.Run!), Is.EqualTo(Encode(control.Run!)));
            Assert.That(flow.Run!.Selected, Is.EqualTo(control.Run!.Selected));
        }

        [Test]
        public void BoundaryAfterAnswer([Values(false, true)] bool delayed)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewWorld);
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
        public void BoundaryExactAnswer([Values(false, true)] bool early)
        {
            var flow = NewFlow(new ProbeStore(_a));
            Pick(flow, Texts.NewWorld);
            Wait(flow, 28);
            var at = flow.TimeOf(flow.Tick + 1);
            if (early) { flow.Click(at, flow.ScreenVersion, 1); }
            flow.StepOneTick();
            if (!early) { flow.Click(at, flow.ScreenVersion, 1); }
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void BoundaryPlayGuard([Values(false, true)] bool delayed)
        {
            var flow = NewFlow(new ProbeStore(_a));
            var control = NewFlow(new ProbeStore(_a));
            foreach (var game in new[] { flow, control })
            {
                Pick(game, Texts.NewWorld);
                Wait(game);
                Tap(game, FlowKey.Down);
                Tap(game, FlowKey.Confirm);
                if (delayed) { Wait(game, 40); }
            }

            var old = flow.TimeOf(flow.Tick - (delayed ? 40 : 0)) + 0.001;
            flow.Key(old, FlowKey.Jump, true, 1);
            Wait(flow, delayed ? 4 : 44);
            Wait(control, delayed ? 4 : 44);
            Assert.That(Encode(flow.Run!), Is.EqualTo(Encode(control.Run!)));
            Assert.That(flow.Run!.Selected, Is.EqualTo(control.Run!.Selected));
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
            var store = new SaveText.TestSupport.ProbeStore(SaveSteps.World(7));
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Wait(flow);
            flow.Click(flow.TimeOf(flow.Tick) + 0.001, flow.ScreenVersion, 1);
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
