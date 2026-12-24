using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static CoopFlow NewFlow(MemorySaveStore? store = null)
        {
            var flow = new CoopFlow(new CoopConfig(), new FlowSettings(), store ?? new MemorySaveStore());
            flow.Start(0);
            return flow;
        }

        private static void Tap(CoopFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void TitleToVirtualMatchAndPause()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.MyRole, Is.EqualTo(Role.Librarian));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void GuestDetectsSilentHostAndRecoversWhenRepliesResume()
        {
            var (host, guest) = Connect();
            var lastView = guest.View;
            for (var tick = 0; tick <= guest.Config.DisconnectTicks; tick++)
            {
                guest.StepOneTick();
                guest.TakeOutgoing();
            }

            Assert.That(guest.View.PartnerConnected, Is.False);
            Assert.That(guest.View.Puzzle, Is.EqualTo(lastView.Puzzle));
            Tap(guest, FlowKey.Button1);
            foreach (var packet in guest.TakeOutgoing())
            {
                Assert.That(PacketCodec.TryDecodeLink(packet, out _, out _, out _, out var payload), Is.True);
                Assert.That(PacketCodec.TryDecodeRpc(payload, out var rpc), Is.True);
                Assert.That(rpc.Kind, Is.EqualTo(RpcKind.Heartbeat));
            }

            Pump(host, guest, 24);
            Assert.That(guest.View.PartnerConnected, Is.True);
        }

        [Test]
        public void OneWayPacketLossStopsTimer()
        {
            var host = NewFlow();
            StartNetwork(host, MatchMode.Host);
            var initial = host.View.RemainingTicks;
            Pump(host, NewFlow(), host.Config.DisconnectTicks + 12);
            Assert.That(host.View.RemainingTicks, Is.EqualTo(initial), "初回の双方向疎通まで時計を止める");

            var guest = NewFlow();
            StartNetwork(guest, MatchMode.Guest);
            Pump(host, guest, 24);
            Pump(host, guest, host.Config.DisconnectTicks + 12, deliverViews: false);
            Assert.That(host.View.PartnerConnected, Is.False);
            Assert.That(guest.View.PartnerConnected, Is.False);
            var remaining = host.View.RemainingTicks;
            Pump(host, guest, 30, deliverViews: false);
            Assert.That(host.View.RemainingTicks, Is.EqualTo(remaining));
            Pump(host, guest, 24);
            Assert.That(host.View.RemainingTicks, Is.LessThan(remaining));
            Assert.That(guest.View.PartnerConnected, Is.True);
        }

        [Test]
        public void OnlineMenusKeepCommunicationAndGuestOperationsRunning()
        {
            var (host, guest) = Connect();
            Tap(host, FlowKey.Back);
            var first = host.View.SymbolOrder[0];
            Tap(guest, (FlowKey)((int)FlowKey.Button1 + first));
            Pump(host, guest, 1);
            Assert.That(host.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(host.View.SymbolProgress, Is.EqualTo(1));

            Tap(guest, FlowKey.Back);
            Tap(guest, FlowKey.Button1);
            var remaining = host.View.RemainingTicks;
            Pump(host, guest, host.Config.DisconnectTicks + 12);
            Assert.That(guest.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(host.View.SymbolProgress, Is.EqualTo(1));
            Assert.That(guest.View.PartnerConnected, Is.True);
            Assert.That(host.View.RemainingTicks, Is.LessThan(remaining));
        }

        [Test]
        public void OutOfOrderSnapshotsCannotRewindPuzzleOrSameTickDial()
        {
            var (host, guest) = Connect();
            Tap(guest, (FlowKey)((int)FlowKey.Button1 + host.View.SymbolOrder[0]));
            var oldPuzzle = SendCommand(host, guest);

            var symbols = host.View.SymbolOrder;
            for (var i = 1; i < symbols.Length; i++)
            {
                Tap(guest, (FlowKey)((int)FlowKey.Button1 + symbols[i]));
                Assert.That(guest.ReceivePacket(SendCommand(host, guest), out _), Is.True);
            }

            Assert.That(guest.View.Puzzle, Is.EqualTo(1));
            Assert.That(guest.ReceivePacket(oldPuzzle, out _), Is.False);

            var hostTick = host.Session.Tick;
            Tap(guest, FlowKey.Up);
            var oldDial = SendCommand(host, guest);
            Tap(guest, FlowKey.Up);
            var newDial = SendCommand(host, guest);
            Assert.That(host.Session.Tick, Is.EqualTo(hostTick));
            Assert.That(guest.ReceivePacket(newDial, out _), Is.True);
            Assert.That(guest.ReceivePacket(oldDial, out _), Is.False);
            Assert.That(guest.ReceivePacket(newDial, out _), Is.False);
            Assert.That(guest.View.Puzzle, Is.EqualTo(1));
            Assert.That(guest.View.DialCurrent[0], Is.EqualTo(2));
        }

        [Test]
        public void PreviousMatchRpcAndSnapshotAreRejectedAfterRematch()
        {
            var (host, guest) = Connect();
            Tap(guest, (FlowKey)((int)FlowKey.Button1 + host.View.SymbolOrder[0]));
            var oldRpc = TakeCommand(guest);
            Assert.That(host.ReceivePacket(oldRpc, out var oldView), Is.True);
            foreach (var peer in new[] { host, guest })
            {
                var mode = peer.Mode;
                Tap(peer, FlowKey.Back);
                peer.MenuClick(peer.TimeOf(peer.Tick) + 0.001, peer.MenuVersion, 1);
                peer.StepOneTick();
                StartNetwork(peer, mode);
            }

            Assert.That(guest.ReceivePacket(oldView!, out _), Is.False, "参加直後にも前試合の状態を採用しない");
            Pump(host, guest, 24);
            Assert.That(host.ReceivePacket(oldRpc, out _), Is.False);
            Assert.That(guest.ReceivePacket(oldView!, out _), Is.False);
            Assert.That(host.View.SymbolProgress, Is.Zero);
        }

        private static (CoopFlow Host, CoopFlow Guest) Connect()
        {
            var host = NewFlow();
            var guest = NewFlow();
            StartNetwork(host, MatchMode.Host);
            StartNetwork(guest, MatchMode.Guest);
            Pump(host, guest, 24);
            Assert.That(host.View.PartnerConnected, Is.True);
            Assert.That(guest.View.PartnerConnected, Is.True);
            return (host, guest);
        }

        private static void StartNetwork(CoopFlow flow, MatchMode mode)
        {
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.MenuVersion, (int)mode);
            flow.StepOneTick();
        }

        private static void Pump(CoopFlow host, CoopFlow guest, int ticks, bool deliverViews = true)
        {
            for (var tick = 0; tick < ticks; tick++)
            {
                host.StepOneTick();
                guest.StepOneTick();
                foreach (var packet in guest.TakeOutgoing())
                {
                    host.ReceivePacket(packet, out var reply);
                    if (deliverViews && reply != null)
                    {
                        guest.ReceivePacket(reply, out _);
                    }
                }

                foreach (var view in host.TakeOutgoing())
                {
                    if (deliverViews)
                    {
                        guest.ReceivePacket(view, out _);
                    }
                }
            }
        }

        private static byte[] SendCommand(CoopFlow host, CoopFlow guest)
        {
            Assert.That(host.ReceivePacket(TakeCommand(guest), out var reply), Is.True);
            return reply!;
        }

        private static byte[] TakeCommand(CoopFlow guest)
        {
            foreach (var packet in guest.TakeOutgoing())
            {
                if (PacketCodec.TryDecodeLink(packet, out _, out _, out _, out var payload) &&
                    PacketCodec.TryDecodeRpc(payload, out var rpc) && rpc.Kind != RpcKind.Heartbeat)
                {
                    return packet;
                }
            }

            throw new System.InvalidOperationException("操作パケットが送られていない。");
        }

        [Test]
        public void LongFrameDropsSkippedPressesAndKeepsClockAdvancing()
        {
            var settings = new FlowSettings();
            var flow = new CoopFlow(new CoopConfig(), settings, new MemorySaveStore());
            flow.Start(0);
            flow.Key(0.001, FlowKey.Down, true);
            flow.Key(0.4, FlowKey.Down, false);
            flow.Key(0.5, FlowKey.Confirm, true);
            flow.MenuClick(0.6, flow.MenuVersion, 3);
            flow.Advance(1);

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Tick, Is.EqualTo(settings.MaxTicksPerFrame));
            Assert.That(flow.TimeOf(flow.Tick), Is.EqualTo(1).Within(0.000001));
            flow.Key(1.001, FlowKey.Down, true);
            flow.Advance(1.02);
            Assert.That(flow.Tick, Is.EqualTo(settings.MaxTicksPerFrame + 1));
            Assert.That(flow.Cursor, Is.EqualTo(2));
        }

        [Test]
        public void TitleInputCannotOperateTheNewMatch()
        {
            var flow = NewFlow();
            var first = new CoopSession(flow.Config, 2027).ViewFor(Role.Librarian).SymbolOrder[0];
            var key = (FlowKey)((int)FlowKey.Button1 + first);
            flow.MenuClick(0.001, flow.MenuVersion, (int)MatchMode.VirtualOperator);
            flow.Key(0.002, key, true);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.View.SymbolProgress, Is.Zero);

            flow.Key(0.020, key, true);
            flow.StepOneTick();
            Assert.That(flow.View.SymbolProgress, Is.Zero);
            flow.Key(0.035, key, false);
            flow.StepOneTick();
            Tap(flow, key);
            Assert.That(flow.View.SymbolProgress, Is.EqualTo(1));
        }

        [Test]
        public void FailedClearSaveCanBeRetriedFromResult()
        {
            var store = new MemorySaveStore { WriteFailure = "書き込み不可" };
            var flow = NewFlow(store);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True);
            Assert.That(flow.Notice, Does.Contain("書き込み不可"));
            Assert.That(NewFlow(store).Clears, Is.Zero);

            store.WriteFailure = null;
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.MenuVersion, 2);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Notice, Is.Null);
            Assert.That(store.Writes, Is.EqualTo(1));
            Assert.That(NewFlow(store).Clears, Is.EqualTo(1));
        }

        [Test]
        public void UnreadableSaveIsPreservedUntilSuccessfulExplicitRetry()
        {
            var original = SaveCodec.Encode(new CoopConfig(), 12);
            var store = new MemorySaveStore { Content = original, ReadFailure = "ロック中" };
            var flow = NewFlow(store);
            Assert.That(flow.Notice, Does.Contain("ロック中"));

            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True);
            Assert.That(flow.Notice, Does.Contain("ロック中"));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(original));

            store.ReadFailure = null;
            store.WriteFailure = "書き込み不可";
            RetrySave(flow);
            Assert.That(flow.Notice, Does.Contain("書き込み不可"));
            Assert.That(store.Content, Is.EqualTo(original));

            store.WriteFailure = null;
            RetrySave(flow);
            Assert.That(flow.Notice, Is.Null);
            Assert.That(store.Writes, Is.EqualTo(1));
            Assert.That(NewFlow(store).Clears, Is.EqualTo(13));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InvalidExistingSaveIsNeverOverwrittenByClearOrRetry(bool differentFingerprint)
        {
            var original = differentFingerprint
                ? SaveCodec.Encode(new CoopConfig { DisconnectTicks = 60 }, 12)
                : "壊れた成績";
            var store = new MemorySaveStore { Content = original };
            var flow = NewFlow(store);
            Assert.That(flow.Notice, Does.Contain("読み込めません"));
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True);

            RetrySave(flow);
            Assert.That(flow.Notice, Does.Contain("読み込めません"));
            Assert.That(store.Writes, Is.Zero);
            Assert.That(store.Content, Is.EqualTo(original));
        }

        private static void RetrySave(CoopFlow flow)
        {
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.MenuVersion, 2);
            flow.StepOneTick();
        }

        [Test]
        public void FocusLostPauses()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }
    }

    public sealed class NetTests
    {
        [Test]
        public void RpcRoundTrip()
        {
            var rpc = new Rpc(Role.Operator, 123, RpcKind.TurnDial, 2, -1);
            Assert.That(PacketCodec.TryDecodeRpc(PacketCodec.EncodeRpc(rpc), out var decoded), Is.True);
            Assert.That(decoded.From, Is.EqualTo(Role.Operator));
            Assert.That(decoded.Sequence, Is.EqualTo(123));
            Assert.That(decoded.Kind, Is.EqualTo(RpcKind.TurnDial));
            Assert.That(decoded.Delta, Is.EqualTo(-1));
        }

        [Test]
        public void ViewRoundTripKeepsSecretsHidden()
        {
            var session = new CoopSession(new CoopConfig(), 42);
            var guestView = session.ViewFor(Role.Operator);
            Assert.That(
                PacketCodec.TryDecodeView(PacketCodec.EncodeView(guestView), out var decoded),
                Is.True);
            Assert.That(decoded!.SymbolOrder, Is.Empty);
            Assert.That(decoded.DialTarget, Is.EqualTo(new[] { -1, -1, -1 }));
            Assert.That(decoded.MySwitchOrder.Length, Is.EqualTo(4));
        }

        [Test]
        public void GarbageIsRejected()
        {
            Assert.That(PacketCodec.TryDecodeRpc(new byte[] { 1, 2 }, out _), Is.False);
            Assert.That(PacketCodec.TryDecodeView(new byte[] { 1, 2 }, out _), Is.False);
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTrip()
        {
            var config = new CoopConfig();
            var text = SaveCodec.Encode(config, 5);
            Assert.That(SaveCodec.TryDecode(text, config, out var clears, out var reason), Is.True, reason);
            Assert.That(clears, Is.EqualTo(5));
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new CoopConfig();
            var text = SaveCodec.Encode(config, 0);
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(text.Substring(0, length), config, out _, out _),
                    Is.False, $"length {length}");
            }
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotEscapesWithVirtualPartner()
        {
            var flow = new CoopFlow(new CoopConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Clears, Is.EqualTo(1));
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new CoopConfig()), Is.Empty);
        }
    }
}
