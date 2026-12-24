using System;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>保存の失敗・保留・例外。進行と通信は変えず、例外は伝え、勝敗は失わず二重に数えない。</summary>
    public sealed class StoreExceptionTests
    {
        /// <summary>
        /// どちらかの保存の結末が違っても、同じ入力と受け渡しなら、画面・試合のハッシュ・接続・ゴール・
        /// 送ったパケットの中身と順が 1 Tick ずつ一致する。
        /// </summary>
        [Test]
        public void SaveNeverChangesTheMatchOrThePackets(
            [Values("書けない", "読めない", "破損", "読む例外", "書く例外")] string kind, [Values("ホスト", "参加", "両方")] string who)
        {
            var expected = NetTrace.Of(Flow("成功", 2026, out _), Flow("成功", 7, out _), out var none);
            Assert.That(none, Is.Zero);
            var host = Flow(who == "参加" ? "成功" : kind, 2026, out var hostStore);
            var guest = Flow(who == "ホスト" ? "成功" : kind, 7, out var guestStore);
            Assert.That(NetTrace.Of(host, guest, out var errors), Is.EqualTo(expected));
            var players = who == "両方" ? 2 : 1;
            Assert.That(errors, Is.EqualTo(kind.EndsWith("例外", StringComparison.Ordinal) ? 3 * players : 0), "3 試合ぶんを、それぞれ 1 回ずつ保存する");
            foreach (var (flow, store) in new[] { (host, hostStore), (guest, guestStore) })
            {
                var failed = store.Memory.ReadFailure != null || store.Memory.WriteFailure != null || store.ReadThrows || store.WriteThrows ||
                    store.Content == SaveSteps.Broken;
                Assert.That(flow.HasUnsaved, Is.EqualTo(failed));
                Assert.That(SaveSteps.Shown(flow), Is.EqualTo(flow.IsProtected ? (2, 1) : (9, 4)));
            }
        }

        private static DeductionFlow Flow(string kind, int seed, out ProbeStore store)
        {
            store = new ProbeStore(kind == "破損" ? SaveSteps.Broken : SaveSteps.Saved(7, 3));
            if (kind == "書けない") { store.Memory.WriteFailure = "書き込み不可"; }
            if (kind is "読めない" or "読む例外") { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store, seed);
            store.ReadThrows = kind == "読む例外";
            store.WriteThrows = kind == "書く例外";
            return flow;
        }

        /// <summary>保存を呼ぶ時には、画面・ゴール・送る結果がもう決まっている。</summary>
        [Test]
        public void HostIsSettledBeforeSaving([Values(true, false)] bool byGuestAction)
        {
            var (host, guest, store, _) = Connected();
            SaveSteps.Tap(guest, FlowKey.Button1);
            var action = guest.TakeOutgoing().Last();
            SaveSteps.Settle(host.Session, crew: true);
            host.TakeEvents();
            var checkedOnce = false;
            store.BeforeWrite = () =>
            {
                checkedOnce = true;
                Assert.That(host.Screen, Is.EqualTo(FlowScreen.Result));
                Assert.That(host.TakeEvents(), Is.EqualTo(new[] { FlowEvent.Goal }));
                Assert.That(PacketCodec.TryDecodeView(host.TakeOutgoing().Single(), out var view, out _, out _, out _, out var wins), Is.True);
                Assert.That((view.Finished, wins), Is.EqualTo((true, (1, 0))));
            };
            if (byGuestAction) { host.ReceivePacket(action); } else { host.StepOneTick(); }
            Assert.That(checkedOnce, Is.True);
        }

        /// <summary>参加側も、届いた画面・次の試合・受信の順番を決めてから保存する。</summary>
        [Test]
        public void GuestIsSettledBeforeSaving([Values(true, false)] bool finished)
        {
            var store = new ProbeStore();
            var guest = SaveSteps.NewFlow(store);
            SaveSteps.Begin(guest, MatchMode.Guest);
            var host = FakeHost.Of(guest);
            (host.Crew, host.Impostor) = (2, 1);
            var packet = finished ? host.Finish(crew: true) : host.Next();
            var checkedOnce = false;
            store.BeforeWrite = () =>
            {
                checkedOnce = true;
                Assert.That(guest.WaitingForMatch, Is.False);
                Assert.That(guest.View.Finished, Is.EqualTo(finished));
                Assert.That(guest.Screen, Is.EqualTo(finished ? FlowScreen.Result : FlowScreen.Play));
                Assert.That(guest.ReceivePacket(packet), Is.False, "同じパケットは、もう受け付けない");
            };
            Assert.That(guest.ReceivePacket(packet), Is.True);
            Assert.That(checkedOnce, Is.True);
        }

        /// <summary>例外は元の物がそのまま伝わる。まとめて進めたときも、残りの Tick を進めてから。</summary>
        [Test]
        public void ExceptionIsTheOriginalAndArrivesAfterEveryTick()
        {
            var store = new ProbeStore { WriteThrows = true };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Begin(flow);
            SaveSteps.Settle(flow.Session, crew: true);
            var tick = flow.Tick;
            var error = SaveSteps.Catch(() => flow.Advance(flow.TimeOf(tick + 5) + 0.001));
            Assert.That(error, Is.SameAs(store.LastInjected).And.Not.Null);
            Assert.That(error!.StackTrace!.Contains(nameof(ProbeStore.TryWrite), StringComparison.Ordinal), Is.True, error.StackTrace);
            Assert.That(flow.Tick, Is.EqualTo(tick + 5));
            Assert.That(SaveSteps.Catch(flow.StepOneTick), Is.Null, "一度だけ伝わる");
        }

        /// <summary>同じ Tick に当たる残りの入力も、保存の例外で遅れない。</summary>
        [Test]
        public void InputAfterAThrowingRetryIsNotDelayed()
        {
            var store = new ProbeStore { WriteThrows = true };
            var flow = SaveSteps.NewFlow(store);
            SaveSteps.Win(flow, crew: true);
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.Retry);
            var time = SaveSteps.Now(flow);
            flow.Key(time, FlowKey.Confirm, true, 1);
            flow.Key(time + 0.001, FlowKey.Confirm, false, 1);
            var version = flow.MenuVersion;
            Assert.That(SaveSteps.Catch(flow.StepOneTick), Is.Not.Null);
            Assert.That(flow.MenuVersion, Is.GreaterThan(version));
            var writes = store.WriteCalls;
            for (var i = 0; i < 5; i++) { SaveSteps.Tap(flow, FlowKey.Confirm); }
            Assert.That((flow.Screen, store.WriteCalls), Is.EqualTo((FlowScreen.Result, writes)), "離した操作は当たり、連打は効かない");
            SaveSteps.Rest(flow);
            SaveSteps.MoveTo(flow, SaveSteps.ToTitle);
            SaveSteps.Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        /// <summary>読む・書く例外の後は受理済み。何度やり直しても 1 回だけ数え、失敗の出来事は操作ごとに 1 回。</summary>
        [Test]
        public void WinIsCountedOnceAfterAnException([Values(true, false)] bool onRead, [Values(1, 3)] int repeats)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            if (onRead) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.ReadThrows = onRead;
            store.WriteThrows = !onRead;
            Assert.That(SaveSteps.Win(flow, crew: false), Is.Not.Null);
            for (var i = 0; i < repeats; i++)
            {
                flow.TakeEvents();
                Assert.That(SaveSteps.Catch(() => SaveSteps.Choose(flow, SaveSteps.Retry)), Is.Not.Null);
                Assert.That(SaveSteps.SaveEvents(flow), Is.EqualTo(new[] { FlowEvent.SaveFailed }));
                Assert.That(SaveSteps.Has(flow.Notice, onRead ? "読む" : "書く"), Is.True, flow.Notice);
                Assert.That(flow.Outcome, Is.Null);
                Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(7, 3)));
            }

            store.ReadThrows = store.WriteThrows = false;
            SaveSteps.Win(flow, crew: true);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((8, 4)));
            Assert.That(flow.HasUnsaved, Is.False);
            Assert.That(flow.Notice, Is.Null);
        }

        /// <summary>読み直しと確認の途中の例外でも、前の画面に戻り、やり直せて、書かない。</summary>
        [Test]
        public void ExceptionWhileRereadingKeepsTheRecord([Values(true, false)] bool remake)
        {
            var store = new ProbeStore(remake ? SaveSteps.Broken : SaveSteps.Saved(7, 3));
            if (!remake) { store.Memory.ReadFailure = "ロック中"; }
            var flow = SaveSteps.NewFlow(store);
            store.Memory.ReadFailure = null;
            store.ReadThrows = true;
            if (remake) { SaveSteps.Choose(flow, SaveSteps.Remake); }
            Assert.That(
                SaveSteps.Catch(() => SaveSteps.Choose(flow, remake ? SaveSteps.RemakeYes : SaveSteps.Reread)), Is.Not.Null);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(flow.Notice, Is.Not.Null);
            store.ReadThrows = false;
            store.Memory.Content = SaveSteps.Saved(7, 3);
            SaveSteps.Choose(flow, SaveSteps.Reread);
            Assert.That(SaveSteps.Shown(flow), Is.EqualTo((7, 3)));
            Assert.That(flow.Notice, Is.Null);
        }

        /// <summary>保存の例外は、受け付けたかと一緒に値で返り、二度は伝わらない。</summary>
        [Test]
        public void SaveErrorIsReturnedWithTheResult()
        {
            var store = new ProbeStore { WriteThrows = true };
            var guest = SaveSteps.NewFlow(store);
            SaveSteps.Begin(guest, MatchMode.Guest);
            var host = FakeHost.Of(guest);
            Assert.That(guest.ReceivePacket(host.Finish(crew: true), out var error), Is.True);
            Assert.That(error?.SourceException, Is.SameAs(store.LastInjected).And.Not.Null);
            Assert.That(guest.ReceivePacket(host.Next(true), out error), Is.True);
            Assert.That(error, Is.Null);

            SaveSteps.Rest(guest);
            SaveSteps.MoveTo(guest, SaveSteps.Retry);
            var now = SaveSteps.Now(guest);
            guest.Key(now, FlowKey.Confirm, true, 1);
            guest.Advance(now + 0.1, out error);
            Assert.That(store.WriteCalls, Is.EqualTo(2));
            Assert.That(error?.SourceException, Is.SameAs(store.LastInjected).And.Not.Null);
            guest.Advance(now + 0.2, out error);
            Assert.That(error, Is.Null);
            Assert.That(SaveSteps.SaveEvents(guest), Is.EqualTo(new[] { FlowEvent.SaveFailed, FlowEvent.SaveFailed }), "失敗の知らせは両方残る");
        }

        internal static (DeductionFlow Host, DeductionFlow Guest, ProbeStore HostStore, ProbeStore GuestStore) Connected()
        {
            var (hostStore, guestStore) = (new ProbeStore(SaveSteps.Saved(500, 400)), new ProbeStore(SaveSteps.Saved(20, 30)));
            var (host, guest) = (SaveSteps.NewFlow(hostStore), SaveSteps.NewFlow(guestStore, 7));
            SaveSteps.Begin(host, MatchMode.Host);
            SaveSteps.Begin(guest, MatchMode.Guest);
            Assert.That(host.ReceivePacket(guest.TakeOutgoing()[0]), Is.True);
            Assert.That(guest.ReceivePacket(host.TakeOutgoing()[0]), Is.True);
            return (host, guest, hostStore, guestStore);
        }
    }
}
