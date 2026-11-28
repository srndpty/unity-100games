using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>経済と研究（題材固有：資源不足で生産できない・研究前の技術を使えない）。</summary>
    public sealed class EconomyTests
    {
        /// <summary>周りが平地の人口 <paramref name="pop"/> の都市（文明 0）と、離れた文明 1 の都市。</summary>
        private static (Match M, City City) Town(int pop = 2, Terrain around = Terrain.Plains)
        {
            var m = Lab.Custom(null, Lab.Around(Lab.T(4, 4), around));
            var city = m.PlaceCity(0, Lab.T(4, 4), pop);
            m.PlaceCity(1, Lab.T(12, 6));
            m.Start();
            return (m, city);
        }

        [Test]
        public void 生産は費用に届いた精算で完成し1足りなければ完成しない()
        {
            // 人口 2・周り平地：生 3／ターン。戦士（10）は 4 回目の精算で完成（3・6・9 では足りない）
            var (m, city) = Town();
            Assert.That(m.SetProduction(0, city.Id, Item.Warrior), Is.EqualTo(Rejection.None));
            for (var i = 1; i <= 3; i++)
            {
                Lab.Round(m);
                Assert.That(city.ProductionProgress, Is.EqualTo(3 * i));
            }

            Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.None));
            Assert.That(Lab.Of(m, GameEventKind.Built).Count, Is.EqualTo(1), "4 回目で 12 ≥ 10");
            Assert.That(city.ProductionProgress, Is.Zero, "余りは持ち越さない");
            Assert.That(m.UnitAt(city.Tile)!.Kind, Is.EqualTo(Item.Warrior));
        }

        [Test]
        public void 人口1の都市の開拓者は費用で止まって待ち余分に貯めず人口2になった精算で完成する()
        {
            // 周り草原（食 2・生 0）・人口 1：食 4 − 2 = 余り 2、成長に 15 が要るので 8 回目の精算で人口 2
            var (m, city) = Town(pop: 1, around: Terrain.Grassland);
            Assert.That(m.SetProduction(0, city.Id, Item.Settler), Is.EqualTo(Rejection.None));
            var waits = 0;
            for (var i = 0; i < 40 && city.Pop < 2; i++)
            {
                Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.None));
                Assert.That(city.ProductionProgress, Is.LessThanOrEqualTo(Catalog.Of(Item.Settler).Cost), "費用より多く貯めない");
                waits += Lab.Of(m, GameEventKind.ProductionWaiting).Count;
                Assert.That(Lab.Of(m, GameEventKind.Built), Is.Empty, "人口 1 では完成しない");
                m.EndTurn(1);
            }

            Assert.That(city.Pop, Is.EqualTo(2));
            Assert.That(waits, Is.Zero, "生 1 なので人口 2 までに費用へ届かない");

            // 費用に届くまで進め、人口 1 に戻した都市で待つことを確かめる
            var (w, town) = Town(pop: 1, around: Terrain.Plains);
            Assert.That(w.SetProduction(0, town.Id, Item.Settler), Is.EqualTo(Rejection.None));
            var waited = false;
            for (var i = 0; i < 40 && !waited; i++)
            {
                w.EndTurn(0);
                waited = Lab.Of(w, GameEventKind.ProductionWaiting).Count > 0;
                if (!waited) { w.EndTurn(1); }
            }

            // 周り平地・人口 1：生 2／ターンで 15 回目に費用 30、同じ精算の生産の段は人口 1 なので待つ（成長はその後の段）
            Assert.That(waited, Is.True);
            Assert.That(town.ProductionProgress, Is.EqualTo(Catalog.Of(Item.Settler).Cost), "費用で止まる");
            Assert.That(w.UnitAt(town.Tile), Is.Null, "資源（人口）不足で完成しない");
            Assert.That(town.Pop, Is.EqualTo(2), "同じ精算の成長の段で人口 2");
            w.EndTurn(1);
            w.EndTurn(0);
            Assert.That(Lab.Of(w, GameEventKind.Built).Count, Is.EqualTo(1), "人口 2 になった後の精算で完成");
            Assert.That(town.Pop, Is.EqualTo(1), "完成で人口 −1");
            Assert.That(w.UnitAt(town.Tile)!.Kind, Is.EqualTo(Item.Settler));
        }

        [Test]
        public void 置く所が無ければ部隊は完成せず待つ()
        {
            var (m, city) = Town(pop: 3);
            m.Place(0, Item.Warrior, city.Tile);
            foreach (var nb in m.Board.Neighbors(city.Tile)) { m.Place(0, Item.Warrior, nb); }
            m.Start();
            Assert.That(m.SetProduction(0, city.Id, Item.Warrior), Is.EqualTo(Rejection.None));
            var count = m.Units.Count;
            for (var i = 0; i < 5; i++) { Lab.Round(m); }
            Assert.That(m.Units.Count, Is.EqualTo(count));
            Assert.That(city.ProductionProgress, Is.EqualTo(Catalog.Of(Item.Warrior).Cost));
        }

        [Test]
        public void 生産を安い物へ替えると進みは新しい費用までにする()
        {
            var (m, city) = Town();
            m.SetProduction(0, city.Id, Item.Settler);
            for (var i = 0; i < 6; i++) { Lab.Round(m); }
            Assert.That(city.ProductionProgress, Is.EqualTo(18));
            Assert.That(m.SetProduction(0, city.Id, Item.Warrior), Is.EqualTo(Rejection.None));
            Assert.That(city.ProductionProgress, Is.EqualTo(Catalog.Of(Item.Warrior).Cost));
            Assert.That(m.SetProduction(0, city.Id, Item.Settler), Is.EqualTo(Rejection.None));
            Assert.That(city.ProductionProgress, Is.EqualTo(10), "高い物へ戻しても増えない");
        }

        [Test]
        public void 研究していない技術が要る物は選べず状態を変えない()
        {
            var (m, city) = Town();
            foreach (var item in new[] { Item.Archer, Item.Horseman, Item.Swordsman, Item.Catapult, Item.Granary, Item.Library, Item.Walls })
            {
                var hash = m.Hash();
                Assert.That(m.SetProduction(0, city.Id, item), Is.EqualTo(Rejection.TechNotKnown), item.ToString());
                Assert.That(m.Hash(), Is.EqualTo(hash));
                Assert.That(city.Production, Is.EqualTo(Item.None));
            }

            Assert.That(m.SetProduction(0, city.Id, Item.Warrior), Is.EqualTo(Rejection.None));
            Assert.That(m.SetProduction(0, city.Id, Item.Settler), Is.EqualTo(Rejection.None));
            Assert.That(m.SetProduction(0, city.Id, (Item)99), Is.EqualTo(Rejection.InvalidValue));
        }

        [Test]
        public void 前提の無い研究と研究済みの研究は選べない()
        {
            var (m, _) = Town();
            Assert.That(m.SetResearch(0, Tech.Bronze), Is.EqualTo(Rejection.PrerequisiteMissing));
            Assert.That(m.SetResearch(0, Tech.Mathematics), Is.EqualTo(Rejection.PrerequisiteMissing));
            Assert.That(m.SetResearch(0, Tech.Mining), Is.EqualTo(Rejection.None));
            m.Grant(0, Tech.Mining);
            Assert.That(m.SetResearch(0, Tech.Mining), Is.EqualTo(Rejection.AlreadyKnown));
            Assert.That(m.SetResearch(0, Tech.Bronze), Is.EqualTo(Rejection.None));
            Assert.That(m.SetResearch(0, Tech.None), Is.EqualTo(Rejection.InvalidValue));
            Assert.That(m.SetResearch(1, Tech.Pottery), Is.EqualTo(Rejection.NotYourTurn));
        }

        [Test]
        public void 研究は貯えに貯まり完成で費用を引いて余りを持ち越す()
        {
            var (m, _) = Town();
            for (var i = 0; i < 5; i++) { Lab.Round(m); }
            var stock = m.Civs[0].ScienceStock;
            Assert.That(stock, Is.GreaterThan(0), "未選択の間も貯まる");
            Assert.That(m.SetResearch(0, Tech.Pottery), Is.EqualTo(Rejection.None));
            for (var i = 0; i < 20 && !m.Civs[0].IsKnown(Tech.Pottery); i++) { Lab.Round(m); }
            Assert.That(m.Civs[0].IsKnown(Tech.Pottery), Is.True);
            Assert.That(m.Civs[0].Research, Is.EqualTo(Tech.None), "完成したら未選択に戻る");
            Assert.That(m.Civs[0].ScienceStock, Is.LessThan(Catalog.Of(Tech.Pottery).Cost + m.Civs[0].LastIncome.Science));
        }

        [Test]
        public void 建物は1都市に1つで完成すると収穫に効く()
        {
            var (m, city) = Town();
            m.Grant(0, Tech.Pottery);
            Assert.That(m.SetProduction(0, city.Id, Item.Granary), Is.EqualTo(Rejection.None));
            for (var i = 0; i < 20 && !city.Has(Item.Granary); i++) { Lab.Round(m); }
            Assert.That(city.Has(Item.Granary), Is.True);
            Assert.That(city.Production, Is.EqualTo(Item.None), "建物は作り終えたら選択を外す");
            Assert.That(m.SetProduction(0, city.Id, Item.Granary), Is.EqualTo(Rejection.AlreadyBuilt));
            var food = city.LastYield.Food;
            Lab.Round(m);
            Assert.That(city.LastYield.Food, Is.GreaterThanOrEqualTo(food + m.Rules.GranaryFood - 1));
        }

        [Test]
        public void 働くマスは距離1の最も古い都市が使い食3生2の重みの大きい順()
        {
            var m = Lab.Custom(null, (Lab.T(5, 4), Terrain.Forest), (Lab.T(3, 4), Terrain.Plains));
            var old = m.PlaceCity(0, Lab.T(4, 4), pop: 1);
            var young = m.PlaceCity(0, Lab.T(7, 4), pop: 6);
            m.PlaceCity(1, Lab.T(12, 8));
            m.Start();
            m.EndTurn(0);
            Assert.That(Economy.TileOwner(m, Lab.T(5, 4)), Is.EqualTo(old.Id));
            Assert.That(Economy.TileOwner(m, Lab.T(6, 4)), Is.EqualTo(young.Id));
            Assert.That(old.Worked.Length, Is.EqualTo(1));
            Assert.That(m.TerrainAt(old.Worked[0]), Is.EqualTo(Terrain.Grassland), "草原（6）は平地（5）・森（4）より先");
            foreach (var w in young.Worked) { Assert.That(Economy.TileOwner(m, w), Is.EqualTo(young.Id), "古い都市のマスを使わない"); }
        }

        [Test]
        public void 食料が足りなければ貯えから引き尽きたら人口が減る()
        {
            var rules = GameRules.From(Lab.Config());
            var m = Lab.Custom(null, Lab.Around(Lab.T(4, 4), Terrain.Hills));
            var city = m.PlaceCity(0, Lab.T(4, 4), pop: 3);
            m.PlaceCity(1, Lab.T(12, 6));
            m.Start();
            m.EndTurn(0);

            // 中心の食 2 だけ：2 − 6 = −4。貯え 0 から −4 で人口 2
            Assert.That(city.Pop, Is.EqualTo(2));
            Assert.That(city.FoodStock, Is.Zero);
            Assert.That(Lab.Of(m, GameEventKind.CityShrank).Count, Is.EqualTo(1));
            Assert.That(Economy.Grow(rules, city, 2 * rules.FoodPerPop), Is.Zero, "余り 0 は変わらない");
        }
    }
}
