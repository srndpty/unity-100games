using System;
using NUnit.Framework;

namespace Games100.Input.Tests
{
    public sealed class ActionBindingsTests
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(30)]
        [TestCase(31)]
        public void OnlyEdgesAreReported(int key)
        {
            ActionBindings action = default;
            Assert.That(action.Release(key), Is.False);
            Assert.That(action.Press(key, true), Is.True);
            Assert.That(action.Press(key, true), Is.False);
            Assert.That(action.Press(key, false), Is.False);
            Assert.That(action.Release(key), Is.True);
            Assert.That(action.Release(key), Is.False);
            Assert.That(action.Press(key, true), Is.True);
        }

        [TestCase(0, 31)]
        [TestCase(31, 0)]
        public void OnlyLastReleaseEndsAction(int firstUp, int lastUp)
        {
            ActionBindings action = default;
            Assert.That(action.Press(0, true), Is.True);
            Assert.That(action.Press(31, true), Is.False);
            Assert.That(action.Release(firstUp), Is.False);
            Assert.That(action.Release(firstUp), Is.False);
            Assert.That(action.Release(lastUp), Is.True);
        }

        [Test]
        public void DisabledKeyStaysDownButCannotKeepActionActive()
        {
            ActionBindings action = default;
            Assert.That(action.Press(1, false), Is.False);
            Assert.That(action.Press(1, true), Is.False);
            Assert.That(action.Press(30, true), Is.True);
            Assert.That(action.Release(30), Is.True);
            Assert.That(action.Release(1), Is.False);
            Assert.That(action.Press(1, true), Is.True);
            Assert.That(action.Press(30, false), Is.False);
            Assert.That(action.Release(30), Is.False);
            Assert.That(action.Release(1), Is.True);
        }

        [Test]
        public void InvalidateAndResetHaveDifferentEffects()
        {
            ActionBindings action = default;
            action.Press(31, true);
            action.Invalidate();
            action.Invalidate();
            Assert.That(action.Press(31, true), Is.False);
            Assert.That(action.Press(0, true), Is.True);
            Assert.That(action.Release(31), Is.False);
            Assert.That(action.Release(0), Is.True);
            Assert.That(action.Press(31, true), Is.True);
            action.Press(0, false);
            action.Reset();
            action.Reset();
            Assert.That(action.Press(31, true), Is.True);
            Assert.That(action.Release(31), Is.True);
            Assert.That(action.Press(0, true), Is.True);
        }

        [Test]
        public void EveryKeyHasItsOwnSlot()
        {
            for (var last = 0; last < 32; last++)
            {
                ActionBindings action = default;
                for (var key = 0; key < 32; key++) { Assert.That(action.Press(key, true), Is.EqualTo(key == 0)); }
                for (var key = 0; key < 32; key++)
                {
                    if (key != last) { Assert.That(action.Release(key), Is.False); }
                }

                Assert.That(action.Release(last), Is.True);
            }
        }

        [TestCase(-1)]
        [TestCase(32)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void InvalidKeysCannotChangeEitherSet(int key)
        {
            ActionBindings action = default;
            action.Press(0, true);
            action.Press(31, false);
            Assert.Throws<ArgumentOutOfRangeException>(() => action.Press(key, true));
            Assert.Throws<ArgumentOutOfRangeException>(() => action.Press(key, false));
            Assert.Throws<ArgumentOutOfRangeException>(() => action.Release(key));
            Assert.That(action.Release(0), Is.True);
            Assert.That(action.Press(31, true), Is.False);
            Assert.That(action.Release(31), Is.False);
        }

        [Test]
        public void ArrayElementsAreIndependentAndCopiesAreSnapshots()
        {
            var actions = new ActionBindings[2];
            Assert.That(actions[0].Press(1, true), Is.True);
            Assert.That(actions[1].Press(1, true), Is.True);
            var copy = actions[0];
            Assert.That(copy.Release(1), Is.True);
            ref var original = ref actions[0];
            original.Invalidate();
            Assert.That(actions[0].Press(1, true), Is.False);
            Assert.That(actions[1].Release(1), Is.True);
        }

        [Test]
        public void WarmOperationsAllocateNothing()
        {
            const int count = 100000;
            _ = CountEdges(count);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var edges = CountEdges(count);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            TestContext.WriteLine($"Count={count}, edges={edges}, bytes={bytes}");
            Assert.That(edges, Is.EqualTo(2 * count));
            Assert.That(bytes, Is.Zero);
        }

        private static int CountEdges(int count)
        {
            ActionBindings action = default;
            var edges = 0;
            for (var i = 0; i < count; i++)
            {
                var key = i % 32;
                if (action.Press(key, true)) { edges++; }
                if (action.Release(key)) { edges++; }
                action.Press(key, false);
                action.Invalidate();
                action.Reset();
            }

            return edges;
        }
    }
}
