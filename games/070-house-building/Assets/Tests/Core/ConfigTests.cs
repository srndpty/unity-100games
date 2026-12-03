using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>設定の検証（範囲・カタログ・依頼）と規則の写し。</summary>
    public sealed class ConfigTests
    {
        private static readonly int[] _twoPrices = { 1, 2 };

        [Test]
        public void DefaultIsValidWithTwentyFurnitureAndThreeBriefs()
        {
            var c = new HouseConfig();
            Assert.That(c.Validate(), Is.Empty);
            Assert.That(HouseRules.Default.Furniture, Has.Count.EqualTo(20));
            Assert.That(HouseRules.Default.Briefs, Has.Count.EqualTo(3));
        }

        [Test]
        public void PricesAndLimitsAreRanged()
        {
            AssertInvalid(c => c.WallPrice = 0, "壁の価格");
            AssertInvalid(c => c.DoorPrice = HouseConfig.MaxPrice + 1, "扉の価格");
            AssertInvalid(c => c.WindowPrice = -1, "窓の価格");
            AssertInvalid(c => c.FloorPrices = _twoPrices, "床の価格");
            AssertInvalid(c => c.FloorPrices[2] = 0, "床の価格 3");
            AssertInvalid(c => c.HistoryLimit = 0, "取り消しの数");
            AssertValid(c => c.WallPrice = HouseConfig.MaxPrice);
            AssertValid(c => c.HistoryLimit = 1);
        }

        [Test]
        public void FurnitureIsValidated()
        {
            AssertInvalid(c => c.Furniture = Array.Empty<FurnitureSpec>(), "家具の種類");
            AssertInvalid(c => c.Furniture = new FurnitureSpec[HouseConfig.MaxFurnitureKinds + 1], "家具の種類");
            AssertInvalid(c => c.Furniture[3] = null!, "家具 4 がありません");
            AssertInvalid(c => c.Furniture[0].Name = " ", "家具 1 の名前");
            AssertInvalid(c => c.Furniture[1].Name = c.Furniture[0].Name, "重複");
            AssertInvalid(c => c.Furniture[0].Width = 0, "家具 1 の幅");
            AssertInvalid(c => c.Furniture[0].Depth = HouseConfig.MaxSize + 1, "家具 1 の奥行き");
            AssertInvalid(c => c.Furniture[0].Price = 0, "家具 1 の価格");
            AssertInvalid(c => c.Furniture[0].Sleeps = 0, "寝られる人数");
            AssertInvalid(c => c.Furniture[2].Sleeps = 1, "ベッドでない");
            AssertInvalid(c => c.Furniture[2].Tag = (FurnitureTag)99, "印");
            AssertValid(c => c.Furniture[0].Depth = HouseConfig.MaxSize);
        }

        [Test]
        public void BriefsAreValidated()
        {
            AssertInvalid(c => c.Briefs = Array.Empty<BriefSpec>(), "依頼は");
            AssertInvalid(c => c.Briefs[0].Budget = 0, "依頼 1 の予算");
            AssertInvalid(c => c.Briefs[0].Budget = HouseConfig.MaxBudget + 1, "依頼 1 の予算");
            AssertInvalid(c => c.Briefs[1].Name = "", "依頼 2 の名前");
            AssertInvalid(c => c.Briefs[0].Requirements = Array.Empty<RequirementSpec>(), "依頼 1 の要件");
            AssertInvalid(c => c.Briefs[0].Requirements[0].Room = RoomKind.Bedroom | RoomKind.Kitchen, "1 つの種類");
            AssertInvalid(c => c.Briefs[0].Requirements[0].Room = RoomKind.None, "1 つの種類");
            AssertInvalid(c => c.Briefs[0].Requirements[0].Count = 0, "部屋の数");
            AssertInvalid(c => c.Briefs[0].Requirements[3].Count = 33, "人数");
            AssertInvalid(c => c.Briefs[0].Requirements[4].Count = 1, "不要");
            AssertInvalid(c => c.Briefs[0].Requirements[4].Kind = (RequirementKind)42, "未知");
            AssertValid(c => c.Briefs[0].Budget = HouseConfig.MaxBudget);
        }

        [Test]
        public void RulesAreACopyAndFingerprintFollowsValues()
        {
            var c = new HouseConfig();
            var rules = HouseRules.Create(c);
            c.Furniture[0].Price = 1;
            c.Briefs[0].Budget = 1;
            Assert.That(rules.Furniture[0].Price, Is.EqualTo(300));
            Assert.That(rules.Briefs[0].Budget, Is.EqualTo(4500));
            Assert.That(HouseRules.Create(c).Fingerprint, Is.Not.EqualTo(rules.Fingerprint));
            Assert.That(HouseRules.Create(new HouseConfig()).Fingerprint, Is.EqualTo(rules.Fingerprint));
            Assert.Throws<ArgumentException>(() => HouseRules.Create(new HouseConfig { WallPrice = 0 }));
        }

        [Test]
        public void CloneIsDeep()
        {
            var c = new HouseConfig();
            var d = c.Clone();
            d.Furniture[0].Price = 1;
            d.Briefs[0].Requirements[0].Count = 9;
            d.FloorPrices[0] = 99;
            Assert.That(c.Furniture[0].Price, Is.EqualTo(300));
            Assert.That(c.Briefs[0].Requirements[0].Count, Is.EqualTo(1));
            Assert.That(c.FloorPrices[0], Is.EqualTo(10));
        }

        private static void AssertInvalid(Action<HouseConfig> change, string mentions)
        {
            var c = new HouseConfig();
            change(c);
            var errors = c.Validate();
            Assert.That(errors, Is.Not.Empty, mentions);
            Assert.That(string.Join(" / ", errors).Contains(mentions, StringComparison.Ordinal), Is.True, string.Join(" / ", errors));
        }

        private static void AssertValid(Action<HouseConfig> change)
        {
            var c = new HouseConfig();
            change(c);
            Assert.That(c.Validate(), Is.Empty);
        }
    }
}
