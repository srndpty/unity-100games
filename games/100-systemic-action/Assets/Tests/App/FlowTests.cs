using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static ShrineFlow NewFlow() => new(
            new SystemicConfig(), new FlowSettings(), new MemorySaveStore());

        private static void Tap(ShrineFlow flow, FlowKey key)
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
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTrip()
        {
            var config = new SystemicConfig();
            var text = SaveCodec.Encode(config, 3, 2);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var clears, out var solutions, out _),
                Is.True);
            Assert.That(clears, Is.EqualTo(3));
            Assert.That(solutions, Is.EqualTo(2));
        }

        [Test]
        public void EveryTruncationRejected()
        {
            var config = new SystemicConfig();
            var text = SaveCodec.Encode(config, 3, 2);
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
        public void PilotCompletesWithTwoSolutions()
        {
            var flow = new ShrineFlow(
                new SystemicConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 600 && !pilot.Done; i++)
            {
                pilot.Step();
            }

            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Clears, Is.EqualTo(1));
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new SystemicConfig()), Is.Empty);
        }
    }
}
