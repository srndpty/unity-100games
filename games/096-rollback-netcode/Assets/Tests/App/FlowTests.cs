using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static RallyFlow NewFlow(MemorySaveStore? store = null)
        {
            var flow = new RallyFlow(new PongConfig(), new FlowSettings(), store ?? new MemorySaveStore());
            flow.Start(0);
            return flow;
        }

        private static void Tap(RallyFlow flow, FlowKey key)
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
            Assert.That(flow.Mode, Is.EqualTo(MatchMode.Virtual));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = flow.Session.CurrentTick;
            flow.StepOneTick();
            Assert.That(flow.Session.CurrentTick, Is.EqualTo(tick), "一時停止中は進まない");
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void HostModeQueuesPackets()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Mode, Is.EqualTo(MatchMode.Host));
            for (var i = 0; i < 10; i++)
            {
                flow.StepOneTick();
            }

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
        public void PacketRoundTrip()
        {
            var packet = new InputPacket { Seed = 42, HashTick = 90, Hash = 0xDEADBEEF };
            packet.Inputs.Add((10, 1));
            packet.Inputs.Add((11, -1));
            packet.Inputs.Add((12, 0));
            Assert.That(PacketCodec.TryDecode(PacketCodec.Encode(packet), out var decoded), Is.True);
            Assert.That(decoded!.Seed, Is.EqualTo(42));
            Assert.That(decoded.Hash, Is.EqualTo(0xDEADBEEF));
            Assert.That(decoded.Inputs.Count, Is.EqualTo(3));
            Assert.That(decoded.Inputs[1].Input, Is.EqualTo(-1));
        }

        [Test]
        public void GarbagePacketIsRejected()
        {
            Assert.That(PacketCodec.TryDecode(new byte[] { 1, 2, 3 }, out _), Is.False);
            Assert.That(PacketCodec.TryDecode(null, out _), Is.False);
        }

        [Test]
        public void SimulatedLinkDelaysAndDrops()
        {
            var link = new SimulatedLink(
                new LinkSettings { DelayTicks = 5, JitterTicks = 0, LossPermille = 0, ReorderPermille = 0 },
                1);
            link.Send(0, new InputPacket());
            Assert.That(link.Poll(4), Is.Empty);
            Assert.That(link.Poll(5).Count, Is.EqualTo(1));

            var lossy = new SimulatedLink(
                new LinkSettings { DelayTicks = 0, JitterTicks = 0, LossPermille = 1000, ReorderPermille = 0 },
                1);
            lossy.Send(0, new InputPacket());
            Assert.That(lossy.Poll(100), Is.Empty);
            Assert.That(lossy.Dropped, Is.EqualTo(1));
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTrip()
        {
            var config = new PongConfig();
            var link = new LinkSettings { DelayTicks = 9, LossPermille = 250 };
            var text = SaveCodec.Encode(config, 3, 2, link);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var wins, out var losses, out var loaded, out var reason),
                Is.True, reason);
            Assert.That(wins, Is.EqualTo(3));
            Assert.That(losses, Is.EqualTo(2));
            Assert.That(loaded!.DelayTicks, Is.EqualTo(9));
            Assert.That(loaded.LossPermille, Is.EqualTo(250));
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new PongConfig();
            var text = SaveCodec.Encode(config, 0, 0, new LinkSettings());
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(text.Substring(0, length), config, out _, out _, out _, out _),
                    Is.False, $"length {length}");
            }
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotFinishesVirtualMatch()
        {
            var flow = new RallyFlow(new PongConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Session.RollbackCount, Is.GreaterThan(0), "疑似回線で巻き戻しが起きる");
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new PongConfig()), Is.Empty);
        }
    }
}
