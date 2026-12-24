using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>合算の規則。期待値は製品の関数を使わず、1 回ずつ数え、使った解法の集まりから求める。</summary>
    public sealed class ShrineRecordTests
    {
        private const int Max = 1000000;

        /// <summary>保存できる記録（未記録、または回数が解法の種類以上）の代表。</summary>
        private static readonly ShrineRecord[] _samples = (
            from clears in new[] { 0, 1, 2, 7, 499999, 500000, 500001, Max - 1, Max }
            from mask in new[] { 0, 1, 2, 3 }
            where clears == 0 ? mask == 0 : mask != 0 && (mask != 3 || clears >= 2)
            select new ShrineRecord(clears, mask)).ToArray();

        [Test]
        public void EmptyIsTheIdentity()
        {
            foreach (var a in _samples)
            {
                AssertSame(ShrineRecord.Merge(a, default), a);
                AssertSame(ShrineRecord.Merge(default, a), a);
            }
        }

        [Test]
        public void OrderAndGroupingDoNotMatter()
        {
            foreach (var a in _samples)
            {
                foreach (var b in _samples)
                {
                    AssertSame(ShrineRecord.Merge(a, b), ShrineRecord.Merge(b, a));
                    foreach (var c in _samples)
                    {
                        AssertSame(
                            ShrineRecord.Merge(ShrineRecord.Merge(a, b), c), ShrineRecord.Merge(a, ShrineRecord.Merge(b, c)));
                    }
                }
            }
        }

        /// <summary>保存できる記録どうしの合算は、必ず保存できる。書いた記録を自分で拒否しない。</summary>
        [Test]
        public void EveryMergedRecordCanBeSavedAndReadBack()
        {
            var config = new SystemicConfig();
            foreach (var a in _samples)
            {
                foreach (var b in _samples)
                {
                    var merged = ShrineRecord.Merge(a, b);
                    Assert.That(
                        SaveCodec.TryDecode(
                            SaveCodec.Encode(config, merged.Clears, merged.SolutionMask), config,
                            out var clears, out var mask, out var reason),
                        Is.True, reason);
                    AssertSame(new ShrineRecord(clears, mask), merged);
                }
            }
        }

        [TestCase(7, 1, CrossingRoute.Bridge, 8, 1)]
        [TestCase(7, 1, CrossingRoute.FloatingPlank, 8, 3)]
        [TestCase(7, 2, CrossingRoute.Bridge, 8, 3)]
        [TestCase(7, 2, CrossingRoute.FloatingPlank, 8, 2)]
        [TestCase(0, 0, CrossingRoute.FloatingPlank, 1, 2)]
        [TestCase(Max - 1, 1, CrossingRoute.Bridge, Max, 1)]
        [TestCase(Max, 1, CrossingRoute.FloatingPlank, Max, 3)]
        [TestCase(Max, 3, CrossingRoute.Bridge, Max, 3)]
        public void OneClearIsAdded(int clears, int mask, CrossingRoute route, int newClears, int newMask) =>
            AssertSame(
                ShrineRecord.Merge(new ShrineRecord(clears, mask), ShrineRecord.OfClear(route)),
                new ShrineRecord(newClears, newMask));

        /// <summary>未確定と未知の足場は、どの解法にも数えない。</summary>
        [TestCase(CrossingRoute.None)]
        [TestCase((CrossingRoute)3)]
        [TestCase((CrossingRoute)(-1))]
        public void UndecidedRouteIsNotASolution(CrossingRoute route) =>
            Assert.That(() => ShrineRecord.OfClear(route), Throws.InstanceOf<ArgumentOutOfRangeException>());

        /// <summary>
        /// どんな整数でも合算は例外を出さず、同じ引数なら同じ結果になる。Flow が、未受理のクリアを別に持たない根拠。
        /// </summary>
        [Test]
        public void MergeNeverThrowsAndDependsOnlyOnItsArguments()
        {
            var numbers = new[] { int.MinValue, -1, 0, 1, 2, 3, 4, Max - 1, Max, Max + 1, int.MaxValue };
            var records = (from clears in numbers from mask in numbers select new ShrineRecord(clears, mask)).ToArray();
            foreach (var a in records)
            {
                foreach (var b in records)
                {
                    var first = ShrineRecord.Merge(a, b);
                    AssertSame(ShrineRecord.Merge(a, b), first);
                    if (a.Clears >= 0 && b.Clears >= 0) { Assert.That(first.Clears, Is.InRange(0, Max), "桁あふれしない"); }
                }
            }
        }

        /// <summary>何回かのクリアを、どうまとめて足しても、1 回ずつ数えた結果になる。</summary>
        [Test]
        public void AnyBatchingGivesTheSameTotal()
        {
            for (var seed = 1; seed <= 300; seed++)
            {
                var random = new Random(seed);
                var clears = random.Next(2) == 0 ? 3 : Max - random.Next(12);
                var used = new HashSet<CrossingRoute> { CrossingRoute.Bridge };
                var total = new ShrineRecord(clears, 1);
                var batch = default(ShrineRecord);
                for (var i = random.Next(1, 14); i > 0; i--)
                {
                    var route = random.Next(4) == 0 ? CrossingRoute.FloatingPlank : CrossingRoute.Bridge;
                    used.Add(route);
                    if (clears < Max) { clears++; }
                    batch = ShrineRecord.Merge(batch, ShrineRecord.OfClear(route));
                    if (random.Next(3) == 0)
                    {
                        total = ShrineRecord.Merge(total, batch);
                        batch = default;
                    }
                }

                AssertSame(
                    ShrineRecord.Merge(total, batch), new ShrineRecord(clears, used.Count == 2 ? 3 : 1), $"シード {seed}");
            }
        }

        private static void AssertSame(ShrineRecord actual, ShrineRecord expected, string message = "")
        {
            Assert.That(actual.Clears, Is.EqualTo(expected.Clears), message);
            Assert.That(actual.SolutionMask, Is.EqualTo(expected.SolutionMask), message);
        }
    }
}
