using System;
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

        [Test]
        public void UnreadableRecordCanBeRemade([Values("破損", "消失")] string kind, [Values(true, false)] bool fromTitle)
        {
            var store = new ProbeStore(kind == "破損" ? SaveSteps.Broken : SaveSteps.Saved(7, 3));
            if (kind == "消失") { store.Memory.ReadFailure = Locked; }
            var flow = SaveSteps.NewFlow(store);
            if (kind == "消失") { (store.Memory.ReadFailure, store.Memory.Content) = (null, null); }
            SaveSteps.Win(flow, crew: true);
            if (fromTitle) { SaveSteps.Choose(flow, SaveSteps.ToTitle); }
            SaveSteps.Choose(flow, SaveSteps.Remake);
            SaveSteps.Choose(flow, SaveSteps.RemakeYes);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((1, 0)));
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
            Assert.That(store.WriteCalls, Is.Zero);
        }

        [Test]
        public void FailedSaveCanBeRetriedFromTheTitle()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, crew: false);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((7, 4)));
        }

        [Test]
        public void MashingTheRetryDoesNotLeaveTheResult()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, crew: true);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            for (var i = 0; i < 5; i++) { SaveSteps.Tap(flow, FlowKey.Confirm); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(store.SuccessfulWrites, Is.EqualTo(1));
        }

        /// <summary>保存できても通信の失敗は消えず、通信の失敗が出ても保存の失敗は消えない。</summary>
        [Test]
        public void SaveAndTransportMessagesDoNotEraseEachOther([Values(true, false)] bool transportFirst)
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = transportFirst ? null : NoWrite;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Begin(flow);
            if (transportFirst) { flow.FailTransport("通信の失敗"); }
            SaveSteps.Settle(flow.Session, crew: true);
            flow.StepOneTick();
            if (!transportFirst) { flow.FailTransport("通信の失敗"); }
            Assert.That(SaveSteps.Has(Messages(flow), "通信の失敗"), Is.True, Messages(flow));
            Assert.That(SaveSteps.Has(Messages(flow), NoWrite), Is.EqualTo(!transportFirst), Messages(flow));
        }

        private static string Messages(DeductionFlow flow) => flow.TransportNotice + "\n" + flow.Notice;

        /// <summary>保存で例外が出ても、決着した Tick の間に結果の画面・ゴール・時計が進む。</summary>
        [Test]
        public void StoreExceptionStillFinishesTheMatch()
        {
            var store = new ProbeStore { WriteThrows = true };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Begin(flow);
            SaveSteps.Settle(flow.Session, crew: true);
            var tick = flow.Tick;
            flow.TakeEvents();
            Assert.That(SaveSteps.Catch(flow.StepOneTick), Is.SameAs(store.LastInjected).And.Not.Null, "例外は伝わる");
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.TakeEvents().Count(e => e == FlowEvent.Goal), Is.EqualTo(1));
            Assert.That(flow.Tick, Is.EqualTo(tick + 1));
        }

        /// <summary>ホストの保存で例外が出ても、結果は同じ Tick に参加側へ送られる。</summary>
        [Test]
        public void HostSendsTheResultEvenWhenSavingThrows([Values(true, false)] bool byGuestAction)
        {
            var store = new ProbeStore();
            var host = SaveSteps.NewFlow(store);
            var guest = SaveSteps.NewFlow(new ProbeStore());
            SaveSteps.Begin(host, MatchMode.Host);
            SaveSteps.Begin(guest, MatchMode.Guest);
            var hello = guest.TakeOutgoing()[0];
            Assert.That(host.ReceivePacket(hello), Is.True);
            Assert.That(guest.ReceivePacket(host.TakeOutgoing()[0]), Is.True);
            SaveSteps.Tap(guest, FlowKey.Button1);
            var action = guest.TakeOutgoing().Last();
            SaveSteps.Settle(host.Session, crew: true);
            store.WriteThrows = true;
            Assert.That(
                SaveSteps.Catch(() =>
                {
                    if (byGuestAction) { host.ReceivePacket(action); } else { host.StepOneTick(); }
                }),
                Is.Not.Null);
            var sent = host.TakeOutgoing();
            Assert.That(sent, Has.Count.EqualTo(1));
            Assert.That(guest.ReceivePacket(sent[0]), Is.True);
            Assert.That((guest.Screen, guest.CrewWins), Is.EqualTo((FlowScreen.Result, 1)));
        }

        /// <summary>保存の例外の後に、新しい順番の同じ累計が届いても、もう一度足さない。</summary>
        [Test]
        public void SameWinsAfterAnExceptionAreNotAddedTwice()
        {
            var store = new ProbeStore { WriteThrows = true };
            var guest = SaveSteps.NewFlow(store);
            SaveSteps.Begin(guest, MatchMode.Guest);
            var host = FakeHost.Of(guest);
            (host.Crew, host.Impostor) = (3, 1);
            Assert.That(SaveSteps.Catch(() => guest.ReceivePacket(host.Next())), Is.Not.Null);
            Assert.That(SaveSteps.Shown(guest), Is.EqualTo((3, 1)));
            SaveSteps.Catch(() => guest.ReceivePacket(host.Next()));
            SaveSteps.Catch(() => guest.ReceivePacket(host.Next()));
            Assert.That(SaveSteps.Shown(guest), Is.EqualTo((3, 1)));
        }

        /// <summary>逃した結果と一緒に次の試合が届いたとき、保存の例外が出ても試合が始まる。</summary>
        [Test]
        public void NextMatchStartsEvenWhenSavingTheMissedResultThrows()
        {
            var store = new ProbeStore { WriteThrows = true };
            var guest = SaveSteps.NewFlow(store);
            SaveSteps.Begin(guest, MatchMode.Guest);
            var host = FakeHost.Of(guest);
            (host.Crew, host.Impostor) = (3, 1);
            Assert.That(SaveSteps.Catch(() => guest.ReceivePacket(host.Next())), Is.Not.Null);
            Assert.That(guest.WaitingForMatch, Is.False);
            Assert.That(guest.View.MyTasks, Is.Not.Empty, "届いた画面が出る");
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
            SaveSteps.Win(flow, crew: true);
            SaveSteps.Win(flow, crew: false);
            Assert.That(store.Content, Is.EqualTo(found));
            Assert.That(store.WriteCalls + store.DeleteCalls, Is.Zero);
        }

        [Test]
        public void KeptMatchesWhileLockedAreMergedOnce()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, crew: true);
            SaveSteps.Win(flow, crew: false);
            SaveSteps.Win(flow, crew: true);
            store.Memory.ReadFailure = null;
            SaveSteps.Choose(flow, SaveSteps.Retry);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((9, 4)));
            SaveSteps.Win(flow, crew: false);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((9, 5)));
        }

        /// <summary>保存できる間は、同じ累計・古い順番・減った累計・別の接続のどれも足さない。</summary>
        [Test]
        public void KeptRepeatedPacketsAreCountedOnce()
        {
            var store = new ProbeStore(SaveSteps.Saved(100, 50));
            var guest = SaveSteps.NewFlow(store);
            SaveSteps.Begin(guest, MatchMode.Guest);
            var host = FakeHost.Of(guest);
            var first = host.Next();
            Assert.That(guest.ReceivePacket(first), Is.True);
            var result = host.Finish(crew: true);
            Assert.That(guest.ReceivePacket(result), Is.True);
            Assert.That(guest.ReceivePacket(result), Is.False, "同じパケット");
            Assert.That(guest.ReceivePacket(first), Is.False, "古い順番");
            Assert.That(guest.ReceivePacket(host.Next(true)), Is.True, "新しい順番の同じ累計");
            host.Crew = 0;
            Assert.That(guest.ReceivePacket(host.Next(true)), Is.False, "減った累計");
            var other = new FakeHost { Connection = Guid.NewGuid(), Match = host.Match, Sequence = 1000, Crew = 9 };
            Assert.That(guest.ReceivePacket(other.Next()), Is.False, "別の接続");
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((101, 50)));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        /// <summary>期待値は移行前のコードで採った。保存できる間の画面・試合・送ったパケットは、移行の前後で同じ。</summary>
        [Test]
        public void KeptNetworkMatchIsTheSameAsBeforeTheMigration()
        {
            var lines = NetTrace.Of(
                SaveSteps.NewFlow(new ProbeStore(SaveSteps.Saved(100, 50))), SaveSteps.NewFlow(new ProbeStore(SaveSteps.Saved(2, 30)), 7), out var errors);
            Assert.That(errors, Is.Zero);
            Assert.That(NetTrace.Digest(lines), Is.EqualTo(3818680945u));
        }
    }
}
