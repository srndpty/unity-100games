using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>確定した決着だけを 1 回数えることと、回線の設定の反映。</summary>
    public sealed class MatchRecordTests
    {
        private const string Locked = "ロック中";

        // ---- ロールバック ----

        /// <summary>
        /// 相手の入力が届かない間は予測で決着しても、数えず、保存せず、画面も移らない。
        /// 遅れて届いた入力で決着が取り消されたら、その後の本当の決着だけを 1 回数える。
        /// </summary>
        [Test]
        public void PredictedFinishThatIsRolledBackIsNeverRecorded()
        {
            var cancelled = 0;
            var flipped = 0;
            var seen = 0;
            for (var cut = 60; cut < 140; cut++)
            {
                foreach (var early in new[] { 1, 4, 8 })
                {
                    var (me, peer, store) = Connected();
                    var predicted = (int?)null;
                    var undone = false;
                    for (var tick = 0; tick < 1200 && me.Screen != FlowScreen.Result; tick++)
                    {
                        // 相手は球を避けておき、届かなくなった少し後から戻って返す。届くまでは「避けたまま負ける」という予測になる
                        SaveSteps.Steer(peer, tick >= cut + early);
                        SaveSteps.Steer(me, !undone);
                        me.StepOneTick();
                        peer.StepOneTick();
                        SaveSteps.Exchange(me, peer);
                        if (tick >= cut && tick < cut + 15) { peer.TakeOutgoing(); } else { SaveSteps.Exchange(peer, me); }
                        var state = me.Session.State;
                        if (state.Finished && !me.Session.ConfirmedFinished)
                        {
                            predicted ??= state.Winner;
                            Assert.That(me.Screen, Is.EqualTo(FlowScreen.Play));
                            Assert.That(store.WriteCalls + me.Wins + me.Losses, Is.Zero, "予測の決着を数えた");
                            Assert.That(me.HasUnsaved, Is.False);
                        }
                        else if (predicted.HasValue && !state.Finished) { undone = true; }
                    }

                    if (predicted.HasValue) { seen++; }
                    if (!undone || me.Screen != FlowScreen.Result) { continue; }
                    cancelled++;
                    if (me.Session.State.Winner != predicted) { flipped++; }
                    Assert.That(store.WriteCalls, Is.EqualTo(1));
                    Assert.That(SaveSteps.Stored(store.Content), Is.EqualTo(me.Won ? (1, 0) : (0, 1)));
                }
            }

            Assert.That(cancelled, Is.Positive, $"{seen} 回の予測の決着で、取り消される決着が一度も起きなかった");
            Assert.That(flipped, Is.Positive, $"{seen}・{cancelled}：勝者が入れ替わる決着が一度も起きなかった");
        }

        /// <summary>自分だけが確定しても、相手の最終状態を確かめるまでは数えない。確かめた Tick に 1 回だけ数える。</summary>
        [Test]
        public void LocalConfirmationAloneIsNotEnough()
        {
            var (me, peer, store) = Connected();
            PlayUntilOnlyIHaveConfirmed(me, peer);
            for (var i = 0; i < 100; i++)
            {
                peer.StepOneTick();
                foreach (var packet in peer.TakeOutgoing()) { me.ReceivePacket(WithoutFinish(packet), out _); }
                me.StepOneTick();
            }

            Assert.That(me.Session.ConfirmedFinished, Is.True);
            Assert.That((me.Screen, store.WriteCalls, me.Wins + me.Losses), Is.EqualTo((FlowScreen.Play, 0, 0)));
            peer.StepOneTick();
            SaveSteps.Exchange(peer, me);
            Assert.That(store.WriteCalls, Is.Zero, "受信の間には保存しない");
            me.StepOneTick();
            Assert.That((me.Screen, store.WriteCalls, me.Wins + me.Losses), Is.EqualTo((FlowScreen.Result, 1, 1)));
        }

        // ---- 同期の失敗 ----

        [Test]
        public void FailedMatchesAreNeverRecorded(
            [Values("最終ハッシュ", "最終 Tick", "途中のハッシュ", "最終待ちの切断", "途中の切断", "通信の失敗", "最終待ちの通信の失敗")] string kind,
            [Values("正常", "ロック", "未保存")] string before)
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            if (before == "ロック") { store.Memory.ReadFailure = Locked; }
            var me = SaveSteps.NewFlow(store);
            if (before == "未保存")
            {
                store.Memory.WriteFailure = "書き込み不可";
                SaveSteps.Win(me, won: true);
            }

            var (calls, shown) = (store.WriteCalls, SaveSteps.Shown(me));
            var peer = SaveSteps.NewFlow(new MemorySaveStore());
            SaveSteps.Begin(me);
            SaveSteps.Begin(peer, MatchMode.Guest);
            me.TakeEvents();
            for (var i = 0; i < 1500 && me.Screen == FlowScreen.Play; i++)
            {
                SaveSteps.Steer(me, true);
                SaveSteps.Steer(peer, false);
                me.StepOneTick();
                peer.StepOneTick();
                SaveSteps.Exchange(me, peer);
                var waiting = me.Session.ConfirmedFinished;
                if ((kind == "通信の失敗" && i == 60) || (kind == "最終待ちの通信の失敗" && waiting)) { me.FailTransport("切れた"); }
                foreach (var data in peer.TakeOutgoing())
                {
                    if ((kind == "途中の切断" && i > 60) || (kind == "最終待ちの切断" && waiting)) { continue; }
                    PacketCodec.TryDecode(data, out var packet);
                    if (kind.StartsWith("最終待ち", StringComparison.Ordinal)) { packet!.FinishTick = -1; }
                    else if (packet!.FinishTick >= 0 && kind == "最終ハッシュ") { packet.FinishHash ^= 1; }
                    else if (packet.FinishTick >= 0 && kind == "最終 Tick") { packet.FinishTick--; }
                    else if (packet.HashTick >= 0 && kind == "途中のハッシュ") { packet.Hash ^= 1; }
                    me.ReceivePacket(PacketCodec.Encode(packet), out var reply);
                    if (reply != null) { peer.ReceivePacket(reply, out _); }
                }
            }

            Assert.That(me.Screen, Is.EqualTo(FlowScreen.SyncFailed));
            for (var i = 0; i < 50; i++) { me.StepOneTick(); }
            Assert.That(store.WriteCalls, Is.EqualTo(calls));
            Assert.That(SaveSteps.Shown(me), Is.EqualTo(shown));
            Assert.That(me.HasUnsaved, Is.EqualTo(before == "未保存"));
            var events = me.TakeEvents();
            Assert.That(events, Has.No.Member(FlowEvent.Goal));
            Assert.That(events, Has.No.Member(FlowEvent.Saved).And.No.Member(FlowEvent.SaveFailed));
            Assert.That(me.MatchNotice, Is.Not.Null.And.Not.Empty);
            Assert.That(me.Notice, Is.EqualTo(before switch
            {
                "ロック" => "元の記録を読めていません。",
                "未保存" => "未保存の成績があります。",
                _ => null,
            }), "同期の失敗とは別に出す");
            Assert.That(me.CurrentItems, Is.EqualTo(Texts.ResultItems), "結果の画面とは混ざらない");

            // タイトルへ戻れば、試合の失敗は消え、保存の操作ができる
            SaveSteps.Choose(me, SaveSteps.ToTitle);
            Assert.That(me.MatchNotice, Is.Null);
            Assert.That(me.CurrentItems.Contains(SaveSteps.Retry), Is.EqualTo(before == "未保存"));
            Assert.That(me.CurrentItems.Contains(SaveSteps.Reread), Is.EqualTo(before == "ロック"));
        }

        [Test]
        public void LongTransportReasonIsShortenedToOneLine()
        {
            var flow = SaveSteps.NewFlow(new ProbeStore());
            SaveSteps.Begin(flow);
            flow.FailTransport("一行目\n" + new string('長', 500));
            Assert.That(flow.MatchNotice!.Length, Is.LessThan(200));
            Assert.That(flow.MatchNotice.Contains('\n'), Is.False);
            Assert.That(flow.MatchNotice.Contains("一行目", StringComparison.Ordinal), Is.True);
        }

        // ---- 再送・再戦 ----

        /// <summary>全てのパケットが 3 回ずつ届き、決着の後も届き続けても、1 試合は 1 回。保存の例外と再試行を挟んでも同じ。</summary>
        [Test]
        public void ResentFinalPacketsAreCountedOnce([Values(true, false)] bool throws)
        {
            var (me, peer, store) = Connected(SaveSteps.Saved(7, 3));
            store.WriteThrows = throws;
            var old = new List<byte[]>();
            for (var i = 0; i < 1200 && (me.Screen != FlowScreen.Result || peer.Screen != FlowScreen.Result); i++)
            {
                SaveSteps.Steer(me, true);
                SaveSteps.Steer(peer, false);
                SaveSteps.Catch(me.StepOneTick);
                peer.StepOneTick();
                SaveSteps.Exchange(me, peer);
                foreach (var packet in peer.TakeOutgoing())
                {
                    old.Add(packet);
                    for (var copy = 0; copy < 3; copy++) { SaveSteps.Deliver(packet, peer, me); }
                }
            }

            void Late()
            {
                foreach (var packet in old.Skip(old.Count - 30)) { me.ReceivePacket(packet, out _); }
                SaveSteps.Catch(me.StepOneTick);
            }

            for (var i = 0; i < 50; i++) { Late(); }
            Assert.That((SaveSteps.Shown(me), store.WriteCalls), Is.EqualTo(((8, 3), 1)));
            if (throws)
            {
                SaveSteps.Catch(() => SaveSteps.Choose(me, SaveSteps.Retry));
                Late();
                store.WriteThrows = false;
                SaveSteps.Choose(me, SaveSteps.Retry);
                Late();
            }

            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(8, 3)));

            // 次の試合に、前の試合の最終パケットが混ざっても数えない
            SaveSteps.Begin(me);
            SaveSteps.Begin(peer, MatchMode.Guest);
            for (var i = 0; i < 30; i++)
            {
                peer.StepOneTick();
                SaveSteps.Exchange(peer, me);
                Late();
                SaveSteps.Exchange(me, peer);
            }

            Assert.That((me.Screen, SaveSteps.Shown(me)), Is.EqualTo((FlowScreen.Play, (8, 3))));
            SaveSteps.Play(me, peer, won: false);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(8, 4)));
        }

        /// <summary>
        /// 先に決着した側が確認を開いても、相手が決着を確かめるための最終パケットを送り続ける。
        /// 開いたまま相手が次の試合を始めたり、通信が切れたりしても、確認には答えられる。
        /// </summary>
        [Test]
        public void ConfirmationDoesNotStopTheFinalPackets(
            [Values(true, false)] bool askerHosts, [Values("そのまま", "相手が再戦", "切断", "通信の失敗")] string then,
            [Values(true, false)] bool remake)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var peerStore = new ProbeStore();
            var (me, peer) = (SaveSteps.NewFlow(store), SaveSteps.NewFlow(peerStore));
            SaveSteps.Begin(me, askerHosts ? MatchMode.Host : MatchMode.Guest);
            SaveSteps.Begin(peer, askerHosts ? MatchMode.Guest : MatchMode.Host);
            byte[]? spoiled = null;
            for (var i = 0; i < 1200 && me.Screen != FlowScreen.Result; i++)
            {
                SaveSteps.Steer(me, false);
                SaveSteps.Steer(peer, true);
                me.StepOneTick();
                peer.StepOneTick();
                foreach (var packet in me.TakeOutgoing())
                {
                    // 相手には、決着の知らせだけがまだ届いていない
                    PacketCodec.TryDecode(packet, out var decoded);
                    SaveSteps.Deliver(decoded!.Kind == PacketKind.Input ? WithoutFinish(packet) : packet, me, peer);
                }

                foreach (var packet in peer.TakeOutgoing())
                {
                    PacketCodec.TryDecode(packet, out var decoded);
                    SaveSteps.Deliver(packet, peer, me);
                    if (decoded!.HashTick < 0) { continue; }
                    decoded.Hash ^= 1;
                    spoiled = PacketCodec.Encode(decoded);
                }
            }

            Assert.That((me.Screen, peer.Screen), Is.EqualTo((FlowScreen.Result, FlowScreen.Play)));
            SaveSteps.Choose(me, SaveSteps.Remake);
            Assert.That((me.Screen, me.UsesUdp), Is.EqualTo((FlowScreen.RemakeConfirm, true)));
            for (var i = 0; i < 10; i++)
            {
                me.StepOneTick();
                peer.StepOneTick();
                SaveSteps.Exchange(me, peer);
                SaveSteps.Exchange(peer, me);

                // 決着した試合には、食い違うハッシュが届いてももう当てない
                Assert.That(me.ReceivePacket(spoiled!, out _), Is.True);
            }

            Assert.That((peer.Screen, peer.Won), Is.EqualTo((FlowScreen.Result, true)), "確認の間も相手が決着する");
            Assert.That(SaveSteps.Stored(peerStore.Content), Is.EqualTo((1, 0)));
            if (then == "通信の失敗") { me.FailTransport("切れた"); }
            if (then == "相手が再戦") { SaveSteps.Begin(peer, peer.Mode); }
            for (var i = 0; i < 400; i++)
            {
                me.StepOneTick();
                peer.StepOneTick();
                if (then == "切断") { me.TakeOutgoing(); continue; }
                SaveSteps.Exchange(me, peer);
                SaveSteps.Exchange(peer, me);
            }

            Assert.That(me.Screen, Is.EqualTo(FlowScreen.RemakeConfirm), "確認を勝手に閉じない");
            Assert.That(me.MatchNotice, Is.Null, "決着した試合を同期失敗にしない");
            Assert.That(me.UsesUdp, Is.EqualTo(then != "通信の失敗"));
            Assert.That(store.WriteCalls, Is.Zero);
            SaveSteps.Choose(me, remake ? SaveSteps.RemakeYes : SaveSteps.Cancel);
            Assert.That(me.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(store.Content, Is.EqualTo(remake ? SaveSteps.Saved(0, 1, SaveSteps.Default) : SaveSteps.Broken));

            // その後の再戦もふだんどおり
            if (then == "相手が再戦") { SaveSteps.Choose(peer, SaveSteps.ToTitleFromPlay(peer)); }
            SaveSteps.Begin(me);
            SaveSteps.Begin(peer, askerHosts ? MatchMode.Guest : MatchMode.Host);
            SaveSteps.Play(me, peer, won: true);
            Assert.That(SaveSteps.Shown(me), Is.EqualTo((1, 1)));
        }

        // ---- 回線の設定 ----

        /// <summary>遊んでいる間に記録が読めるようになっても、今の対戦は始めた時の設定のまま。次の対戦から元の設定になる。</summary>
        [Test]
        public void RecoveredSettingsApplyFromTheNextMatch()
        {
            var plain = SaveSteps.NewFlow(new ProbeStore());
            var healthy = SaveSteps.NewFlow(new ProbeStore(SaveSteps.Saved(7, 3)));
            var store = new ProbeStore(SaveSteps.Saved(7, 3));
            store.Memory.ReadFailure = Locked;
            var flow = SaveSteps.NewFlow(store);
            var expected = Virtual(plain, null);
            Assert.That(Virtual(healthy, null), Is.Not.EqualTo(expected), "設定が違えば進み方も違う");
            Assert.That(Virtual(flow, () => store.Memory.ReadFailure = null), Is.EqualTo(expected));
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(flow.Wins, flow.Losses)), "決着で合算され、設定も残る");
            Assert.That(SaveSteps.Link(flow), Is.EqualTo(SaveSteps.Tuned));
            Assert.That(Virtual(flow, null), Is.EqualTo(Virtual(healthy, null)), "次の対戦は、最初から読めていたときと同じ");
        }

        /// <summary>仮想相手との 1 試合の進み方を並べる。</summary>
        private static string[] Virtual(RallyFlow flow, Action? midway)
        {
            SaveSteps.Begin(flow, MatchMode.Virtual);
            var start = flow.Tick;
            flow.TakeEvents();
            var lines = new List<string>();
            for (var i = 0; i < 6000 && flow.Screen == FlowScreen.Play; i++)
            {
                if (i == 40) { midway?.Invoke(); }
                SaveSteps.Steer(flow, false);
                flow.StepOneTick();
                var session = flow.Session;
                lines.Add($"{flow.Tick - start} {session.Hash()} {session.ConfirmedStateTick} {session.RollbackCount} {session.MaxRollbackTicks} {session.PredictionMisses}");
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            return lines.ToArray();
        }

        [Test]
        public void SettingsAreHandedOutAsCopies()
        {
            var store = new ProbeStore(SaveSteps.Saved(7, 3, (0, 0, 0, 0)));
            var flow = SaveSteps.NewFlow(store);
            Assert.That(SaveSteps.Link(flow), Is.EqualTo((0, 0, 0, 0)), "全て 0 も正しい設定");
            flow.Link.DelayTicks = 99;
            SaveSteps.Win(flow, won: true);
            Assert.That(store.Content, Is.EqualTo(SaveSteps.Saved(8, 3, (0, 0, 0, 0))));
        }

        /// <summary>設定のない新しい記録は既定値で作る。成績は片方が上限でも、もう片方を数え続ける。</summary>
        [Test]
        public void LimitsAndNewRecords()
        {
            var fresh = new ProbeStore();
            SaveSteps.Win(SaveSteps.NewFlow(fresh), won: false);
            Assert.That(fresh.Content, Is.EqualTo(SaveSteps.Saved(0, 1, SaveSteps.Default)));
            var full = new ProbeStore(SaveSteps.Saved(1000000, 999999, (120, 60, 1000, 1000)));
            var flow = SaveSteps.NewFlow(full);
            SaveSteps.Win(flow, won: true);
            SaveSteps.Win(flow, won: false);
            SaveSteps.Win(flow, won: false);
            Assert.That(full.Content, Is.EqualTo(SaveSteps.Saved(1000000, 1000000, (120, 60, 1000, 1000))));
        }

        private static (RallyFlow Me, RallyFlow Peer, ProbeStore Store) Connected(string? content = null)
        {
            var store = new ProbeStore(content);
            var (me, peer) = (SaveSteps.NewFlow(store), SaveSteps.NewFlow(new MemorySaveStore()));
            SaveSteps.Begin(me);
            SaveSteps.Begin(peer, MatchMode.Guest);
            for (var i = 0; i < 3; i++)
            {
                peer.StepOneTick();
                SaveSteps.Exchange(peer, me);
            }

            return (me, peer, store);
        }

        private static void PlayUntilOnlyIHaveConfirmed(RallyFlow me, RallyFlow peer)
        {
            for (var i = 0; i < 1200 && !me.Session.ConfirmedFinished; i++)
            {
                SaveSteps.Steer(me, true);
                SaveSteps.Steer(peer, false);
                me.StepOneTick();
                peer.StepOneTick();
                SaveSteps.Exchange(me, peer);
                foreach (var packet in peer.TakeOutgoing()) { SaveSteps.Deliver(WithoutFinish(packet), peer, me); }
            }
        }

        private static byte[] WithoutFinish(byte[] data)
        {
            Assert.That(PacketCodec.TryDecode(data, out var packet), Is.True);
            packet!.FinishTick = -1;
            return PacketCodec.Encode(packet);
        }
    }
}
