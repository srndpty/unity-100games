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

        [Test]
        public void StalledFrameDropsOldMenuOperation()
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

        [TestCase(false)]
        [TestCase(true)]
        public void CastTimingDoesNotDependOnFrameGrouping(bool grouped)
        {
            var flow = new ShrineFlow(new SystemicConfig { BurnTicks = 3 },
                new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            var start = flow.Tick;
            var tickSeconds = flow.TimeOf(1);
            flow.QueueCast(flow.TimeOf(start + 2) + tickSeconds / 2, Shrine.Bridge, Effect.Fire);
            flow.QueueCast(flow.TimeOf(start + 5) + tickSeconds / 2, Shrine.Bridge, Effect.Water);
            var bridge = flow.Session.World.Get(Shrine.Bridge);
            if (!grouped)
            {
                flow.Advance(flow.TimeOf(start + 2) + tickSeconds / 4);
                Assert.That(bridge.Burning, Is.False);
            }

            flow.Advance(flow.TimeOf(start + 4) + tickSeconds / 4);
            Assert.That(bridge.Burning, Is.True);
            Assert.That(bridge.Gone, Is.False);

            if (!grouped)
            {
                flow.Advance(flow.TimeOf(start + 5) + tickSeconds / 4);
                Assert.That(bridge.Gone, Is.True);
            }

            flow.Advance(flow.TimeOf(start + 6) + tickSeconds / 4);
            Assert.That(bridge.Gone, Is.True);
        }

        [Test]
        public void AbandonedRunDoesNotKeepMechanismState()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            flow.SelectEffect(Effect.Electric);
            flow.ApplyEffect(Shrine.MetalBox);
            flow.ApplyEffect(Shrine.Contact);
            Assert.That(flow.Session.DoorPowered, Is.True);
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Assert.That(flow.Clears, Is.Zero);
            Assert.That(flow.Session.DoorPowered, Is.False);

            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Session.DoorPowered, Is.False);
        }

        [Test]
        public void PauseRestartClearsShrineAndPendingPresentation()
        {
            var flow = NewFlow();
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            var previous = flow.Session;
            flow.SelectEffect(Effect.Electric);
            flow.ApplyEffect(Shrine.MetalBox);
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play));
            Assert.That(flow.Session, Is.Not.SameAs(previous));
            Assert.That(flow.Session.SourcePowered, Is.False);
            Assert.That(flow.Selected, Is.EqualTo(Effect.Fire));
            Assert.That(flow.TakeImpacts(), Is.Empty);
        }

        [Test]
        public void RecordsDistinctRoutesAndRetriesFailedFinalSave()
        {
            var config = new SystemicConfig { BurnTicks = 2 };
            var store = new MemorySaveStore();
            var flow = new ShrineFlow(config, new FlowSettings(), store);
            flow.Start(0);
            ClearRoute(flow, burned: false);
            ClearRoute(flow, burned: false);
            Assert.That(flow.Clears, Is.EqualTo(2));
            Assert.That(flow.Solutions, Is.EqualTo(1));
            var previous = store.Content;

            store.WriteFailure = "書き込み失敗";
            ClearRoute(flow, burned: true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(flow.Notice, Does.Contain("書き込み失敗"));
            Assert.That(store.Content, Is.EqualTo(previous));
            store.WriteFailure = null;
            flow.MenuClick(flow.TimeOf(flow.Tick) + 0.001, flow.MenuVersion, 1);
            flow.StepOneTick();

            var reloaded = new ShrineFlow(config, new FlowSettings(), store);
            Assert.That(reloaded.Clears, Is.EqualTo(3));
            Assert.That(reloaded.Solutions, Is.EqualTo(2));
        }

        private static void ClearRoute(ShrineFlow flow, bool burned)
        {
            Tap(flow, FlowKey.Confirm);
            flow.ReachAltar();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "仕掛けが必要");
            if (burned)
            {
                flow.SelectEffect(Effect.Fire);
                flow.ApplyEffect(Shrine.Bridge);
                flow.StepOneTick();
                flow.StepOneTick();
            }
            flow.SelectEffect(Effect.Electric);
            flow.ApplyEffect(burned ? Shrine.Channel : Shrine.MetalBox);
            flow.ApplyEffect(Shrine.Contact);
            flow.SelectEffect(Effect.Water);
            flow.ApplyEffect(Shrine.Plank);
            flow.ObserveCrossingSupport(burned ? CrossingRoute.FloatingPlank : CrossingRoute.Bridge);
            flow.ObserveCrossingBank(east: true);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Play), "祭壇への到達が必要");
            flow.ReachAltar();
            flow.ReachAltar();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void FallingDiscardsPendingCrossingAndRestartRestoresFooting()
        {
            var flow = new ShrineFlow(new SystemicConfig { BurnTicks = 1 }, new FlowSettings(),
                new MemorySaveStore());
            flow.Start(0);
            Tap(flow, FlowKey.Confirm);
            flow.ObserveCrossingSupport(CrossingRoute.Bridge);
            flow.ResetCrossing();
            flow.ObserveCrossingBank(east: true);
            Assert.That(flow.Route, Is.EqualTo(CrossingRoute.None));

            flow.SelectEffect(Effect.Fire);
            flow.ApplyEffect(Shrine.Bridge);
            flow.ApplyEffect(Shrine.Plank);
            flow.StepOneTick();
            Assert.That(Texts.Objective(flow.Session, flow.Route), Does.Contain("やり直そう"));
            Tap(flow, FlowKey.Back);
            Tap(flow, FlowKey.Down);
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Session.CanCross, Is.True);
            Assert.That(flow.Session.CrossingLost, Is.False);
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

        [TestCase(0, 1)]
        [TestCase(1, 0)]
        [TestCase(1, 3)]
        [TestCase(4, 4)]
        public void SignedContradictoryRouteRecordIsRejected(int clears, int mask)
        {
            var config = new SystemicConfig();
            Assert.That(SaveCodec.TryDecode(SaveCodec.Encode(config, clears, mask),
                config, out _, out _, out _), Is.False);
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
