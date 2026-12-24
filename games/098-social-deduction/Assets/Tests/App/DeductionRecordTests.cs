using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>勝敗の合算。順序・括り方・まとめ方に依らず、陣営ごとに上限で止まる。</summary>
    public sealed class DeductionRecordTests
    {
        private const int Max = 1000000;

        private static readonly int[] _values = { 0, 1, 2, 3, 7, Max - 1, Max, Max + 1, int.MaxValue };

        private static IEnumerable<DeductionRecord> All =>
            from crew in _values from impostor in _values select new DeductionRecord(crew, impostor);

        private static (int Crew, int Impostor) Pair(DeductionRecord record) => (record.CrewWins, record.ImpostorWins);

        [TestCase(7, 3, 1, 0, 8, 3)]
        [TestCase(7, 3, 0, 1, 7, 4)]
        [TestCase(7, 3, 3, 2, 10, 5)]
        [TestCase(7, 3, 0, 0, 7, 3)]
        [TestCase(Max, 3, 1, 1, Max, 4)]
        [TestCase(3, Max, 1, 1, 4, Max)]
        [TestCase(Max, Max, 5, 5, Max, Max)]
        [TestCase(Max - 1, 0, 3, 0, Max, 0)]
        [TestCase(int.MaxValue, 0, int.MaxValue, 1, Max, 1)]
        [TestCase(0, 0, -1, int.MinValue, 0, 0)]
        public void MergeAddsEachTeamUpToTheLimit(int crew, int impostor, int moreCrew, int moreImpostor, int wantCrew, int wantImpostor)
        {
            var merged = DeductionRecord.Merge(new DeductionRecord(crew, impostor), new DeductionRecord(moreCrew, moreImpostor));
            Assert.That(Pair(merged), Is.EqualTo((wantCrew, wantImpostor)));
        }

        [Test]
        public void OrderAndGroupingDoNotMatter()
        {
            foreach (var a in All)
            {
                if (a.CrewWins <= Max && a.ImpostorWins <= Max)
                {
                    Assert.That(Pair(DeductionRecord.Merge(a, default)), Is.EqualTo(Pair(a)), "0 を足しても変わらない");
                }

                foreach (var b in All)
                {
                    Assert.That(Pair(DeductionRecord.Merge(a, b)), Is.EqualTo(Pair(DeductionRecord.Merge(b, a))));
                    foreach (var c in All)
                    {
                        Assert.That(
                            Pair(DeductionRecord.Merge(DeductionRecord.Merge(a, b), c)),
                            Is.EqualTo(Pair(DeductionRecord.Merge(a, DeductionRecord.Merge(b, c)))));
                    }
                }
            }
        }

        /// <summary>1 試合ずつ足しても、先にまとめてから足しても、数えた結果と同じ。合算は必ず読み戻せる。</summary>
        [Test]
        public void OneByOneAndAllAtOnceAreTheSame()
        {
            var random = new Random(98);
            for (var round = 0; round < 300; round++)
            {
                var start = new DeductionRecord(
                    random.Next(3) == 0 ? Max - random.Next(4) : random.Next(9), random.Next(3) == 0 ? Max - random.Next(4) : random.Next(9));
                var wins = Enumerable.Range(0, random.Next(12)).Select(_ => random.Next(2) == 0).ToArray();
                var oneByOne = wins.Aggregate(start, (total, crew) => DeductionRecord.Merge(total, DeductionRecord.OfMatch(crew)));
                var bundle = wins.Aggregate(default(DeductionRecord), (total, crew) => DeductionRecord.Merge(total, DeductionRecord.OfMatch(crew)));
                var want = (
                    Math.Min(Max, start.CrewWins + wins.Count(crew => crew)), Math.Min(Max, start.ImpostorWins + wins.Count(crew => !crew)));
                Assert.That(Pair(oneByOne), Is.EqualTo(want));
                Assert.That(Pair(DeductionRecord.Merge(start, bundle)), Is.EqualTo(want));
                Assert.That(bundle.IsEmpty, Is.EqualTo(wins.Length == 0));
                Assert.That(SaveSteps.Stored(SaveSteps.Saved(oneByOne.CrewWins, oneByOne.ImpostorWins)), Is.EqualTo(want));
            }
        }

        [Test]
        public void MergeNeverThrows()
        {
            foreach (var a in new[] { int.MinValue, -1, 0, Max, int.MaxValue })
            {
                foreach (var b in new[] { int.MinValue, -1, 0, Max, int.MaxValue })
                {
                    var merged = DeductionRecord.Merge(new DeductionRecord(a, b), new DeductionRecord(b, a));
                    Assert.That(merged.CrewWins, Is.InRange(0, Max));
                    Assert.That(merged.ImpostorWins, Is.InRange(0, Max));
                }
            }
        }
    }
}
