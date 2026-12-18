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
        public void GuestModeQueuesRpc()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Mode, Is.EqualTo(MatchMode.Guest));
            Tap(flow, FlowKey.Button1);
            Assert.That(flow.TakeOutgoing(), Is.Not.Empty);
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
