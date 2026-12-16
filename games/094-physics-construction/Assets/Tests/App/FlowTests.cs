using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class FlowTests
    {
        private static ContraptionFlow NewFlow(MemorySaveStore? store = null)
        {
            var flow = new ContraptionFlow(
                new ContraptionConfig(), new FlowSettings(), store ?? new MemorySaveStore());
            flow.Start(0);
            return flow;
        }

        private static void Tap(ContraptionFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        [Test]
        public void TitleEditRunAndBack()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(flow.Machine.HasCore, Is.True);
            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Run));
            var tick = flow.Simulation!.Tick;
            flow.StepOneTick();
            Assert.That(flow.Simulation.Tick, Is.GreaterThan(tick));
            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(flow.Simulation, Is.Null, "編集に戻ると実行は破棄される");
        }

        [Test]
        public void PlaceSelectAndErase()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Digit4);
            Assert.That(flow.Selected, Is.EqualTo(Part.Wheel));
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.CellClick(time, 2, 0, false);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(2, 0), Is.EqualTo(Part.Wheel));
            time = flow.TimeOf(flow.Tick) + 0.001;
            flow.CellClick(time, 2, 0, true);
            flow.StepOneTick();
            Assert.That(flow.Machine.At(2, 0), Is.EqualTo(Part.Empty));
        }

        [Test]
        public void OverBudgetCannotRun()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            Tap(flow, FlowKey.Digit8);
            for (var x = 0; x < 8; x++)
            {
                var time = flow.TimeOf(flow.Tick) + 0.001;
                flow.CellClick(time, x, 5, false);
                flow.StepOneTick();
            }

            Tap(flow, FlowKey.ToggleRun);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
            Assert.That(flow.Notice, Does.Contain("予算"));
        }

        [Test]
        public void FocusLostPauses()
        {
            var flow = NewFlow();
            Tap(flow, FlowKey.Confirm);
            flow.FocusLost();
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Edit));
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
        public void RoundTripReproducesMachines()
        {
            var config = new ContraptionConfig();
            var machines = new[] { Pilot.Design(0), Pilot.Design(1), Pilot.Design(2) };
            var cleared = new[] { true, false, false };
            var text = SaveCodec.Encode(config, machines, cleared, 1);
            Assert.That(
                SaveCodec.TryDecode(text, config, out var loaded, out var flags, out var challenge, out var reason),
                Is.True, reason);
            Assert.That(challenge, Is.EqualTo(1));
            Assert.That(flags, Is.EqualTo(cleared));
            Assert.That(loaded![2].TotalCost(), Is.EqualTo(machines[2].TotalCost()));
        }

        [Test]
        public void EveryTruncationIsRejected()
        {
            var config = new ContraptionConfig();
            var text = SaveCodec.Encode(
                config, new[] { new Machine(), new Machine(), new Machine() },
                new bool[3], 0);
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
        public void PilotClearsAllChallenges()
        {
            var flow = new ContraptionFlow(
                new ContraptionConfig(), new FlowSettings(), new MemorySaveStore());
            flow.Start(0);
            var pilot = new Pilot(flow);
            pilot.RunToEnd();
            Assert.That(pilot.Finish(), Is.True, string.Join(" / ", pilot.Failures));
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        [Test]
        public void PlayabilityCheck()
        {
            Assert.That(Playability.Check(new ContraptionConfig()), Is.Empty);
        }
    }
}
