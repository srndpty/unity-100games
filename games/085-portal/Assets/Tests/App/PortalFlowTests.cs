using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PortalFlowTests
    {
        [Test]
        public void AllRoomsAdvanceOnceAndResultCanRestart()
        {
            PortalFlow flow = new();
            Assert.That(flow.ClearRoom(), Is.False);
            Assert.That(flow.Start(), Is.True);
            Assert.That(flow.Start(), Is.False);
            for (var room = 0; room < PortalFlow.RoomCount; room++)
            {
                Assert.That(flow.Room, Is.EqualTo(room));
                Assert.That(flow.Screen, Is.EqualTo(PortalScreen.RoomIntro));
                Assert.That(flow.ClearRoom(), Is.False);
                Step(flow, PortalFlow.IntroTicks - 1);
                Assert.That(flow.Screen, Is.EqualTo(PortalScreen.RoomIntro));
                flow.StepTransition();
                Assert.That(flow.Screen, Is.EqualTo(PortalScreen.Playing));
                Assert.That(flow.ClearRoom(), Is.True);
                Assert.That(flow.ClearRoom(), Is.False);
                Step(flow, PortalFlow.ClearTicks - 1);
                Assert.That(flow.Room, Is.EqualTo(room));
                Assert.That(flow.Screen, Is.EqualTo(PortalScreen.RoomClear));
                flow.Pause();
                Step(flow, 10);
                flow.Resume();
                Assert.That(flow.Screen, Is.EqualTo(PortalScreen.RoomClear));
                flow.StepTransition();
            }

            Assert.That(flow.Screen, Is.EqualTo(PortalScreen.Result));
            Assert.That(flow.ClearRoom(), Is.False);
            Assert.That(flow.Advance(0.5), Is.Zero);
            Assert.That(flow.Start(), Is.True);
            Assert.That(flow.Room, Is.Zero);
        }

        [Test]
        public void SmallTimeSlicesProduceSixTicksInOneTenthOfASecond()
        {
            PortalFlow flow = new();
            flow.Start();
            var ticks = 0;
            for (var i = 0; i < 10; i++)
            {
                ticks += flow.Advance(0.01);
            }

            Assert.That(ticks, Is.EqualTo(6));
        }

        [Test]
        public void PauseAndResetDiscardPendingTime()
        {
            PortalFlow flow = new();
            flow.Start();
            Assert.That(flow.Advance(0.01), Is.Zero);
            flow.Pause();
            Assert.That(flow.ClearRoom(), Is.False);
            Assert.That(flow.Advance(100), Is.Zero);
            flow.Resume();
            Assert.That(flow.Advance(0.01), Is.Zero);
            Assert.That(flow.Advance(0.01), Is.EqualTo(1));
            flow.ResetClock();
            Assert.That(flow.Advance(0.01), Is.Zero);
            Assert.That(flow.Advance(double.NaN), Is.Zero);
            Assert.That(flow.Advance(double.PositiveInfinity), Is.Zero);
            Assert.That(flow.Advance(1), Is.EqualTo(6));
            Assert.That(flow.DroppedTickTime, Is.EqualTo(54));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReturnToTitleDiscardsTheRunAndStartsFromRoomOne(bool cleared)
        {
            PortalFlow flow = new();
            Assert.That(flow.ReturnToTitle(), Is.False);
            flow.Start();
            Assert.That(flow.ReturnToTitle(), Is.False);
            Step(flow, PortalFlow.IntroTicks);
            Assert.That(flow.ReturnToTitle(), Is.False);

            var count = cleared ? PortalFlow.RoomCount : 1;
            for (var i = 0; i < count; i++)
            {
                flow.ClearRoom();
                Assert.That(flow.ReturnToTitle(), Is.False);
                Step(flow, PortalFlow.ClearTicks + PortalFlow.IntroTicks);
            }

            if (!cleared)
            {
                flow.Pause();
            }

            Assert.That(flow.Screen, Is.EqualTo(cleared ? PortalScreen.Result : PortalScreen.Paused));
            Assert.That(flow.ReturnToTitle(), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(PortalScreen.Title));
            Assert.That(flow.Room, Is.Zero);
            Assert.That(flow.Advance(1), Is.Zero);
            Assert.That(flow.Start(), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(PortalScreen.RoomIntro));
            Assert.That(flow.Room, Is.Zero);
        }

        private static void Step(PortalFlow flow, int count)
        {
            for (var i = 0; i < count; i++)
            {
                flow.StepTransition();
            }
        }
    }
}
