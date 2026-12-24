using System;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>TallySave へ移す前のコードで確かめた場面。移行前に落ちたものと、移行前から正しかったものを分ける。</summary>
    public sealed class SaveRegressionTests
    {
        private const string Locked = "ロック中";
        private const string NoWrite = "書き込み不可";

        // ---- 移行前から正しかった動き（移行で壊さない） ----

        [Test]
        public void KeptUnreadableRecordIsNotOverwrittenByClears()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Bridge));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(7, SaveSteps.Bridge)));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((2, 1)));
        }

        /// <summary>復旧した時に回数を 1 回だけ足し、元の解法と新しい解法の両方を残す。書けずにやり直しても二重に足さない。</summary>
        [TestCase(SaveSteps.Bridge, CrossingRoute.Bridge, SaveSteps.Bridge)]
        [TestCase(SaveSteps.Bridge, CrossingRoute.FloatingPlank, SaveSteps.Both)]
        [TestCase(SaveSteps.Plank, CrossingRoute.Bridge, SaveSteps.Both)]
        [TestCase(SaveSteps.Both, CrossingRoute.Bridge, SaveSteps.Both)]
        public void KeptRecoveryAddsOnceAndKeepsEverySolution(int stored, CrossingRoute route, int mask)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, stored));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, route);
            SaveSteps.Clear(flow, route);
            store.Memory.ReadFailure = null;
            store.Memory.WriteFailure = NoWrite;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((9, mask)));
        }

        /// <summary>書けない間に、同じ解法を繰り返しても、交互に使っても、全ての回数と種類が残る。</summary>
        [TestCase(true, SaveSteps.Both)]
        [TestCase(false, SaveSteps.Bridge)]
        public void KeptClearsDuringWriteFailureAreSavedTogether(bool alternate, int mask)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Bridge));
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            for (var i = 0; i < 4; i++)
            {
                SaveSteps.Clear(flow, alternate && i % 2 == 0 ? CrossingRoute.FloatingPlank : CrossingRoute.Bridge);
            }

            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((11, mask)));
        }

        [TestCase(SaveSteps.Broken)]
        [TestCase(null)]
        public void KeptBrokenOrVanishedRecordIsNotReplacedWithoutAsking(string? found)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Bridge));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.Memory.Content = found;
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(store.Content, Is.EqualTo(found));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void KeptRepeatedAltarObservationsCountOnce()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            flow.ReachAltar();
            for (var i = 0; i < 3; i++)
            {
                flow.StepOneTick();
                flow.ObserveCrossingSupport(CrossingRoute.FloatingPlank);
                flow.ObserveCrossingBank(east: true);
                flow.ReachAltar();
            }

            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((1, 1)));
            Assert.That(flow.Route, Is.EqualTo(CrossingRoute.Bridge));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
        }

        /// <summary>固定値は移行前のコードで採った。Tick・画面・世界・経路・反応・空撃ち・ゴールがフレームごとに同じ。</summary>
        [Test]
        public void KeptRunMatchesTheRunBeforeTheMigration() =>
            Assert.That(RunTrace.Digest(RunTrace.Of(SaveSteps.NewFlow(new ProbeStore()), out _)), Is.EqualTo(3713053685u));

        // ---- 移行前に落ちた場面 ----

        /// <summary>保存領域が例外を投げても、クリアは取り消されず結果画面へ移る。例外は握りつぶさない。</summary>
        [Test]
        public void StoreExceptionDoesNotLeaveTheClearInPlay()
        {
            var store = new ProbeStore { WriteThrows = true };
            var flow = SaveSteps.NewFlow(store);
            var error = SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            Assert.That(error, Is.Not.Null, "例外は伝える");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Route, Is.EqualTo(CrossingRoute.FloatingPlank));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
            store.WriteThrows = false;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((1, SaveSteps.Plank)));
        }

        /// <summary>F14：保存できないままタイトルへ戻っても、未保存と分かり、そこから保存し直せる。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void UnsavedClearCanBeSavedFromTheTitle(bool readFails)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Bridge));
            if (readFails) { store.Memory.ReadFailure = Locked; }
            else { store.Memory.WriteFailure = NoWrite; }
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            Assert.That(SaveSteps.Says(flow, "未保存"), Is.True, flow.Notice);
            store.Memory.ReadFailure = null;
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((8, SaveSteps.Both)));
        }

        /// <summary>F12：再試行の決定を続けて押しても、隣の「タイトルへ」や再プレイが動かない。</summary>
        [Test]
        public void MashingRetryDoesNotLeaveTheResult([Values(true, false)] bool byKey, [Values(true, false)] bool sameTick)
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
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
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((1, SaveSteps.Bridge)));
            Assert.That((store.WriteCalls, store.SuccessfulWrites), Is.EqualTo((2, 1)), "失敗した 1 回と成功した 1 回だけ");
        }

        /// <summary>F09：壊れた・消えた記録を、確かめてからつくりなおせる。</summary>
        [TestCase(SaveSteps.Broken)]
        [TestCase(null)]
        public void BrokenOrVanishedRecordCanBeRemade(string? found)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            if (found == null) { store.Memory.ReadFailure = Locked; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.Memory.Content = found;
            SaveSteps.Clear(flow, CrossingRoute.FloatingPlank);
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((1, SaveSteps.Plank)));
        }

        /// <summary>起動時だけ読めなかった記録を、クリアしなくてもタイトルから読み直せる。</summary>
        [Test]
        public void UnreadableRecordCanBeReadAgainFromTheTitle()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, SaveSteps.Both));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((7, 2)));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        /// <summary>F13：読めないままの保存と再試行でも、失敗の出来事（音）を 1 回ずつ出す。</summary>
        [Test]
        public void BlockedSaveIsReported()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Clear(flow, CrossingRoute.Bridge);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
        }
    }
}
