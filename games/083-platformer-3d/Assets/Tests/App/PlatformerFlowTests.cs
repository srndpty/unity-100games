using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PlatformerFlowTests
    {
        private static readonly int[] _forwardTicks = { 2, 3, 4, 5 };
        private static readonly int[] _jumpTicks = { 4 };

        [Test]
        public void LongStallDropsOldTicksAndKeepsHeldMovement()
        {
            var flow = new PlatformerFlow();
            flow.Toggle(0);
            flow.Enqueue(0.01, PlatformerKey.Forward, true);
            flow.Enqueue(0.02, PlatformerKey.Jump, true);
            flow.EnqueueLook(0.03, 42f, 3f);
            flow.Advance(60, intent =>
            {
                Assert.That(intent.Forward, Is.EqualTo(1));
                Assert.That(intent.Jump, Is.False);
                Assert.That(intent.LookX, Is.Zero);
            });
            Assert.That(flow.Round.Ticks, Is.EqualTo(PlatformerFlow.MaxTicksPerAdvance));
            Assert.That(flow.DroppedTicks, Is.EqualTo(3592));
            flow.Advance(60.02, _ => { });
            Assert.That(flow.Round.Ticks, Is.EqualTo(9));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => flow.Advance(double.PositiveInfinity, _ => { }));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => flow.Toggle(double.NaN));
        }

        [Test]
        public void TimestampOrderAndEqualTimeArrivalOrderArePreserved()
        {
            var flow = new PlatformerFlow();
            flow.Toggle(0);
            flow.SynchronizeKeys(false, false, false, false, true);
            flow.Enqueue(0.05, PlatformerKey.Forward, false);
            flow.EnqueueLook(0.03, 15, -5);
            flow.Enqueue(0.01, PlatformerKey.Forward, true);
            flow.Enqueue(0.02, PlatformerKey.Jump, true);
            flow.Enqueue(0.03, PlatformerKey.Forward, false);
            flow.Enqueue(0.03, PlatformerKey.Forward, true);
            var intents = new List<MoveIntent>();
            flow.Advance(0.05, intents.Add);
            Assert.That(intents[0].Forward, Is.EqualTo(1));
            Assert.That(intents[1].Forward, Is.EqualTo(1));
            Assert.That(intents[1].LookX, Is.EqualTo(15));
            Assert.That(intents[1].LookY, Is.EqualTo(-5));
            Assert.That(intents[1].Jump, Is.False);
            Assert.That(intents[2].Forward, Is.Zero);
        }

        [TestCase(20)]
        [TestCase(60)]
        [TestCase(120)]
        public void TimestampedInputSelectsTheSameTicks(int frameRate)
        {
            var flow = new PlatformerFlow();
            flow.Toggle(0);
            flow.Enqueue(0.024, PlatformerKey.Forward, true);
            flow.Enqueue(0.051, PlatformerKey.Jump, true);
            flow.Enqueue(0.061, PlatformerKey.Jump, false);
            flow.Enqueue(0.093, PlatformerKey.Forward, false);
            var forwardTicks = new List<int>();
            var jumpTicks = new List<int>();
            for (var frame = 1; frame <= frameRate; frame++)
            {
                flow.Advance(frame / (double)frameRate, intent =>
                {
                    if (intent.Forward == 1)
                    {
                        forwardTicks.Add(flow.Round.Ticks);
                    }

                    if (intent.Jump)
                    {
                        jumpTicks.Add(flow.Round.Ticks);
                    }
                });
            }

            Assert.That(forwardTicks, Is.EqualTo(_forwardTicks));
            Assert.That(jumpTicks, Is.EqualTo(_jumpTicks));
            Assert.That(flow.Round.Ticks, Is.EqualTo(60));
        }

        [Test]
        public void FocusLossDropsCommandsAndClearCanRestart()
        {
            var flow = new PlatformerFlow();
            flow.Toggle(0);
            flow.Enqueue(0.002, PlatformerKey.Jump, true);
            flow.SetFocus(false);
            Assert.That(flow.Toggle(0.1), Is.False);
            Assert.That(flow.Screen, Is.EqualTo(PlatformerScreen.Paused));
            flow.SetFocus(true);
            Assert.That(flow.Screen, Is.EqualTo(PlatformerScreen.Paused));
            flow.Toggle(1);
            flow.Advance(1.02, intent =>
            {
                Assert.That(intent.Jump, Is.False);
                for (var id = 0; id < PlatformerRound.CollectibleCount; id++)
                {
                    flow.Round.Collect(id);
                }
            });
            Assert.That(flow.Screen, Is.EqualTo(PlatformerScreen.Cleared));
            Assert.That(flow.Toggle(2), Is.True);
            Assert.That(flow.Round.Collected, Is.Zero);
        }
    }
}
