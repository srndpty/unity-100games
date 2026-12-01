using System;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>設定の検証：範囲・組み合わせ・積と和の桁あふれ・規則の写しの不変。</summary>
    public sealed class ConfigTests
    {
        [Test]
        public void DefaultsAreValid()
        {
            Assert.That(new ShopConfig().Validate(), Is.Empty);
        }

        [TestCase(nameof(ShopConfig.Days), 0)]
        [TestCase(nameof(ShopConfig.Days), 15)]
        [TestCase(nameof(ShopConfig.ShelfPerItem), 0)]
        [TestCase(nameof(ShopConfig.WarehouseCapacity), 0)]
        [TestCase(nameof(ShopConfig.WholesaleMin), 0)]
        [TestCase(nameof(ShopConfig.CustomersMin), 0)]
        [TestCase(nameof(ShopConfig.CustomersMax), 31)]
        [TestCase(nameof(ShopConfig.HotPermille), 999)]
        [TestCase(nameof(ShopConfig.ColdPermille), 1001)]
        [TestCase(nameof(ShopConfig.BrowseWeight), -1)]
        [TestCase(nameof(ShopConfig.DefaultTag), 103)]
        [TestCase(nameof(ShopConfig.DefaultTag), 45)]
        [TestCase(nameof(ShopConfig.GoalProfit), 0)]
        public void OutOfRangeValuesAreRejected(string field, int value)
        {
            var c = new ShopConfig();
            typeof(ShopConfig).GetField(field)!.SetValue(c, value);
            Assert.That(c.Validate(), Is.Not.Empty);
            Assert.That(() => ShopRules.Create(c), Throws.ArgumentException);
        }

        [Test]
        public void OrderedPairsAreChecked()
        {
            Assert.That(new ShopConfig { WholesaleMin = 80, WholesaleMax = 70 }.Validate(), Is.Not.Empty);
            Assert.That(new ShopConfig { CustomersMin = 13, CustomersMax = 12 }.Validate(), Is.Not.Empty);
            Assert.That(new ShopConfig { GoalProfit = 4000, TwoStarProfit = 3500 }.Validate(), Is.Not.Empty);
            Assert.That(new ShopConfig { GoalProfit = 3500, TwoStarProfit = 3500, ThreeStarProfit = 3500 }.Validate(), Is.Empty, "等しいのは許す");
        }

        [Test]
        public void ItemsAndTypesAreChecked()
        {
            var c = new ShopConfig();
            c.Items = c.Items.Take(9).ToArray();
            Assert.That(c.Validate(), Is.Not.Empty);

            c = new ShopConfig();
            c.Items[3].Name = c.Items[2].Name;
            Assert.That(c.Validate(), Is.Not.Empty, "名前の重複");

            c = new ShopConfig();
            c.Items[0].BasePrice = 9;
            Assert.That(c.Validate(), Is.Not.Empty);

            c = new ShopConfig();
            c.Types[1].Likes = new[] { 1000, 1000, 1000 };
            Assert.That(c.Validate(), Is.Not.Empty);

            c = new ShopConfig();
            c.Types[1].ExpectMin = 95;
            c.Types[1].ExpectMax = 90;
            Assert.That(c.Validate(), Is.Not.Empty);

            c = new ShopConfig();
            foreach (var t in c.Types) { t.Weight = 0; }
            Assert.That(c.Validate(), Is.Not.Empty, "誰も来ない");

            c = new ShopConfig();
            c.Types[0] = null!;
            Assert.That(c.Validate(), Is.Not.Empty);
        }

        [Test]
        public void MoneyBoundIsCheckedInLong()
        {
            // 1 日の売上の上限の見積もりは客の数 × 最高の基準価格 × 300% × 日数（int では桁あふれする組）
            var c = new ShopConfig { CustomersMin = 30, CustomersMax = 30, Days = 14, StartFunds = 9_999_999 };
            c.Items[9].BasePrice = 33_333;
            Assert.That(c.Validate(), Is.Empty, "30 × 33333 × 3 × 14 ＋ 初期は上限内");
            c.Items[9].BasePrice = 33_334;
            Assert.That(c.Validate(), Is.Not.Empty, "基準価格の上限");
        }

        [Test]
        public void RulesAreACopy()
        {
            var c = new ShopConfig();
            var r = ShopRules.Create(c);
            c.Items[0].BasePrice = 999;
            c.Types[0].Likes[0] = 3000;
            Assert.That(r.Item(0).BasePrice, Is.EqualTo(40));
            Assert.That(r.Type(0).Like(Category.Tool), Is.EqualTo(800));
            Assert.That(ShopRules.Create(r.ToConfig()).Fingerprint, Is.EqualTo(r.Fingerprint));
            Assert.That(ShopRules.Create(new ShopConfig { StartFunds = 1501 }).Fingerprint, Is.Not.EqualTo(r.Fingerprint));
        }

        [Test]
        public void NullConfigThrows()
        {
            Assert.That(() => ShopRules.Create(null!), Throws.TypeOf<ArgumentNullException>());
        }
    }
}
