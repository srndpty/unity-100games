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
        public void LaunchWaitsForThrustEvenAfterALongFrame()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.Advance(10);
            Assert.That(flow.TimeOf(flow.Tick), Is.EqualTo(10));
            for (var i = 0; i < 120; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Ship.Tick, Is.Zero);
            Tap(flow, FlowKey.ThrustToggle);
            Assert.That(flow.Ship.Altitude, Is.GreaterThan(1));
            Tap(flow, FlowKey.Retry);
            Assert.That(flow.Ship.Tick, Is.Zero);
        }

        [Test]
        public void SkippedInputsDropActionsButReleaseControls()
        {
            var flow = NewFlow();
            flow.MenuClick(0.5, 0);
            flow.Advance(1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Tick, Is.EqualTo(8));
            Tap(flow, FlowKey.Confirm);
            flow.Key(1.02, FlowKey.ThrottleDown, true);
            flow.StepOneTick();
            var throttle = flow.ThrottlePermille;
            flow.Key(1.2, FlowKey.ThrottleDown, false);
            flow.Key(1.3, FlowKey.ThrustToggle, true);
            flow.Key(1.4, FlowKey.ThrustToggle, false);
            flow.Key(1.5, FlowKey.Warp3, true);
            flow.Key(1.6, FlowKey.ThrottleDown, true);
            flow.Advance(2);
            flow.StepOneTick();
            Assert.That(flow.Ship.Tick, Is.Zero);
            Assert.That(flow.Warp, Is.EqualTo(1));
            Assert.That(flow.ThrottlePermille, Is.EqualTo(throttle));
            flow.Key(2.02, FlowKey.ThrottleDown, false);
            flow.Key(2.03, FlowKey.ThrottleDown, true);
            flow.Advance(2.1);
            Assert.That(flow.ThrottlePermille, Is.LessThan(throttle));
        }

        [Test]
        public void RetryStartsNewInputEpoch()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.Key(0.02, FlowKey.Right, true);
            flow.Key(0.02, FlowKey.ThrottleDown, true);
            flow.StepOneTick();
            flow.Key(0.04, FlowKey.Retry, true);
            flow.Key(0.041, FlowKey.ThrustToggle, true, 1);
            flow.Key(0.042, FlowKey.ThrustToggle, false, 1);
            flow.StepOneTick();
            Assert.That(flow.ThrustOn, Is.False);
            Assert.That(flow.ThrottlePermille, Is.EqualTo(1000));
            var heading = flow.Ship.Heading;
            Tap(flow, FlowKey.ThrustToggle);
            Assert.That(flow.Ship.Heading, Is.EqualTo(heading));
            Assert.That(flow.Ship.Tick, Is.EqualTo(1));
        }

        [Test]
        public void FailedFinalSaveCanBeRetriedWithoutLosingRecords()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 15000 && !pilot.Done; i++)
            {
                if (flow.Mission == 2)
                {
                    store.WriteFailure = "一時障害";
                }

                pilot.Step();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.SaveFailed, Is.True);
            Assert.That(pilot.Finish(), Is.False);
            Assert.That(flow.CurrentItems[1], Does.Contain("破棄"));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.SaveFailed, Is.True);
            store.WriteFailure = null;
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.SaveFailed, Is.False);
            var resumed = NewFlow(store);
            Tap(resumed, FlowKey.Confirm);
            Assert.That(resumed.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(resumed.TotalFlightTicks, Is.EqualTo(flow.TotalFlightTicks));
            for (var i = 0; i < Missions.Count; i++)
            {
                Assert.That(resumed.RecordAt(i)!.SameState(flow.RecordAt(i)!), Is.True);
            }
        }

        [Test]
        public void PilotRejectsChangedSaveAndPrematureFinish()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 15000 && !flow.AllCleared; i++)
            {
                pilot.Step();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Victory));
            Assert.That(pilot.Finish(), Is.False);
            store = new MemorySaveStore();
            flow = NewFlow(store);
            pilot = new Pilot(flow);
            pilot.RunToEnd();
            var records = new[] { flow.RecordAt(0), flow.RecordAt(1), flow.RecordAt(2) };
            store.Content = SaveCodec.Encode(flow.Config, records, 2, flow.Ship, flow.TotalFlightTicks + 1);
            Assert.That(pilot.Finish(), Is.False);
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
        public void CrashSaveRestartsOnPadAndKeepsElapsedTime()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.ThrustToggle);
            Tap(flow, FlowKey.ThrustToggle);
            for (var i = 0; i < 120; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Ship.Crashed, Is.True);
            Assert.That(flow.SaveNow(), Is.True);
            var resumed = NewFlow(store);
            Tap(resumed, FlowKey.Confirm);
            Assert.That(resumed.Screen, Is.EqualTo(FlowScreen.Flight));
            Assert.That(resumed.Ship.Tick, Is.Zero);
            Assert.That(resumed.TotalFlightTicks, Is.EqualTo(flow.TotalFlightTicks));
        }

        [Test]
        public void VictoryWaitsForOneLapAndFreshConfirm()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 5000 && flow.Screen != FlowScreen.Victory; i++)
            {
                pilot.Step();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Victory));
            var lap = flow.Lap!;
            var time = flow.TotalFlightTicks;
            var hash = flow.Ship.Hash();
            var start = lap.Point(0);
            Assert.That(start.X, Is.EqualTo(flow.Ship.X / (double)Spacecraft.Scale));
            var angle = 0.0;
            var previous = start;
            for (var i = 0; i < 240; i++)
            {
                Assert.That(lap.Complete, Is.False);
                Tap(flow, FlowKey.Confirm);
                var point = lap.Point(lap.Phase);
                angle += System.Math.Atan2(
                    (previous.X * point.Y) - (previous.Y * point.X),
                    (previous.X * point.X) + (previous.Y * point.Y));
                previous = point;
            }

            Assert.That(System.Math.Abs(angle), Is.EqualTo(2 * System.Math.PI).Within(0.00001));
            Assert.That(lap.Complete, Is.True);
            Assert.That(lap.Phase, Is.Zero);
            for (var i = 0; i < 600; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Victory));
            Assert.That(lap.Phase, Is.EqualTo(0.5));
            Assert.That(flow.TotalFlightTicks, Is.EqualTo(time));
            Assert.That(flow.Ship.Hash(), Is.EqualTo(hash));
            var resumed = NewFlow(store);
            Tap(resumed, FlowKey.Confirm);
            Assert.That(resumed.Mission, Is.EqualTo(1));
            Assert.That(resumed.RecordAt(0)!.Hash(), Is.EqualTo(hash));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Mission, Is.EqualTo(1));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Flight));
        }

        [Test]
        public void ResultsKeepAllThreeSnapshotsUntilReplay()
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            var loaded = NewFlow(store);
            Tap(loaded, FlowKey.Confirm);
            Assert.That(loaded.Screen, Is.EqualTo(FlowScreen.Result));
            for (var i = 0; i < 3; i++)
            {
                var record = loaded.RecordAt(i)!;
                Assert.That(record.Hash(), Is.EqualTo(flow.RecordAt(i)!.Hash()));
                Assert.That(Missions.Satisfied(i, record.Elements()), Is.True);
            }

            SaveSteps.StartOver(loaded, "もう一度");
            Assert.That(loaded.RecordAt(0), Is.Null);
            Assert.That(loaded.RecordAt(2), Is.Null);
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

            var records = new Spacecraft?[3];
            records[0] = Spacecraft.Restore(
                config, 0, 150L * Spacecraft.Scale, 25L * Spacecraft.Scale, 0, 0, 0, 300);
            var text = SaveCodec.Encode(config, records, 1, ship, 600);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var saved, out var mission, out var loaded, out _, out var reason),
                Is.True, reason);
            Assert.That(mission, Is.EqualTo(1));
            Assert.That(saved![0]!.Hash(), Is.EqualTo(records[0]!.Hash()));
            Assert.That(loaded!.Hash(), Is.EqualTo(ship.Hash()));
        }

        [Test]
        public void RejectsImpossibleTimesAndWrongFinalShip()
        {
            var config = new OrbitConfig();
            Spacecraft Orbit(long tick) => Spacecraft.Restore(
                config, 0, 150L * Spacecraft.Scale, 25L * Spacecraft.Scale, 0, 0, 0, tick);
            var records = new Spacecraft?[3];
            void Reject(int mission, Spacecraft ship, int total)
            {
                var text = SaveCodec.Encode(config, records, mission, ship, total);
                Assert.That(SaveCodec.TryDecode(text, config, out _, out _, out _, out _, out _), Is.False);
            }

            records[0] = Orbit(299);
            Reject(1, new Spacecraft(config), 300);
            records[0] = Orbit(300);
            Reject(1, Orbit(50), 349);
            Reject(1, new Spacecraft(config), 299);
            var flow = new OrbitFlow(config, new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True);
            for (var i = 0; i < Missions.Count; i++)
            {
                records[i] = flow.RecordAt(i);
            }

            Reject(2, Orbit(300), flow.TotalFlightTicks);
            Reject(2, flow.Ship, flow.TotalFlightTicks - 1);
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new OrbitConfig();
            var text = SaveCodec.Encode(config, new Spacecraft?[3], 0, new Spacecraft(config), 0);
            for (var length = 0; length < text.Length; length++)
            {
                Assert.That(
                    SaveCodec.TryDecode(text.Substring(0, length), config, out _, out _, out _, out _, out _),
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
