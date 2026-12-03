using System;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PlayabilityTests
    {
        private static readonly uint[] _finalHashes = { 0x6A741FACu, 0x08F36D36u, 0xDA85AE9Cu };

        [Test]
        public void DefaultConfigIsPlayable()
        {
            var errors = Playability.Check(new HouseConfig());
            Assert.That(errors, Is.Empty, string.Join("\n", errors));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void ArchitectBuildsEachBriefWithinBudget(int brief)
        {
            var r = Playability.Play(new HouseConfig(), brief);
            TestContext.WriteLine(r);
            Assert.That(r.Failures, Is.Empty, string.Join("\n", r.Failures));
            Assert.That(r.Passed, Is.True);
            Assert.That(r.Confirmed, Is.EqualTo(r.Commands));
            Assert.That(r.Spent, Is.LessThanOrEqualTo(r.Budget));

            // 予算は設計図の費用の 1.2〜1.5 倍（工夫の余地を残しつつ、何でも置けるほどではない）
            Assert.That(r.Budget * 10, Is.InRange(r.Spent * 12, r.Spent * 15), $"費用 {r.Spent} に予算 {r.Budget}");
        }

        /// <summary>
        /// 遊べるかの検証は「残っている履歴を正しく戻せる」だけを見る：取り消しの上限が設計図より少ない設定（古い履歴を捨てるのは仕様）でも通る。
        /// </summary>
        [Test]
        public void SmallHistoryLimitIsStillPlayable()
        {
            var errors = Playability.Check(new HouseConfig { HistoryLimit = 5 });
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
        }

        /// <summary>既定の上限（200）は設計図の命令数より多いので、設計図を全て取り消すと空の家に戻る（既定設定の回帰）。</summary>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void DefaultHistoryUndoesEveryBlueprintToEmpty(int brief)
        {
            var rules = HouseRules.Default;
            var plan = Blueprints.For(rules, brief);
            Assert.That(rules.HistoryLimit, Is.GreaterThanOrEqualTo(plan.Count));
            var b = new Builder(rules, brief);
            var empty = b.HouseHash();
            foreach (var c in plan) { Assert.That(b.Apply(c), Is.EqualTo(Refusal.None)); }
            var undone = 0;
            while (b.Undo()) { undone++; }
            Assert.That(undone, Is.EqualTo(plan.Count));
            Assert.That((b.HouseHash(), b.Spent), Is.EqualTo((empty, 0L)));
        }

        [Test]
        public void FinalHousesAreFixed()
        {
            // 整数だけの規則なので、.NET と Mono で同じ値になる（013）
            var hashes = new uint[Blueprints.Count];
            for (var i = 0; i < hashes.Length; i++) { hashes[i] = Playability.Play(new HouseConfig(), i).HouseHash; }
            TestContext.WriteLine(string.Join(", ", Array.ConvertAll(hashes, h => $"0x{h:X8}u")));
            Assert.That(hashes, Is.EqualTo(_finalHashes));
        }

        [Test]
        public void TightBudgetIsReported()
        {
            var config = new HouseConfig();
            config.Briefs[1].Budget = 3000;
            var errors = Playability.Check(config);
            Assert.That(errors, Is.Not.Empty);
            Assert.That(string.Join("\n", errors).Contains("ふたり暮らし", StringComparison.Ordinal), Is.True);
        }

        [Test]
        public void MissingFurnitureIsReported()
        {
            var config = new HouseConfig();
            config.Furniture[16].Name = "猫足の浴槽";
            var errors = Playability.Check(config);
            Assert.That(string.Join("\n", errors).Contains("浴槽", StringComparison.Ordinal), Is.True, string.Join("\n", errors));
        }
    }
}
