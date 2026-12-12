using System.Collections.Generic;
using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PortalInputTimelineTests
    {
        private static readonly double[] _irregularFrames = { 0.046, 0.003, 0.019, 0.008 };
        private static readonly int[] _heldAfterSkip = { 1, 1, 1, 1, 0, 0 };

        [Test]
        public void SameInputEventsProduceTheSameTicksAtDifferentFrameRates()
        {
            var expected = Replay(new[] { 1d / 240 });
            Assert.That(Replay(new[] { 1d / 30 }), Is.EqualTo(expected));
            Assert.That(Replay(new[] { 1d / 60 }), Is.EqualTo(expected));
            Assert.That(Replay(new[] { 1d / 144 }), Is.EqualTo(expected));
            Assert.That(Replay(_irregularFrames), Is.EqualTo(expected));

            Assert.That(expected.Count, Is.EqualTo(15));
            Assert.That(expected[0], Is.EqualTo((0, 0, "")));
            Assert.That(expected[1], Is.EqualTo((0, 1, "J")));
            Assert.That(expected[2], Is.EqualTo((0, 0, "B")));
            Assert.That(expected[3], Is.EqualTo((1, 0, "O")));
            Assert.That(expected[5], Is.EqualTo((0, 0, "")));
        }

        [Test]
        public void LongFrameCapsTickWorkAndKeepsHeldStateAndLook()
        {
            PortalInputTimeline<char> timeline = new();
            timeline.Reset(0, false, false, false, false);
            timeline.Move(0.03, MovementKey.Forward, true);
            timeline.Command(0.04, 'L', keepWhenSkipping: true);
            timeline.Command(0.05, 'J');
            timeline.Move(0.18, MovementKey.Forward, false);
            timeline.Command(0.19, 'B');
            var commands = new List<char>();
            var movement = new List<int>();
            var dropped = timeline.Advance(0.2, commands.Add, (_, forward) =>
            {
                movement.Add(forward);
                return true;
            });

            Assert.That(dropped, Is.EqualTo(6));
            Assert.That(movement, Is.EqualTo(_heldAfterSkip));
            Assert.That(new string(commands.ToArray()), Is.EqualTo("LB"));
        }

        private static List<(int X, int Y, string Commands)> Replay(double[] frames)
        {
            PortalInputTimeline<char> timeline = new();
            const double origin = 20;
            timeline.Reset(origin, false, false, false, false);
            var inputs = new (double Time, MovementKey? Key, bool Down, char Command)[]
            {
                (0.022, MovementKey.Forward, true, default),
                (0.027, null, false, 'J'),
                (0.041, MovementKey.Forward, false, default),
                (0.043, null, false, 'B'),
                (0.058, MovementKey.Right, true, default),
                (0.063, null, false, 'O'),
                (0.093, MovementKey.Right, false, default)
            };
            var result = new List<(int X, int Y, string Commands)>();
            var commands = new List<char>();
            var inputIndex = 0;
            var elapsed = 0d;
            for (var frame = 0; elapsed < 0.25; frame++)
            {
                elapsed = System.Math.Min(0.25, elapsed + frames[frame % frames.Length]);
                while (inputIndex < inputs.Length && inputs[inputIndex].Time <= elapsed)
                {
                    var input = inputs[inputIndex++];
                    if (input.Key.HasValue)
                    {
                        timeline.Move(origin + input.Time, input.Key.Value, input.Down);
                    }
                    else
                    {
                        timeline.Command(origin + input.Time, input.Command);
                    }
                }

                var dropped = timeline.Advance(origin + elapsed, commands.Add, (x, y) =>
                {
                    result.Add((x, y, new string(commands.ToArray())));
                    commands.Clear();
                    return true;
                });
                Assert.That(dropped, Is.Zero);
            }

            return result;
        }
    }
}
