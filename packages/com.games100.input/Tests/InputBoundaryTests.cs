using System;
using System.Reflection;
using NUnit.Framework;

namespace Games100.Input.Tests
{
    public sealed class InputBoundaryTests
    {
        [Test]
        public void InitialVersionAllowsAllFiniteTimes()
        {
            var boundary = new InputBoundary();
            Assert.That(boundary.Version, Is.Zero);
            Assert.That(boundary.Accept(0, double.MinValue), Is.True);
            Assert.That(boundary.Accept(0, 0), Is.True);
            Assert.That(boundary.Accept(0, double.MaxValue), Is.True);
            Assert.That(boundary.Accept(-1, 0), Is.False);
            Assert.That(boundary.Accept(1, 0), Is.False);
        }

        [Test]
        public void RoundTripInvalidatesEvenLaterEvents()
        {
            var boundary = new InputBoundary();
            boundary.Change(-2);
            boundary.Change(-2);
            Assert.That(boundary.Version, Is.EqualTo(2));
            Assert.That(boundary.Accept(0, 100), Is.False);
            Assert.That(boundary.Accept(1, 100), Is.False);
            Assert.That(boundary.Accept(2, -2), Is.True);
            Assert.That(boundary.Accept(2, -3), Is.False);
        }

        [Test]
        public void AdjacentTimesAndReadOnlyQueries()
        {
            var boundary = new InputBoundary();
            boundary.Change(1);
            var bits = BitConverter.DoubleToInt64Bits(1);
            Assert.That(boundary.Accept(1, BitConverter.Int64BitsToDouble(bits - 1)), Is.False);
            Assert.That(boundary.Accept(1, BitConverter.Int64BitsToDouble(bits + 1)), Is.True);
            Assert.That(boundary.Untimed(double.MaxValue), Is.EqualTo(double.MaxValue));
            Assert.That(boundary.Untimed(0), Is.EqualTo(1));
            Assert.That(boundary.Accept(1, 1), Is.True);
            Assert.That(boundary.Version, Is.EqualTo(1));
        }

        [Test]
        public void NeitherTransitionNorRestoreMovesBack()
        {
            var boundary = new InputBoundary();
            boundary.Restore(10);
            boundary.Restore(9);
            Assert.That(boundary.Version, Is.Zero);
            Assert.That(boundary.Accept(0, 9), Is.False);
            boundary.Change(8);
            Assert.That(boundary.Untimed(0), Is.EqualTo(10));
            boundary.Change(double.MaxValue);
            boundary.Change(0);
            Assert.That(boundary.Accept(3, 10), Is.False);
            Assert.That(boundary.Accept(3, double.MaxValue), Is.True);
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void NonFiniteArgumentsLeaveStateIntact(double value)
        {
            var boundary = new InputBoundary();
            boundary.Change(4);
            Assert.That(boundary.Accept(1, value), Is.False);
            CheckState();
            Assert.Throws<ArgumentOutOfRangeException>(() => boundary.Change(value));
            CheckState();
            Assert.Throws<ArgumentOutOfRangeException>(() => boundary.Restore(value));
            CheckState();
            Assert.Throws<ArgumentOutOfRangeException>(() => boundary.Untimed(value));
            CheckState();

            void CheckState()
            {
                Assert.That(boundary.Version, Is.EqualTo(1));
                Assert.That(boundary.Untimed(0), Is.EqualTo(4));
                Assert.That(boundary.Accept(1, 4), Is.True);
            }
        }

        [Test]
        public void ExhaustionDoesNotWrapOrChangeFloor()
        {
            var boundary = new InputBoundary();
            // 21 億回の遷移を省くため、この試験だけ上限直前に設定する。
            typeof(InputBoundary).GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(boundary, int.MaxValue - 1);
            boundary.Change(3);
            Assert.Throws<OverflowException>(() => boundary.Change(4));
            Assert.That(boundary.Version, Is.EqualTo(int.MaxValue));
            Assert.That(boundary.Accept(int.MaxValue, 3), Is.True);
            Assert.That(boundary.Accept(int.MaxValue, 2), Is.False);
            Assert.That(boundary.Accept(-1, 4), Is.False);
        }

        [Test]
        public void FlowsAreIndependent()
        {
            var first = new InputBoundary();
            var second = new InputBoundary();
            first.Change(10);
            second.Restore(2);
            Assert.That(second.Accept(0, 2), Is.True);
            Assert.That(first.Untimed(0), Is.EqualTo(10));
        }

        [Test]
        public void WarmOperationsAllocateNothing()
        {
            var boundary = new InputBoundary();
            _ = Run();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var accepted = Run();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(accepted, Is.EqualTo(100000));
            Assert.That(bytes, Is.Zero);

            int Run()
            {
                var total = 0;
                for (var i = 0; i < 100000; i++)
                {
                    boundary.Change(i);
                    boundary.Restore(i + 1);
                    if (boundary.Accept(boundary.Version, boundary.Untimed(i))) { total++; }
                }

                return total;
            }
        }
    }
}
