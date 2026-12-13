using System.Collections.Generic;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class InputTimelineTests
    {
        private static readonly int[] _releasedAfterStop = { 1, 0, 0, 0, 0, 0 };

        private static readonly int[] _heldAfterSkip = { 1, 1, 1, 1, 0, 0 };

        [Test]
        public void LongFrameCapsTicksKeepsHeldKeysAndDropsSkippedActions()
        {
            InputTimeline<char> timeline = new();
            timeline.Reset(0);
            timeline.Move(0.03, MoveKey.Forward, true);
            timeline.Command(0.05, 'J');
            timeline.Move(0.18, MoveKey.Forward, false);
            timeline.Command(0.19, 'B');
            List<char> commands = new();
            List<int> forward = new();
            var dropped = timeline.Advance(0.2, commands.Add, (_, f) =>
            {
                forward.Add(f);
                return true;
            });

            Assert.That(dropped, Is.EqualTo(6), "12 Tick のうち古い 6 Tick を飛ばす");
            Assert.That(forward, Is.EqualTo(_heldAfterSkip), "飛ばした区間でも押していた状態は保つ");
            Assert.That(new string(commands.ToArray()), Is.EqualTo("B"), "飛ばした区間の単発の操作は捨てる");
            Assert.That(timeline.PendingActions, Is.Zero);
        }

        [Test]
        public void StoppingMidFrameKeepsLaterInputsUntilDropped()
        {
            InputTimeline<char> timeline = new();
            timeline.Reset(0);
            timeline.Command(0.01, 'A');
            timeline.Command(0.04, 'B');
            List<char> commands = new();
            var steps = 0;
            timeline.Advance(0.05, commands.Add, (_, _) => ++steps < 1);
            Assert.That(new string(commands.ToArray()), Is.EqualTo("A"));
            Assert.That(timeline.PendingActions, Is.EqualTo(1));
            timeline.DropPendingActions();
            Assert.That(timeline.PendingActions, Is.Zero);
            timeline.Advance(0.1, commands.Add, (_, _) => true);
            Assert.That(new string(commands.ToArray()), Is.EqualTo("A"));
        }

        [Test]
        public void DroppingActionsKeepsLaterKeyReleases()
        {
            InputTimeline<char> timeline = new();
            timeline.Reset(0);
            timeline.Move(0.001, MoveKey.Forward, true);
            timeline.Command(0.03, 'A');
            timeline.Move(0.031, MoveKey.Forward, false);
            List<int> forward = new();
            List<char> commands = new();
            timeline.Advance(0.05, commands.Add, (_, f) =>
            {
                forward.Add(f);
                return false;
            });
            timeline.DropPendingActions();
            timeline.Advance(0.1, commands.Add, (_, f) =>
            {
                forward.Add(f);
                return true;
            });
            Assert.That(forward, Is.EqualTo(_releasedAfterStop), "止めた後に届いた解放は捨てずに当てる");
            Assert.That(commands, Is.Empty, "止めた後の単発の操作は捨てる");
        }

        [Test]
        public void PendingActionsAreBoundedAndNonFiniteTimesIgnored()
        {
            InputTimeline<char> timeline = new();
            timeline.Reset(0);
            for (var i = 0; i < InputTimeline<char>.PendingActionLimit; i++)
            {
                Assert.That(timeline.Command(0.001 * i, 'x'), Is.True);
            }

            Assert.That(timeline.Command(0.5, 'y'), Is.False, "上限を超えた操作は溜めない");
            timeline.Reset(0);
            Assert.That(timeline.Command(double.NaN, 'z'), Is.False);
            Assert.That(timeline.Command(double.PositiveInfinity, 'z'), Is.False);
            timeline.Move(double.NaN, MoveKey.Forward, true);
            List<int> forward = new();
            timeline.Advance(0.05, _ => { }, (_, f) =>
            {
                forward.Add(f);
                return true;
            });
            Assert.That(forward, Has.All.EqualTo(0));
        }
    }
}
