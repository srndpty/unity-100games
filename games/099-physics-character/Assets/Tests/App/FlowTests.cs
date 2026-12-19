using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static GripFlow NewFlow() => new(
            new GripConfig(), new FlowSettings(), new MemorySaveStore());

        private static void Tap(GripFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void TitleToPlayAndPause()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void RunawayObservationResets()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.ObserveBody(new BodyObservation(0, 1, 0, 5)), Is.EqualTo(-1));
            Assert.That(flow.ObserveBody(new BodyObservation(0, -20, 0, 0)), Is.EqualTo(0));
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTrip()
        {
            var config = new GripConfig();
            var text = SaveCodec.Encode(config, 3600, 2);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var best, out var clears, out _),
                Is.True);
            Assert.That(best, Is.EqualTo(3600));
            Assert.That(clears, Is.EqualTo(2));
        }

        [Test]
        public void EveryTruncationRejected()
        {
            var config = new GripConfig();
            var text = SaveCodec.Encode(config, 3600, 2);
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(text.Substring(0, length), config, out _, out _, out _),
                    Is.False,
                    $"長さ {length}");
            }
        }
    }

    public sealed class PilotTests
    {
        [Test]
        public void PilotCompletesStateMachine()
        {
            var flow = new GripFlow(
                new GripConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 600 && !pilot.Done; i++)
            {
                pilot.Step();
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Clears, Is.EqualTo(1));
            Assert.That(flow.BestTicks, Is.GreaterThan(0));
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new GripConfig()), Is.Empty);
        }
    }
}
