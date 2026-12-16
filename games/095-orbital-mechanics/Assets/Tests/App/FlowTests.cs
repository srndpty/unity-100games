using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static OrbitFlow NewFlow(MemorySaveStore? store = null)
        {
            var flow = new OrbitFlow(new OrbitConfig(), new FlowSettings(), store ?? new MemorySaveStore());
            flow.Start(0);
            return flow;
        }

        private static void Tap(OrbitFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void TitleToFlightAndPause()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Flight));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            var tick = flow.Ship.Tick;
            flow.StepOneTick();
            Assert.That(flow.Ship.Tick, Is.EqualTo(tick), "一時停止中は進まない");
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Flight));
        }

        [Test]
        public void ThrustToggleAndWarp()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.ThrustToggle);
            Assert.That(flow.ThrustOn, Is.True);
            Assert.That(flow.Ship.Altitude, Is.GreaterThan(0), "推力で上昇する");
            Tap(flow, FlowKey.Warp3);
            Assert.That(flow.Warp, Is.EqualTo(20));
            Tap(flow, FlowKey.Prediction);
            Assert.That(flow.ShowPrediction, Is.False);
        }

        [Test]
        public void RetryResetsShip()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.ThrustToggle);
            for (var i = 0; i < 120; i++)
            {
                flow.StepOneTick();
            }

            Tap(flow, FlowKey.Retry);
            Assert.That(flow.Ship.Altitude, Is.EqualTo(1).Within(0.1));
            Assert.That(flow.ThrustOn, Is.False);
        }

        [Test]
        public void FocusLostPauses()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
        }

        [Test]
        public void CorruptSaveIsRefused()
        {
            var store = new MemorySaveStore { Content = "garbage" };
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Notice, Does.Contain("読めません"));
        }
    }

    public sealed class SaveTests
    {
        [Test]
        public void RoundTripReproducesShip()
        {
            var config = new OrbitConfig();
            var ship = new Spacecraft(config);
            for (var i = 0; i < 300; i++)
            {
                ship.Step(new FlightIntent(0, 1000, true));
            }

            var cleared = new[] { true, false, false };
            var text = SaveCodec.Encode(config, cleared, 1, ship);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var flags, out var mission, out var loaded, out var reason),
                Is.True, reason);
            Assert.That(mission, Is.EqualTo(1));
            Assert.That(flags![0], Is.True);
            Assert.That(loaded!.Hash(), Is.EqualTo(ship.Hash()));
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new OrbitConfig();
            var text = SaveCodec.Encode(config, new bool[3], 0, new Spacecraft(config));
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
        public void PilotClearsAllMissions()
        {
            var flow = new OrbitFlow(new OrbitConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new OrbitConfig()), Is.Empty);
        }
    }
}
