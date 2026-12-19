using System;
using NUnit.Framework;

namespace IntGeometry.Tests
{
    public sealed class IntMathTests
    {
        [TestCase(long.MaxValue, long.MaxValue, 1)]
        [TestCase(long.MinValue, long.MaxValue, -1)]
        [TestCase(5, 2, 3)]
        [TestCase(-5, 2, -3)]
        [TestCase(7, 3, 2)]
        [TestCase(-8, 3, -3)]
        [TestCase(int.MinValue, 1, int.MinValue)]
        [TestCase(int.MaxValue, 1, int.MaxValue)]
        public void RoundDivHandlesLargeNumeratorsAndMidpoints(long numerator, long denominator, int expected)
        {
            Assert.That(IntMath.RoundDiv(numerator, denominator), Is.EqualTo(expected));
        }

        [Test]
        public void RoundDivRejectsOutOfRangeResultsAndNonPositiveDenominators()
        {
            Assert.Throws<OverflowException>(() => IntMath.RoundDiv((long)int.MaxValue + 1, 1));
            Assert.Throws<OverflowException>(() => IntMath.RoundDiv((long)int.MinValue - 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => IntMath.RoundDiv(1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => IntMath.RoundDiv(1, -1));
        }
    }
}
