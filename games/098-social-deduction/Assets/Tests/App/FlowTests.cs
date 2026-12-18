using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static DeductionFlow NewFlow() => new(
            new DeductionConfig(), new FlowSettings(), new MemorySaveStore());

        private static void Tap(DeductionFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void TitleToMatchAndPause()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void FocusLossPauses()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }
    }

    public sealed class NetTests
    {
        [Test]
        public void ActionRoundTrip()
        {
            var packet = PacketCodec.EncodeAction(
                new PlayerAction(1, 42, ActionKind.Vote, 3));
            Assert.That(PacketCodec.TryDecodeAction(packet, out var action), Is.True);
            Assert.That(action.Player, Is.EqualTo(1));
            Assert.That(action.Sequence, Is.EqualTo(42));
            Assert.That(action.Arg, Is.EqualTo(3));
        }

        [Test]
        public void ViewRoundTripKeepsRoleSecret()
        {
            var session = new DeductionSession(new DeductionConfig(), 2026);
            var crew = 0;
            while (session.ViewFor(crew).IAmImpostor)
            {
                crew++;
            }

            var packet = PacketCodec.EncodeView(session.ViewFor(crew));
            var text = System.Text.Encoding.UTF8.GetString(packet);
            Assert.That(PacketCodec.TryDecodeView(packet, out var view), Is.True);
            Assert.That(view.IAmImpostor, Is.False);
            Assert.That(view.ImpostorId, Is.EqualTo(-1));
            Assert.That(text, Does.Not.Contain("impostor"));
        }

        [Test]
        public void GarbageRejected()
        {
            Assert.That(
                PacketCodec.TryDecodeAction(new byte[] { 1, 2, 3 }, out _), Is.False);
            Assert.That(
                PacketCodec.TryDecodeView(System.Text.Encoding.UTF8.GetBytes("VIEW|x"), out _),
                Is.False);
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTrip()
        {
            var config = new DeductionConfig();
            var text = SaveCodec.Encode(config, 3, 2);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var crew, out var impostor, out _),
                Is.True);
            Assert.That(crew, Is.EqualTo(3));
            Assert.That(impostor, Is.EqualTo(2));
        }

        [Test]
        public void EveryTruncationRejected()
        {
            var config = new DeductionConfig();
            var text = SaveCodec.Encode(config, 3, 2);
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(
                        text.Substring(0, length), config, out _, out _, out _),
                    Is.False,
                    $"長さ {length}");
            }
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotFinishesMatch()
        {
            var flow = new DeductionFlow(
                new DeductionConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 60 * 900 && !pilot.Done; i++)
            {
                pilot.Step();
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.CrewWins + flow.ImpostorWins, Is.EqualTo(1));
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new DeductionConfig()), Is.Empty);
        }
    }
}
