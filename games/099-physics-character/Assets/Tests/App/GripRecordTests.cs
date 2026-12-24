using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>合算の規則。期待値は製品の関数を使わず、1 つずつ数えて求める。</summary>
    public sealed class GripRecordTests
    {
        private const int Max = 1000000;

        private static readonly GripRecord[] _samples = (
            from clears in new[] { 0, 1, 2, 499999, 500000, 500001, Max - 1, Max }
            from best in new[] { 0, 1, 2, 3600, 3601, int.MaxValue - 1, int.MaxValue }
            select new GripRecord(clears, best)).ToArray();

        [Test]
        public void EmptyIsTheIdentity()
        {
            foreach (var a in _samples)
            {
                AssertSame(GripRecord.Merge(a, default), a);
                AssertSame(GripRecord.Merge(default, a), a);
            }
        }

        [Test]
        public void OrderAndGroupingDoNotMatter()
        {
            foreach (var a in _samples)
            {
                foreach (var b in _samples)
                {
                    AssertSame(GripRecord.Merge(a, b), GripRecord.Merge(b, a));
                    foreach (var c in _samples)
                    {
                        AssertSame(
                            GripRecord.Merge(GripRecord.Merge(a, b), c), GripRecord.Merge(a, GripRecord.Merge(b, c)));
                    }
                }
            }
        }

        [TestCase(0, 0, 0, TestName = "両方とも未記録")]
        [TestCase(0, 3600, 3600, TestName = "既存が未記録")]
        [TestCase(3600, 0, 3600, TestName = "差分が未記録")]
        [TestCase(3600, 3600, 3600, TestName = "同じタイム")]
        [TestCase(3000, 3600, 3000, TestName = "既存の方が速い")]
        [TestCase(3600, 3000, 3000, TestName = "新しい方が速い")]
        [TestCase(int.MaxValue, 1, 1, TestName = "最大値と最小値")]
        [TestCase(int.MaxValue, int.MaxValue, int.MaxValue, TestName = "最大値どうし")]
        [TestCase(int.MaxValue, 0, int.MaxValue, TestName = "最大値と未記録")]
        public void BestIgnoresTheMissingZero(int a, int b, int expected) =>
            Assert.That(GripRecord.Merge(new GripRecord(1, a), new GripRecord(1, b)).BestTicks, Is.EqualTo(expected));

        [TestCase(0, 1, 1)]
        [TestCase(Max - 2, 1, Max - 1)]
        [TestCase(Max - 1, 1, Max)]
        [TestCase(Max, 1, Max)]
        [TestCase(Max, Max, Max)]
        public void ClearsStopAtTheLimit(int a, int b, int expected) =>
            Assert.That(GripRecord.Merge(new GripRecord(a, 9), new GripRecord(b, 9)).Clears, Is.EqualTo(expected));

        [Test]
        public void TheLimitOnClearsDoesNotStopANewBest() =>
            AssertSame(GripRecord.Merge(new GripRecord(Max, 3600), new GripRecord(1, 3000)), new GripRecord(Max, 3000));

        [TestCase(-1L, 1)]
        [TestCase(0L, 1)]
        [TestCase(1L, 1)]
        [TestCase(5000L, 5000)]
        [TestCase((long)int.MaxValue, int.MaxValue)]
        [TestCase(long.MaxValue, int.MaxValue)]
        public void OneClearNeverLooksUnrecorded(long elapsed, int best) =>
            AssertSame(GripRecord.OfClear(elapsed), new GripRecord(1, best));

        /// <summary>何回かのクリアを、どうまとめて足しても、1 回ずつ数えた結果になる。</summary>
        [Test]
        public void AnyBatchingGivesTheSameTotal()
        {
            for (var seed = 1; seed <= 300; seed++)
            {
                var random = new Random(seed);
                var start = new GripRecord(random.Next(2) == 0 ? 3 : Max - random.Next(12), random.Next(3000, 6000));
                var times = Enumerable.Range(0, random.Next(1, 14)).Select(_ => random.Next(2900, 6100)).ToArray();
                var clears = start.Clears;
                var best = start.BestTicks;
                foreach (var time in times)
                {
                    if (clears < Max) { clears++; }
                    if (time < best) { best = time; }
                }

                var total = start;
                var batch = default(GripRecord);
                foreach (var time in times)
                {
                    batch = GripRecord.Merge(batch, GripRecord.OfClear(time));
                    if (random.Next(3) == 0)
                    {
                        total = GripRecord.Merge(total, batch);
                        batch = default;
                    }
                }

                AssertSame(GripRecord.Merge(total, batch), new GripRecord(clears, best), $"シード {seed}");
            }
        }

        private static void AssertSame(GripRecord actual, GripRecord expected, string message = "")
        {
            Assert.That(actual.Clears, Is.EqualTo(expected.Clears), message);
            Assert.That(actual.BestTicks, Is.EqualTo(expected.BestTicks), message);
        }
    }
}
