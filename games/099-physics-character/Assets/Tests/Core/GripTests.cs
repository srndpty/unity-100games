using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class GripTests
    {
        private static GripSession New() => new(new GripConfig());

        [Test]
        public void ReleaseFreesJoint()
        {
            var session = New();
            Assert.That(
                session.PressGrip(Hand.Left, 7, new GripObservation(true, 1f, 0f)), Is.True);
            Assert.That(session.StateOf(Hand.Left), Is.EqualTo(GripState.Gripping));
            session.ReleaseGrip(Hand.Left);
            Assert.That(session.StateOf(Hand.Left), Is.EqualTo(GripState.Free));
            Assert.That(session.TargetOf(Hand.Left), Is.EqualTo(-1));
        }

        [Test]
        public void VanishedTargetReleasesWithoutException()
        {
            var session = New();
            session.PressGrip(Hand.Right, 3, new GripObservation(true, 1f, 0f));
            Assert.That(
                session.CheckGrip(Hand.Right, new GripObservation(false, 0f, 0f)), Is.True);
            Assert.That(session.StateOf(Hand.Right), Is.EqualTo(GripState.Free));
        }

        [Test]
        public void OverStretchReleases()
        {
            var session = New();
            session.PressGrip(Hand.Left, 1, new GripObservation(true, 1f, 0f));
            Assert.That(
                session.CheckGrip(Hand.Left, new GripObservation(true, 1f, 99f)), Is.True);
            Assert.That(session.StateOf(Hand.Left), Is.EqualTo(GripState.Free));
        }

        [Test]
        public void OutOfReachDoesNotGrip()
        {
            var session = New();
            Assert.That(
                session.PressGrip(Hand.Left, 1, new GripObservation(true, 99f, 0f)), Is.False);
            Assert.That(session.StateOf(Hand.Left), Is.EqualTo(GripState.Reaching));
        }

        [Test]
        public void BothHandsCanGrip()
        {
            var session = New();
            Assert.That(session.PressGrip(Hand.Left, 1, new GripObservation(true, 1f, 0f)), Is.True);
            Assert.That(session.PressGrip(Hand.Right, 2, new GripObservation(true, 1f, 0f)), Is.True);
        }

        [Test]
        public void RunawayDetectionBoundaries()
        {
            var session = New();
            Assert.That(session.IsRunaway(new BodyObservation(0, 1, 0, 5)), Is.False);
            Assert.That(session.IsRunaway(new BodyObservation(0, 1, 0, 31)), Is.True);
            Assert.That(session.IsRunaway(new BodyObservation(0, -11, 0, 0)), Is.True);
            Assert.That(session.IsRunaway(new BodyObservation(float.NaN, 1, 0, 0)), Is.True);
            Assert.That(session.IsRunaway(new BodyObservation(0, 1, 0, float.PositiveInfinity)), Is.True);
            Assert.That(session.IsRunaway(new BodyObservation(201, 1, 0, 0)), Is.True);
            Assert.That(session.IsRunaway(new BodyObservation(-200, -10, 200, 30)), Is.False);
            Assert.That(session.IsRunaway(new BodyObservation(-201, 1, 0, 0)), Is.True);
            Assert.That(session.IsRunaway(new BodyObservation(0, 1, -201, 0)), Is.True);
            Assert.That(session.IsRunaway(new BodyObservation(0, float.NegativeInfinity, 0, 0)), Is.True);
        }

        [Test]
        public void SafeResetReleasesAllAndReturnsCheckpoint()
        {
            var session = New();
            session.SetSwitch(true);
            session.CompleteSection(0);
            session.PressGrip(Hand.Left, 1, new GripObservation(true, 1f, 0f));
            session.PressGrip(Hand.Right, 2, new GripObservation(true, 1f, 0f));
            Assert.That(session.SafeReset(), Is.EqualTo(1));
            Assert.That(session.StateOf(Hand.Left), Is.EqualTo(GripState.Free));
            Assert.That(session.StateOf(Hand.Right), Is.EqualTo(GripState.Free));
            Assert.That(session.Resets, Is.EqualTo(1));
        }

        [Test]
        public void SectionsInOrderAndFinish()
        {
            var session = New();
            Assert.That(session.CompleteSection(0), Is.False, "扉が開く前は進めない");
            Assert.That(session.CompleteSection(1), Is.False, "順序を守る");
            session.SetSwitch(true);
            Assert.That(session.CompleteSection(0), Is.True);
            Assert.That(session.CompleteSection(1), Is.True);
            Assert.That(session.CompleteSection(2), Is.True);
            Assert.That(session.Finished, Is.True);
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new GripSession(new GripConfig { ReachDistance = float.NaN }));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => new GripSession(new GripConfig { MaxStretch = 1f }));
        }
    }
}
