using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>移行前にあった問題の再現と、移行前から正しかった動き（Kept…）。</summary>
    public sealed class SaveRegressionTests
    {
        private const string Locked = "ロック中";
        private const string NoWrite = "書き込み不可";

        // ---- 移行前に失敗した場面 ----

        /// <summary>設定付きの記録がロック中 → 2 勝 1 敗 → 解除 → 再試行。元の成績に 1 回だけ足し、元の設定が残る。</summary>
        [Test]
        public void MatchesWhileLockedAreMergedOnceWithTheOldSettings([Values(true, false)] bool fromTitle)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: true);
            SaveSteps.Win(flow, won: false);
            SaveSteps.Win(flow, won: true);
            Assert.That(store.WriteCalls, Is.Zero);
            if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            store.Memory.ReadFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(9, 4)));
            Assert.That(SaveSteps.Link(flow), Is.EqualTo(SaveSteps.Tuned));
            SaveSteps.Win(flow, won: false);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(9, 5)));
        }

        [Test]
        public void UnreadableRecordCanBeRemade([Values("破損", "消失")] string kind, [Values(true, false)] bool fromTitle)
        {
            var store = new ProbeStore(kind == "破損" ? SaveSteps.Broken : SaveSteps.Saved(7, 3));
            if (kind == "消失") { store.Memory.ReadFailure = Locked; }
            var flow = SaveSteps.NewFlow(store);
            if (kind == "消失") { (store.Memory.ReadFailure, store.Memory.Content) = (null, null); }
            SaveSteps.Win(flow, won: true);
            Assert.That(store.WriteCalls, Is.Zero, "確かめずに書かない");
            if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(1, 0, SaveSteps.Default)), "設定は既定値から");
        }

        [Test]
        public void LockedRecordCanBeRereadFromTheTitle()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((7, 3)));
            Assert.That(SaveSteps.Link(flow), Is.EqualTo(SaveSteps.Tuned));
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void FailedSaveCanBeRetriedFromTheTitle()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: false);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(7, 4)));
        }

        [Test]
        public void MashingTheRetryDoesNotLeaveTheResult()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: true);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            for (var i = 0; i < 5; i++) { SaveSteps.Tap(flow, FlowKey.Confirm); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(store.SuccessfulWrites, Is.EqualTo(1));
        }

        /// <summary>同期に失敗しても、前の試合が未保存だと分かる。</summary>
        [Test]
        public void SyncFailureDoesNotHideTheUnsavedRecord()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: true);
            SaveSteps.Begin(flow);
            flow.FailTransport("通信の失敗");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.SyncFailed));
            var messages = flow.MatchNotice + "\n" + flow.Notice;
            Assert.That(SaveSteps.Has(messages, "通信の失敗"), Is.True, messages);
            Assert.That(SaveSteps.Has(messages, "未保存"), Is.True, messages);
        }

        /// <summary>保存で例外が出ても、決着した Tick の間に結果の画面・ゴール・時計が進み、1 回だけ数える。</summary>
        [Test]
        public void StoreExceptionStillFinishesTheMatchAndCountsItOnce([Values(true, false)] bool won)
        {
            var store = new ProbeStore { WriteThrows = true };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Begin(flow);
            var peer = SaveSteps.NewFlow(new ProbeStore());
            SaveSteps.Begin(peer, MatchMode.Guest);
            System.Exception? error = null;
            var tick = 0L;
            flow.TakeEvents();
            for (var i = 0; i < 1200 && error == null; i++)
            {
                SaveSteps.Steer(flow, won);
                SaveSteps.Steer(peer, !won);
                tick = flow.Tick;
                error = SaveSteps.Catch(flow.StepOneTick);
                peer.StepOneTick();
                SaveSteps.Exchange(flow, peer);
                SaveSteps.Exchange(peer, flow);
            }

            Assert.That(error, Is.SameAs(store.LastInjected).And.Not.Null, "例外は伝わる");
            for (var i = 0; i < 5; i++) { SaveSteps.Catch(flow.StepOneTick); }
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo(won ? (1, 0) : (0, 1)));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Tick, Is.EqualTo(tick + 6));
        }

        // ---- 移行前から正しかった動き ----

        [Test]
        public void KeptUnreadableRecordIsNeverOverwrittenByPlaying([Values(SaveSteps.Broken, null)] string? found)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.Memory.Content = found;
            SaveSteps.Win(flow, won: true);
            SaveSteps.Win(flow, won: false);
            Assert.That(store.Content, Is.EqualTo(found));
            Assert.That(store.WriteCalls + store.DeleteCalls, Is.Zero);
        }

        /// <summary>再試行でも再戦でも、書けなかった分は 1 回だけ足され、元の設定が残る。</summary>
        [Test]
        public void KeptFailedWritesAreMergedOnce()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, won: true);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            SaveSteps.Win(flow, won: false);
            SaveSteps.Choose(flow, SaveSteps.Retry);
            store.Memory.WriteFailure = null;
            SaveSteps.Win(flow, won: true);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(9, 4)));
        }

        /// <summary>
        /// 期待値は移行前のコードで採った。保存できる間の画面・Tick・ハッシュ・巻き戻し・送ったパケットは、移行の前後で同じ。
        /// </summary>
        [Test]
        public void KeptNetworkMatchIsTheSameAsBeforeTheMigration()
        {
            var lines = NetTrace.Of(
                SaveSteps.NewFlow(new ProbeStore(SaveSteps.Saved(100, 50))), SaveSteps.NewFlow(new ProbeStore(SaveSteps.Saved(2, 30)), 7), out var errors);
            Assert.That(errors, Is.Zero);
            Assert.That(NetTrace.Digest(lines), Is.EqualTo(2965232245u), string.Join("\n", lines.Where((_, i) => i % 20 == 0)));
        }
    }
}
