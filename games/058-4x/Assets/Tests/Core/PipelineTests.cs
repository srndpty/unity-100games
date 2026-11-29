using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>ターンの依存順序（中心課題）：精算の段の宣言と検証・実行の順。</summary>
    public sealed class PipelineTests
    {
        private static readonly string[] _sightOnly = { "視界" };
        private static readonly string[] _defaultOrder = { "収穫", "研究", "生産", "成長", "回復", "視界", "スコア" };

        private static List<Stage> Reordered(params string[] order)
        {
            var byName = new Dictionary<string, Stage>();
            foreach (var s in TurnPipeline.Default.Stages) { byName[s.Name] = s; }
            var list = new List<Stage>();
            foreach (var n in order) { list.Add(byName[n]); }
            return list;
        }

        [Test]
        public void 既定の段の順は依存に合う()
        {
            Assert.That(TurnPipeline.Validate(TurnPipeline.Default.Stages), Is.Empty);
            var names = new List<string>();
            foreach (var s in TurnPipeline.Default.Stages) { names.Add(s.Name); }
            Assert.That(names, Is.EqualTo(_defaultOrder));
        }

        [TestCase("成長", "Population", "収穫", "研究", "成長", "生産", "回復", "視界", "スコア")]
        [TestCase("研究", "Yields", "研究", "収穫", "生産", "成長", "回復", "視界", "スコア")]
        [TestCase("スコア", "Explored", "収穫", "研究", "生産", "成長", "回復", "スコア", "視界")]
        [TestCase("収穫", "Techs", "研究", "収穫", "生産", "成長", "回復", "視界", "スコア")]
        [TestCase("生産", "Techs", "収穫", "生産", "研究", "成長", "回復", "視界", "スコア")]
        public void 依存に合わない並びは理由付きで拒否する(string stage, string facet, params string[] order)
        {
            var errors = TurnPipeline.Validate(Reordered(order));
            Assert.That(errors, Is.Not.Empty);
            var hit = false;
            foreach (var e in errors) { hit |= e.Contains($"「{stage}」") && e.Contains(facet); }
            Assert.That(hit, Is.True, string.Join(" / ", errors));
            Assert.Throws<System.ArgumentException>(() => _ = new TurnPipeline(Reordered(order)));
        }

        [Test]
        public void 生産と成長は収穫の記録を読むので収穫より前に置けない()
        {
            foreach (var stage in new[] { "生産", "成長" })
            {
                var order = new List<string> { stage, "収穫" };
                foreach (var n in _defaultOrder)
                {
                    if (n != stage && n != "収穫") { order.Add(n); }
                }

                var hit = false;
                foreach (var e in TurnPipeline.Validate(Reordered(order.ToArray()))) { hit |= e.Contains($"「{stage}」") && e.Contains(nameof(Facet.Harvest)); }
                Assert.That(hit, Is.True, stage);
            }
        }

        [Test]
        public void 依存に合っても段が欠けた並びは試合に使えない()
        {
            var partial = new TurnPipeline(Reordered("収穫", "研究", "生産", "成長", "回復", "スコア"));
            Assert.That(TurnPipeline.Validate(partial.Stages), Is.Empty, "依存だけなら通る");
            Assert.That(TurnPipeline.MissingStages(partial.Stages), Is.EqualTo(_sightOnly));
            Assert.That(TurnPipeline.MissingStages(new TurnPipeline(new List<Stage>()).Stages), Has.Count.EqualTo(7), "空の並び");
            Assert.That(TurnPipeline.MissingStages(TurnPipeline.Default.Stages), Is.Empty);
            Assert.Throws<System.ArgumentException>(() => Match.Create(Lab.Config(), 1, partial));
            Assert.Throws<System.ArgumentException>(() => Match.Custom(Lab.Config(), Lab.Plain(), pipeline: partial));
        }

        [Test]
        public void 同じ段が2回ある並びと読むものに無い前の値を拒否する()
        {
            Assert.That(TurnPipeline.Validate(Reordered("収穫", "収穫", "研究")), Is.Not.Empty);
            var odd = new Stage("変", Facet.Yields, Facet.Population, Facet.Score, (m, c) => { });
            Assert.That(TurnPipeline.Validate(new[] { odd }), Is.Not.Empty);
        }

        [Test]
        public void 手番の終わりの精算は宣言した段の順に行う()
        {
            var m = Match.Create(Lab.Config(), 3);
            Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.None));
            var stages = new List<string>();
            foreach (var e in Lab.Of(m, GameEventKind.Stage))
            {
                Assert.That(e.Civ, Is.Zero, "手番の文明の精算");
                stages.Add(e.Stage!);
            }

            Assert.That(stages, Is.EqualTo(_defaultOrder));
            Assert.That(m.Active, Is.EqualTo(1));
        }

        [Test]
        public void 研究が完成した精算の生産はその技術を使え成長は開拓者の後の人口で数える()
        {
            // 研究の段は生産より前：今の精算で完成した技術は、この精算の生産から効く（選択は次の手番から）
            var m = Lab.Custom();
            var city = m.PlaceCity(0, Lab.T(4, 4), pop: 2);
            m.Place(1, Item.Warrior, Lab.T(12, 4));
            m.PlaceCity(1, Lab.T(12, 6));
            m.Start();
            Assert.That(m.SetResearch(0, Tech.Archery), Is.EqualTo(Rejection.None));
            Assert.That(m.SetProduction(0, city.Id, Item.Archer), Is.EqualTo(Rejection.TechNotKnown));
            for (var i = 0; i < 10 && !m.Civs[0].IsKnown(Tech.Archery); i++) { Lab.Round(m); }
            Assert.That(m.Civs[0].IsKnown(Tech.Archery), Is.True);
            Assert.That(m.SetProduction(0, city.Id, Item.Archer), Is.EqualTo(Rejection.None), "完成した後の手番から選べる");

            // 開拓者の完成（人口 −1）の後に成長する：人口 2 の都市が開拓者を作った精算の成長は人口 1 で数える
            // 周りは平地（食 1・生 1）：人口 2 で食 4・生 3、食料の余りは 0。開拓者（30）は 10 回目の精算で完成
            var s = Lab.Custom(null, Lab.Around(Lab.T(4, 4), Terrain.Plains));
            var c2 = s.PlaceCity(0, Lab.T(4, 4), pop: 2);
            s.PlaceCity(1, Lab.T(12, 6));
            s.Start();
            Assert.That(s.SetProduction(0, c2.Id, Item.Settler), Is.EqualTo(Rejection.None));
            var built = false;
            for (var i = 0; i < 20 && !built; i++)
            {
                var stock = c2.FoodStock;
                var pop = c2.Pop;
                Assert.That(s.EndTurn(0), Is.EqualTo(Rejection.None));
                built = Lab.Of(s, GameEventKind.Built).Count > 0;
                if (built)
                {
                    var expected = stock + c2.LastYield.Food - ((pop - 1) * s.Rules.FoodPerPop);
                    Assert.That(c2.Pop, Is.EqualTo(pop - 1));
                    Assert.That(c2.FoodStock, Is.EqualTo(expected), "成長は生産の後の人口で食べる");
                }
                else
                {
                    s.EndTurn(1);
                }
            }

            Assert.That(built, Is.True);
        }
    }
}
