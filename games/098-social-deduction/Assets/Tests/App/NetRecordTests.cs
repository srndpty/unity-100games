using System;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>接続中の累計と通算の区別、受信の条件、つくりなおしの確認と通信の共存。</summary>
    public sealed class NetRecordTests
    {
        private const string NoWrite = "書き込み不可";

        private static (DeductionFlow Guest, FakeHost Host) Joined(ProbeStore store)
        {
            var guest = SaveSteps.NewFlow(store);
            SaveSteps.Begin(guest, MatchMode.Guest);
            var host = FakeHost.Of(guest);
            Assert.That(guest.ReceivePacket(host.Next()), Is.True);
            return (guest, host);
        }

        // ---- 接続中の累計と通算 ----

        /// <summary>送るのは今の接続の累計だけ。過去の通算は互いに混ざらない。</summary>
        [Test]
        public void OnlyWinsOfThisConnectionAreSent()
        {
            var (host, guest, hostStore, guestStore) = StoreExceptionTests.Connected();
            for (var match = 1; match <= 3; match++)
            {
                SaveSteps.Settle(host.Session, crew: match != 2);
                host.StepOneTick();
                var sent = host.TakeOutgoing().Last();
                Assert.That(PacketCodec.TryDecodeView(sent, out _, out _, out _, out _, out var wins), Is.True);
                Assert.That(wins, Is.EqualTo((match == 1 ? 1 : match - 1, match == 1 ? 0 : 1)));
                Assert.That(guest.ReceivePacket(sent), Is.True);
                SaveSteps.Begin(host);
                foreach (var packet in host.TakeOutgoing()) { guest.ReceivePacket(packet); }
                Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Play), "次の試合へ自動で移る");
            }

            Assert.That(SaveSteps.Stored(hostStore.Content), Is.EqualTo((502, 401)));
            Assert.That(SaveSteps.Stored(guestStore.Content), Is.EqualTo((22, 31)));
            Assert.That((hostStore.WriteCalls, guestStore.WriteCalls), Is.EqualTo((3, 3)));
        }

        /// <summary>逃した数試合ぶんは、1 回の書き込みでまとめて足す。上限に届いた陣営があっても、もう片方は足す。</summary>
        [TestCase(7, 3, 10, 5)]
        [TestCase(1000000, 3, 1000000, 5)]
        [TestCase(999999, 1000000, 1000000, 1000000)]
        public void MissedMatchesAreAddedTogether(int crew, int impostor, int wantCrew, int wantImpostor)
        {
            var store = new ProbeStore(SaveSteps.Saved(crew, impostor));
            var (guest, host) = Joined(store);
            (host.Crew, host.Impostor) = (3, 2);
            host.NextMatch();
            Assert.That(guest.ReceivePacket(host.Next()), Is.True);
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((wantCrew, wantImpostor)));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Play));
        }

        /// <summary>勝敗が増えない受信と拒否した受信は、保存領域にも案内にも触れない。</summary>
        [Test]
        public void PacketsWithoutNewWinsDoNotTouchTheStore()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var (guest, host) = Joined(store);
            guest.ReceivePacket(host.Finish(crew: true));
            guest.TakeEvents();
            var before = (store.ReadCalls, store.WriteCalls, guest.MenuVersion, guest.Notice);
            for (var i = 0; i < 20; i++)
            {
                Assert.That(guest.ReceivePacket(host.Next(true)), Is.True);
                guest.StepOneTick();
            }

            host.Crew = 0;
            Assert.That(guest.ReceivePacket(host.Next(true)), Is.False, "減った累計");
            Assert.That((store.ReadCalls, store.WriteCalls, guest.MenuVersion, guest.Notice), Is.EqualTo(before));
            Assert.That(guest.TakeEvents(), Is.Empty, "ゴールも保存の知らせも増えない");
        }

        /// <summary>待っている間・メニューを開いている間・結果の画面のどこで届いても、1 回だけ足す。</summary>
        [Test]
        public void WinsAreCountedOnceOnEveryScreen([Values("プレイ", "メニュー", "結果", "開始待ち")] string screen)
        {
            var store = new ProbeStore();
            var (guest, host) = Joined(store);
            if (screen is "結果" or "開始待ち") { guest.ReceivePacket(host.Finish(crew: true)); }
            if (screen == "メニュー") { SaveSteps.Tap(guest, FlowKey.Back); }
            if (screen == "開始待ち") { SaveSteps.Begin(guest); }
            var expected = (screen is "結果" or "開始待ち" ? 1 : 0, 1);
            var result = host.Finish(crew: false);
            Assert.That(guest.ReceivePacket(result), Is.True);
            Assert.That(guest.ReceivePacket(result), Is.False);
            Assert.That(guest.ReceivePacket(host.Next(false)), Is.True);
            Assert.That(SaveSteps.Shown(guest), Is.EqualTo(expected));
            Assert.That(guest.WaitingForMatch, Is.EqualTo(screen == "開始待ち"), "同じ試合の画面では始まらない");
            host.NextMatch();
            guest.ReceivePacket(host.Next());
            Assert.That((guest.Screen, guest.WaitingForMatch), Is.EqualTo((FlowScreen.Play, false)));
            Assert.That(SaveSteps.Shown(guest), Is.EqualTo(expected));
        }

        /// <summary>タイトルへ戻った後の遅いパケットは断り、つなぎ直すと累計は 0 から数え直す。</summary>
        [Test]
        public void ReconnectingStartsANewCount([Values(true, false)] bool unsaved)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.WriteFailure = unsaved ? NoWrite : null;
            var (guest, host) = Joined(store);
            guest.ReceivePacket(host.Finish(crew: true));
            guest.ReceivePacket(host.Finish(crew: true));
            SaveSteps.Choose(guest, SaveSteps.ToTitle);
            Assert.That(guest.UsesUdp, Is.False);
            Assert.That(guest.ReceivePacket(host.Finish(crew: true)), Is.False);
            Assert.That(guest.HasUnsaved, Is.EqualTo(unsaved));

            guest.TakeOutgoing();
            SaveSteps.Begin(guest, MatchMode.Guest);
            var again = FakeHost.Of(guest);
            Assert.That(again.Connection, Is.Not.EqualTo(host.Connection));
            Assert.That(guest.ReceivePacket(host.Next()), Is.False, "前の接続");
            Assert.That(guest.ReceivePacket(again.Finish(crew: true)), Is.True);
            Assert.That(SaveSteps.Shown(guest), Is.EqualTo((10, 3)));
            store.Memory.WriteFailure = null;
            if (unsaved) { SaveSteps.Choose(guest, SaveSteps.Retry); }
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((10, 3)));
        }

        /// <summary>ホストも、つなぎ直すと送る累計が 0 からになり、通算は続く。</summary>
        [Test]
        public void HostSendsANewCountAfterReconnecting()
        {
            var (host, _, store, _) = StoreExceptionTests.Connected();
            SaveSteps.Settle(host.Session, crew: true);
            host.StepOneTick();
            SaveSteps.Choose(host, SaveSteps.ToTitle);
            SaveSteps.Begin(host, MatchMode.Host);
            var guest = SaveSteps.NewFlow(new ProbeStore());
            SaveSteps.Begin(guest, MatchMode.Guest);
            Assert.That(host.ReceivePacket(guest.TakeOutgoing()[0]), Is.True);
            Assert.That(PacketCodec.TryDecodeView(host.TakeOutgoing().Last(), out _, out _, out _, out _, out var wins), Is.True);
            Assert.That(wins, Is.EqualTo((0, 0)));
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((501, 400)));
        }

        // ---- つくりなおしの確認と通信 ----

        /// <summary>結果の画面から確認を開いて待つ。</summary>
        private static (DeductionFlow Guest, FakeHost Host) Asking(ProbeStore store)
        {
            var (guest, host) = Joined(store);
            guest.ReceivePacket(host.Finish(crew: true));
            SaveSteps.Choose(guest, SaveSteps.Remake);
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            SaveSteps.Rest(guest);
            SaveSteps.MoveTo(guest, SaveSteps.RemakeYes);
            guest.TakeOutgoing();
            guest.TakeEvents();
            return (guest, host);
        }

        /// <summary>確認の間も、接続・呼びかけ・受信は結果の画面と同じ。答えても、同じ結果をもう一度数えない。</summary>
        [Test]
        public void MatchContinuesWhileAsking([Values(SaveSteps.Cancel, SaveSteps.RemakeYes)] string answer)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var (guest, host) = Asking(store);
            Assert.That(guest.UsesUdp, Is.True);
            for (var i = 0; i < 90; i++)
            {
                guest.StepOneTick();
                Assert.That(guest.ReceivePacket(host.Next(true)), Is.True);
            }

            Assert.That(guest.TakeOutgoing(), Has.Count.EqualTo(3), "30 Tick に 1 回の呼びかけ");
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.RemakeConfirm), "結果の送り直しでは閉じない");
            Assert.That(guest.TakeEvents(), Is.Empty);
            SaveSteps.Choose(guest, answer);
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(guest.View.Finished, Is.True);
            guest.ReceivePacket(host.Next(true));
            Assert.That(SaveSteps.Shown(guest), Is.EqualTo((1, 0)));
            Assert.That(store.Content, Is.EqualTo(answer == SaveSteps.Cancel ? SaveSteps.Broken : SaveSteps.Saved(1, 0)));
            host.NextMatch();
            Assert.That(guest.ReceivePacket(host.Next()), Is.True);
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Play));
        }

        /// <summary>
        /// 次の試合・逃した試合の決着・増えた累計が届いたら確認を閉じる。前の確認に向けた決定とクリックは、何も作り直さず、
        /// 閉じた先の項目も動かさない。
        /// </summary>
        [Test]
        public void ArrivalClosesTheQuestion(
            [Values("次の試合", "次の試合の決着", "累計だけ")] string arrival, [Values("キー", "クリック")] string how, [Values(0, 20)] int delay)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var (guest, host) = Asking(store);
            var version = guest.MenuVersion;
            if (arrival != "累計だけ") { host.NextMatch(); }
            Assert.That(guest.ReceivePacket(arrival == "次の試合" ? host.Next() : host.Finish(crew: false)), Is.True);
            var screen = arrival == "次の試合" ? FlowScreen.Play : FlowScreen.Result;
            Assert.That(guest.Screen, Is.EqualTo(screen));
            for (var i = 0; i < delay; i++) { guest.StepOneTick(); }
            if (how == "キー")
            {
                SaveSteps.Tap(guest, FlowKey.Confirm);
            }
            else
            {
                guest.MenuClick(SaveSteps.Now(guest), version, 1);
                guest.StepOneTick();
            }

            Assert.That(guest.Screen, Is.EqualTo(screen));
            Assert.That(guest.WaitingForMatch, Is.False, "「もう一度」に当たっていない");
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Broken));
            Assert.That(store.WriteCalls, Is.Zero);
            Assert.That(SaveSteps.Shown(guest), Is.EqualTo((1, arrival == "次の試合" ? 0 : 1)));
            Assert.That(guest.HasUnsaved, Is.True);
        }

        /// <summary>押したままの決定キーも、確認が閉じた先では押し直すまで効かない。</summary>
        [Test]
        public void HeldConfirmDoesNotLeakIntoTheNextScreen()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var (guest, host) = Asking(store);
            guest.Key(SaveSteps.Now(guest), FlowKey.Confirm, true, 1);
            host.NextMatch();
            guest.ReceivePacket(host.Finish(crew: false));
            for (var i = 0; i < 100; i++)
            {
                guest.StepOneTick();
                guest.Key(SaveSteps.Now(guest), FlowKey.Confirm, true, 1);
            }

            Assert.That((guest.Screen, guest.WaitingForMatch, store.WriteCalls), Is.EqualTo((FlowScreen.Result, false, 0)));
        }

        /// <summary>届いた勝敗で元の記録を読めるようになったら、確認を閉じて 1 回だけ合算する。</summary>
        [Test]
        public void ArrivalMayRecoverTheRecordWhileAsking()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var (guest, host) = Asking(store);
            store.Memory.Content = SaveSteps.Saved(7, 3);
            guest.ReceivePacket(host.Finish(crew: false));
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(guest.CurrentItems, Is.EqualTo(Texts.ResultItems));
            Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo((8, 4)));
        }

        /// <summary>確認の間に通信が切れても閉じず、答えられる。通信の案内と保存の案内は両方出る。</summary>
        [Test]
        public void DisconnectingWhileAskingKeepsTheQuestion([Values(SaveSteps.Cancel, SaveSteps.RemakeYes)] string answer)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var (guest, _) = Asking(store);
            guest.FailTransport("切断");
            SaveSteps.Rest(guest);
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            SaveSteps.Choose(guest, answer);
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(guest.TransportNotice, Is.EqualTo("切断"));
            Assert.That(guest.Notice, answer == SaveSteps.Cancel ? Is.Not.Null : Is.Null);
            Assert.That(guest.HasUnsaved, Is.EqualTo(answer == SaveSteps.Cancel));
        }

        /// <summary>ホストが確認を開いていても、参加側への返事は続く。閉じた試合への操作は、結果をもう一度数えさせない。</summary>
        [Test]
        public void HostKeepsAnsweringWhileAsking()
        {
            var asking = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Broken));
            SaveSteps.Begin(asking, MatchMode.Host);
            var peer = SaveSteps.NewFlow(new ProbeStore());
            SaveSteps.Begin(peer, MatchMode.Guest);
            var hello = peer.TakeOutgoing()[0];
            asking.ReceivePacket(hello);
            peer.ReceivePacket(asking.TakeOutgoing()[0]);
            SaveSteps.Tap(peer, FlowKey.Button1);
            var action = peer.TakeOutgoing().Last();
            SaveSteps.Settle(asking.Session, crew: true);
            asking.StepOneTick();
            SaveSteps.Choose(asking, SaveSteps.Remake);
            asking.TakeOutgoing();
            asking.TakeEvents();
            foreach (var packet in new[] { hello, action, hello })
            {
                Assert.That(asking.ReceivePacket(packet), Is.True);
                var sent = asking.TakeOutgoing().Single();
                Assert.That(PacketCodec.TryDecodeView(sent, out var view, out _, out _, out _, out var wins), Is.True);
                Assert.That((view.Finished, wins), Is.EqualTo((true, (1, 0))));
            }

            Assert.That(asking.Screen, Is.EqualTo(FlowScreen.RemakeConfirm));
            Assert.That(asking.TakeEvents(), Is.Empty);
            Assert.That(SaveSteps.Shown(asking), Is.EqualTo((1, 0)));
        }

        /// <summary>タイトルから開いた確認では、前の対戦の方式が残っていても通信しない。</summary>
        [Test]
        public void QuestionFromTheTitleDoesNotUseTheNetwork([Values(MatchMode.Host, MatchMode.Guest)] MatchMode mode)
        {
            var flow = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Broken));
            SaveSteps.Begin(flow, mode);
            SaveSteps.Tap(flow, FlowKey.Back);
            SaveSteps.Choose(flow, SaveSteps.ToTitle);
            flow.TakeOutgoing();
            SaveSteps.Choose(flow, SaveSteps.Remake);
            Assert.That((flow.Screen, flow.Mode), Is.EqualTo((FlowScreen.RemakeConfirm, mode)));
            Assert.That(flow.UsesUdp, Is.False);
            SaveSteps.Rest(flow);
            Assert.That(flow.TakeOutgoing(), Is.Empty);
        }

        // ---- 受信で項目が変わる ----

        /// <summary>結果の画面で選んでいた項目が、届いた勝敗の保存で消えたら、次の決定を隣の項目に効かせない。</summary>
        [Test]
        public void ItemsChangedByAnArrivalDoNotReceiveTheOldInput([Values("キー", "クリック")] string how)
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var (guest, host) = Joined(store);
            guest.ReceivePacket(host.Finish(crew: true));
            SaveSteps.Rest(guest);
            SaveSteps.MoveTo(guest, SaveSteps.Retry);
            var version = guest.MenuVersion;
            store.Memory.WriteFailure = null;
            guest.ReceivePacket(host.Finish(crew: true));
            Assert.That(guest.CurrentItems, Is.EqualTo(Texts.ResultItems));
            Assert.That(guest.Cursor, Is.Zero, "同じ位置に来た「タイトルへ」を選んだままにしない");
            if (how == "キー")
            {
                SaveSteps.Tap(guest, FlowKey.Confirm);
            }
            else
            {
                guest.MenuClick(SaveSteps.Now(guest), version, 1);
                guest.StepOneTick();
            }

            Assert.That((guest.Screen, guest.WaitingForMatch), Is.EqualTo((FlowScreen.Result, false)));
        }

        // ---- 案内 ----

        /// <summary>通信の案内は受信か次の対戦で消え、保存の案内には触れない。保存の成功は通信の案内に触れない。</summary>
        [Test]
        public void TransportNoticeEndsOnlyWithTheTransport()
        {
            var store = new ProbeStore();
            store.Memory.WriteFailure = NoWrite;
            var (guest, host) = Joined(store);
            guest.ReceivePacket(host.Finish(crew: true));
            guest.FailTransport("頭" + new string('長', 500) + "\r\n末");
            Assert.That(guest.TransportNotice!.Length, Is.LessThanOrEqualTo(121));
            Assert.That(guest.TransportNotice.Contains('\n'), Is.False);
            store.Memory.WriteFailure = null;
            SaveSteps.Choose(guest, SaveSteps.Retry);
            Assert.That((guest.Notice, guest.Outcome), Is.EqualTo(((string?)null, Texts.Saved)));
            Assert.That(guest.TransportNotice, Is.Not.Null, "保存できても残る");

            store.Memory.WriteFailure = NoWrite;
            guest.ReceivePacket(host.Finish(crew: true));
            Assert.That(guest.TransportNotice, Is.Null, "受信できたら消える");
            Assert.That(SaveSteps.Has(guest.Notice, NoWrite), Is.True, "保存の失敗は残る");
            guest.FailTransport("切断");
            SaveSteps.Choose(guest, SaveSteps.ToTitle);
            Assert.That(guest.TransportNotice, Is.EqualTo("切断"), "タイトルでも理由を見られる");
            Assert.That(guest.ReceivePacket(host.Next()), Is.False);
            Assert.That(guest.TransportNotice, Is.EqualTo("切断"));
            SaveSteps.Begin(guest, MatchMode.Guest);
            Assert.That(guest.TransportNotice, Is.Null, "次の対戦へ持ち越さない");
            Assert.That(guest.Notice, Is.EqualTo("未保存の勝敗があります。"));
        }
    }
}
