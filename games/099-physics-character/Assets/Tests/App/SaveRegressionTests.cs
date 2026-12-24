using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>TallySave へ移す前のコードで確かめた場面。移行前に落ちたものと、移行前から正しかったものを分ける。</summary>
    public sealed class SaveRegressionTests
    {
        // ---- 移行前から正しかった動き（移行で壊さない） ----

        [Test]
        public void KeptUnreadableRecordIsNotOverwrittenByClears()
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            store.Memory.ReadFailure = "ロック中";
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Clear(flow, 4000);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(3000, 7)));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((4000L, 2)));
        }

        /// <summary>復旧した時に回数を 1 回だけ足し、速い方のタイムを残す（既存が速い・新しい方が速い）。</summary>
        [TestCase(3000, 3000)]
        [TestCase(4500, 4000)]
        public void KeptRecoveryAddsOnceAndKeepsTheFasterTime(int stored, int best)
        {
            var store = new ProbeStore(SaveSteps.Saved(stored, 7));
            store.Memory.ReadFailure = "ロック中";
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Clear(flow, 4000);
            store.Memory.ReadFailure = null;
            store.Memory.WriteFailure = "書き込み不可";
            SaveSteps.Choose(flow, SaveSteps.Retry);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo(((long)best, 9)));
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo(((long)best, 9)));
        }

        [Test]
        public void KeptClearsDuringWriteFailureAreSavedTogether()
        {
            var store = new ProbeStore(SaveSteps.Saved(6000, 7));
            store.Memory.WriteFailure = "書き込み不可";
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Clear(flow, 4000);
            SaveSteps.Clear(flow, 5500);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((4000L, 10)));
        }

        [TestCase(SaveSteps.Broken)]
        [TestCase(null)]
        public void KeptBrokenOrVanishedRecordIsNotReplacedWithoutAsking(string? found)
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            store.Memory.ReadFailure = "ロック中";
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.Memory.Content = found;
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(store.Content, Is.EqualTo(found));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void KeptRepeatedGoalObservationsCountOnce()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = "書き込み不可";
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            var elapsed = flow.Session.ElapsedTicks;
            for (var i = 0; i < 3; i++) { flow.ObserveSection(2, 1000 + i); }
            Assert.That(flow.Clears, Is.EqualTo(1));
            Assert.That(flow.Session.ElapsedTicks, Is.EqualTo(elapsed));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
        }

        // ---- 移行前に落ちた場面 ----

        /// <summary>保存領域が例外を投げても、クリアは取り消されず結果画面へ移る。例外は握りつぶさない。</summary>
        [Test]
        public void StoreExceptionDoesNotLeaveTheClearInPlay()
        {
            var store = new ProbeStore { WriteThrows = true };
            var flow = SaveSteps.NewFlow(store);
            var error = SaveSteps.Clear(flow, 5000);
            Assert.That(error, Is.Not.Null, "例外は伝える");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
            Assert.That(flow.CurrentItems, Has.Member(SaveSteps.Retry));
            store.WriteThrows = false;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, 1)));
        }

        /// <summary>F14：保存できないままタイトルへ戻っても、未保存と分かり、そこから保存し直せる。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void UnsavedClearCanBeSavedFromTheTitle(bool readFails)
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            if (readFails) { store.Memory.ReadFailure = "ロック中"; }
            else { store.Memory.WriteFailure = "書き込み不可"; }
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            Assert.That(SaveSteps.Says(flow, "未保存"), Is.True, flow.Notice);
            store.Memory.ReadFailure = null;
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((3000L, 8)));
        }

        /// <summary>F12：再試行の決定を続けて押しても、隣の「タイトルへ」や再プレイが動かない。</summary>
        [Test]
        public void MashingRetryDoesNotLeaveTheResult([Values(true, false)] bool byKey, [Values(true, false)] bool sameTick)
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = "書き込み不可";
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, 5000);
            store.Memory.WriteFailure = null;
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            for (var i = 0; i < 6; i++)
            {
                if (byKey) { SaveSteps.Tap(flow, FlowKey.Confirm); continue; }
                flow.MenuClick(SaveSteps.Now(flow), flow.MenuVersion, 1);
                if (sameTick) { flow.MenuClick(SaveSteps.Now(flow) + 0.001, flow.MenuVersion, 1); }
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, 1)));
            Assert.That((store.WriteCalls, store.SuccessfulWrites), Is.EqualTo((2, 1)), "失敗した 1 回と成功した 1 回だけ");
        }

        /// <summary>F09：壊れた・消えた記録を、確かめてからつくりなおせる。</summary>
        [TestCase(SaveSteps.Broken)]
        [TestCase(null)]
        public void BrokenOrVanishedRecordCanBeRemade(string? found)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            if (found == null) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.Memory.Content = found;
            SaveSteps.Clear(flow, 5000);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((5000L, 1)));
        }

        /// <summary>起動時だけ読めなかった記録を、クリアしなくてもタイトルから読み直せる。</summary>
        [Test]
        public void UnreadableRecordCanBeReadAgainFromTheTitle()
        {
            var store = new ProbeStore(SaveSteps.Saved(3000, 7));
            store.Memory.ReadFailure = "ロック中";
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((3000L, 7)));
            Assert.That(store.WriteCalls, Is.Zero);
        }
    }
}
