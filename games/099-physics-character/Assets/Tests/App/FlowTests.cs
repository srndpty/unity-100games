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

        [Test]
        public void FrameStallDropsSkippedPressReleaseAndClick()
        {
            var flow = NewFlow();
            flow.Start(0);
            flow.Key(0.3, FlowKey.Confirm, true);
            flow.Key(0.4, FlowKey.Confirm, false);
            flow.MenuClick(0.5, flow.MenuVersion, 0);
            flow.Advance(1);
            flow.Advance(1.1);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
        }

        [Test]
        public void ClearTimeCountsStalledFramesAndExcludesPause()
        {
            var config = new GripConfig();
            var store = new MemorySaveStore();
            var flow = new GripFlow(config, new FlowSettings(), store);
            flow.Start(0);
            flow.MenuClick(0, flow.MenuVersion, 0);
            flow.Advance(1);
            Assert.That(flow.Tick, Is.EqualTo(8));
            Assert.That(flow.Session.ElapsedTicks, Is.EqualTo(60));

            flow.FocusLost(1.25);
            flow.Advance(4);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Assert.That(flow.Session.ElapsedTicks, Is.EqualTo(75));

            flow.MenuClick(4, flow.MenuVersion, 0);
            flow.Advance(4.125);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Session.ElapsedTicks, Is.EqualTo(82));
            flow.ObserveSwitch(true);
            flow.ObserveSection(0, 4.125);
            flow.ObserveSection(1, 4.125);
            flow.ObserveSection(2, 4.5);
            flow.Advance(10);

            Assert.That(flow.Session.ElapsedTicks, Is.EqualTo(105));
            Assert.That(new GripFlow(config, new FlowSettings(), store).BestTicks, Is.EqualTo(105));
        }

        [Test]
        public void TransitionRejectsQueuedConfirmFromPreviousScreen()
        {
            var flow = NewFlow();
            flow.Start(0);
            flow.MenuClick(0.001, flow.MenuVersion, 1);
            flow.Key(0.002, FlowKey.Confirm, true);
            flow.StepOneTick();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.HowTo));
            flow.Key(flow.TimeOf(flow.Tick) + 0.001, FlowKey.Confirm, false);
            flow.StepOneTick();
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
        }

        [Test]
        public void PausedRunCanBeAbandonedAndRestartsFromTheEntrance()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            flow.ObserveSwitch(true);
            flow.ObserveSection(0);
            var oldSession = flow.Session;
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Clears, Is.Zero);

            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Session, Is.Not.SameAs(oldSession));
            Assert.That(flow.Session.Section, Is.Zero);
            Assert.That(flow.Session.DoorOpen, Is.False);
        }

        [Test]
        public void ResultIgnoresDuplicateGoalAndRematchStartsFresh()
        {
            var store = new MemorySaveStore();
            var flow = new GripFlow(new GripConfig(), new FlowSettings(), store);
            flow.Start(0);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 600 && !pilot.Done; i++)
            {
                pilot.Step();
            }

            Assert.That(pilot.Finish(), Is.True);
            flow.ObserveSection(2);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Clears, Is.EqualTo(1));
            Assert.That(store.Writes, Is.EqualTo(1));

            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Session.Finished, Is.False);
            Assert.That(flow.Session.Section, Is.Zero);
            Assert.That(flow.Clears, Is.EqualTo(1));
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

        [TestCase(0, 1)]
        [TestCase(1, 0)]
        [TestCase(-1, 1)]
        [TestCase(1, 1000001)]
        public void SignedContradictionOrOutOfRangeIsRejected(int best, int clears)
        {
            var config = new GripConfig();
            Assert.That(SaveCodec.TryDecode(
                SaveCodec.Encode(config, best, clears), config, out _, out _, out _), Is.False);
        }

        [Test]
        public void FinalWriteFailureCanBeRetriedAndReloaded()
        {
            var config = new GripConfig();
            var previous = SaveCodec.Encode(config, 3600, 2);
            var store = new MemorySaveStore { Content = previous, WriteFailure = "書き込み失敗" };
            var flow = new GripFlow(config, new FlowSettings(), store);
            flow.Start(0);
            var pilot = new Pilot(flow);
            for (var i = 0; i < 600 && !pilot.Done; i++)
            {
                pilot.Step();
            }

            Assert.That(pilot.Finish(), Is.True);
            Assert.That(flow.Notice, Does.Contain("書き込み失敗"));
            Assert.That(flow.CurrentItems, Does.Contain("保存を再試行"));
            Assert.That(store.Content, Is.EqualTo(previous));
            Assert.That(store.Writes, Is.Zero);

            store.WriteFailure = null;
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.MenuVersion, 1);
            flow.StepOneTick();
            Assert.That(flow.Notice, Is.Null);
            Assert.That(store.Writes, Is.EqualTo(1));
            var reloaded = new GripFlow(config, new FlowSettings(), store);
            Assert.That(reloaded.BestTicks, Is.EqualTo(flow.Session.ElapsedTicks));
            Assert.That(reloaded.Clears, Is.EqualTo(3));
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
