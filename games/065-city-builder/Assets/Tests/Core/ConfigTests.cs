using System;
using System.Linq;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>設定の検証（範囲・段階の順・マップ・積と和の上限）。</summary>
    public sealed class ConfigTests
    {
        private static string[] Errors(Action<CityConfig> tweak)
        {
            var c = new CityConfig();
            tweak(c);
            return c.Validate().ToArray();
        }

        private static int[] L(params int[] values) => values;

        private static string Put(string row, int x, char ch)
        {
            var a = row.ToCharArray();
            a[x] = ch;
            return new string(a);
        }

        [Test]
        public void DefaultIsValid()
        {
            Assert.That(new CityConfig().Validate(), Is.Empty);
            Assert.That(CityRules.Default.Entrance, Is.EqualTo(CityRules.Index(0, 11)));
        }

        [Test]
        public void RangesAreChecked()
        {
            Assert.That(Errors(c => c.TicksPerMonth = 0), Is.Not.Empty);
            Assert.That(Errors(c => c.Months = 0), Is.Not.Empty);
            Assert.That(Errors(c => c.StartFunds = -1), Is.Not.Empty);
            Assert.That(Errors(c => c.GoalPopulation = 0), Is.Not.Empty);
            Assert.That(Errors(c => c.PlantCapacity = 0), Is.Not.Empty);
            Assert.That(Errors(c => c.GrowthPercent = 101), Is.Not.Empty);
            Assert.That(Errors(c => c.RoadCost = -1), Is.Not.Empty);
            Assert.That(Errors(c => c.DemandPerGrowth = 0), Is.Not.Empty);
            Assert.That(Errors(c => c.EconomyMax = 1001), Is.Not.Empty);
        }

        [Test]
        public void StarMonthsMustBeOrdered()
        {
            Assert.That(Errors(c =>
            {
                c.ThreeStarMonth = 100;
                c.TwoStarMonth = 90;
            }), Is.Not.Empty);
            Assert.That(Errors(c => c.TwoStarMonth = c.Months + 1), Is.Not.Empty);
            Assert.That(Errors(c =>
            {
                c.ThreeStarMonth = c.Months;
                c.TwoStarMonth = c.Months;
            }), Is.Empty, "期限ちょうどまで許す");
        }

        [Test]
        public void LevelsMustIncreaseFromZero()
        {
            Assert.That(Errors(c => c.ResidentsPerLevel = L(0, 8, 20)), Is.Not.Empty);
            Assert.That(Errors(c => c.ResidentsPerLevel = L(1, 8, 20, 40)), Is.Not.Empty);
            Assert.That(Errors(c => c.JobsPerLevel = L(0, 5, 5, 24)), Is.Not.Empty);
            Assert.That(Errors(c => c.JobsPerLevel = null!), Is.Not.Empty);
        }

        [Test]
        public void LayoutMustHaveOneEntranceOnTheEdge()
        {
            Assert.That(Errors(c => c.Layout = c.Layout.Take(23).ToArray()), Is.Not.Empty);
            Assert.That(Errors(c => c.Layout[3] = c.Layout[3] + "."), Is.Not.Empty);
            Assert.That(Errors(c => c.Layout[12] = c.Layout[12].Replace('E', '.')), Is.Not.Empty, "入口なし");
            Assert.That(Errors(c => c.Layout[5] = Put(c.Layout[5], 0, 'E')), Is.Not.Empty, "入口が 2 つ");
            Assert.That(Errors(c =>
            {
                c.Layout[12] = c.Layout[12].Replace('E', '.');
                c.Layout[5] = Put(c.Layout[5], 5, 'E');
            }), Is.Not.Empty, "端でない入口");
            Assert.That(Errors(c => c.Layout[0] = Put(c.Layout[0], 0, '#')), Is.Not.Empty, "不明な文字");
        }

        [Test]
        public void ProductsAndSumsAreCheckedInLong()
        {
            // 区画が全て最大の段階のときの税収が int を超える
            Assert.That(Errors(c =>
            {
                c.ResidentsPerLevel = L(0, 1, 2, 10_000);
                c.ResidentTax = 100_000;
            }), Is.Not.Empty);
            Assert.That(Errors(c =>
            {
                c.RoadUpkeep = 100_000;
                c.LineUpkeep = 100_000;
                c.PlantUpkeep = 1_000_000;
            }), Is.Empty, "維持費は上限の範囲なら全てのマスに建てても int に収まる");
        }

        [Test]
        public void CreateRejectsInvalidAndCopiesTheConfig()
        {
            Assert.Throws<ArgumentException>(() => CityRules.Create(new CityConfig { Months = 0 }));
            var c = new CityConfig();
            var rules = CityRules.Create(c);
            var fingerprint = rules.Fingerprint;
            c.ResidentsPerLevel[3] = 99;
            c.Layout[0] = new string('~', CityConfig.Width);
            Assert.That(rules.Residents(3), Is.EqualTo(40), "規則は設定の写し");
            Assert.That(rules.GroundAt(CityRules.Index(0, CityConfig.Height - 1)), Is.EqualTo(Ground.Land));
            Assert.That(CityRules.Create(new CityConfig()).Fingerprint, Is.EqualTo(fingerprint));
            Assert.That(CityRules.Create(new CityConfig { PlantCapacity = 61 }).Fingerprint, Is.Not.EqualTo(fingerprint));
        }

        [Test]
        public void CopyIsDeep()
        {
            var c = new CityConfig();
            var copy = c.Copy();
            copy.ResidentsPerLevel[1] = 9;
            copy.Layout[0] = "x";
            Assert.That(c.ResidentsPerLevel[1], Is.EqualTo(8));
            Assert.That(c.Layout[0], Is.EqualTo(CityConfig.DefaultLayout[0]));
        }
    }
}
