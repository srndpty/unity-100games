using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>移動・戦闘・占領（題材固有：所有権が変わった後の都市の収入が一貫する）。</summary>
    public sealed class CombatTests
    {
        [Test]
        public void ダメージの式は5と60で切り詰める()
        {
            var r = GameRules.From(Lab.Config());
            Assert.That(Combat.Damage(r, 100, 100), Is.EqualTo(30));
            Assert.That(Combat.Damage(r, 199, 100), Is.EqualTo(59));
            Assert.That(Combat.Damage(r, 200, 100), Is.EqualTo(60));
            Assert.That(Combat.Damage(r, 1000, 100), Is.EqualTo(60));
            Assert.That(Combat.Damage(r, 17, 100), Is.EqualTo(5));
            Assert.That(Combat.Damage(r, 1, 100), Is.EqualTo(5));
            Assert.That(Combat.Damage(r, 100, 0), Is.EqualTo(60));
            Assert.That(Combat.Effective(8, 100, 0), Is.EqualTo(8L * 100 * 100));
            Assert.That(Combat.Effective(8, 50, 25), Is.EqualTo(8L * 75 * 125));
        }

        private static Match Field(params (int Tile, Terrain T)[] set)
        {
            var m = Lab.Custom(null, set);
            m.PlaceCity(0, Lab.T(1, 1));
            m.PlaceCity(1, Lab.T(14, 8));
            return m;
        }

        [Test]
        public void 近接は反撃を受け遠隔は受けず見積もりと解決が一致する()
        {
            var m = Field();
            var w = m.Place(0, Item.Warrior, Lab.T(5, 4));
            var foe = m.Place(1, Item.Warrior, Lab.T(6, 4));
            var archer = m.Place(0, Item.Archer, Lab.T(4, 4));
            m.Start();
            var p = Combat.Preview(m, w, foe.Tile);
            Assert.That(p.ToDefender, Is.EqualTo(30));
            Assert.That(p.ToAttacker, Is.EqualTo(30));
            Assert.That(m.Attack(0, w.Id, foe.Tile), Is.EqualTo(Rejection.None));
            Assert.That(foe.Hp, Is.EqualTo(100 - p.ToDefender));
            Assert.That(w.Hp, Is.EqualTo(100 - p.ToAttacker));
            Assert.That(m.Attack(0, w.Id, foe.Tile), Is.EqualTo(Rejection.AlreadyAttacked));

            var q = Combat.Preview(m, archer, foe.Tile);
            Assert.That(q.ToAttacker, Is.Zero);
            Assert.That(m.Attack(0, archer.Id, foe.Tile), Is.EqualTo(Rejection.None), "射程 2");
            Assert.That(archer.Hp, Is.EqualTo(100));
            Assert.That(foe.Hp, Is.EqualTo(70 - q.ToDefender));
        }

        [Test]
        public void 丘と城壁は守りを強くする()
        {
            var m = Field((Lab.T(6, 4), Terrain.Hills));
            var w = m.Place(0, Item.Warrior, Lab.T(5, 4));
            var foe = m.Place(1, Item.Warrior, Lab.T(6, 4));
            m.Start();
            Assert.That(Combat.Preview(m, w, foe.Tile).ToDefender, Is.EqualTo(30 * 100 / 125));

            var c = Field();
            var town = c.PlaceCity(1, Lab.T(6, 4), pop: 3);
            var atk = c.Place(0, Item.Warrior, Lab.T(5, 4));
            c.Start();
            var plain = Combat.Preview(c, atk, town.Tile).ToDefender;
            c.GiveBuilding(town, Item.Walls);
            Assert.That(Combat.Preview(c, atk, town.Tile).ToDefender, Is.LessThan(plain));
        }

        [Test]
        public void 開拓者は攻撃されると倒れ攻撃できない()
        {
            var m = Field();
            var w = m.Place(0, Item.Warrior, Lab.T(5, 4));
            var settler = m.Place(1, Item.Settler, Lab.T(6, 4));
            var mine = m.Place(0, Item.Settler, Lab.T(4, 4));
            m.Start();
            Assert.That(m.Attack(0, mine.Id, settler.Tile), Is.EqualTo(Rejection.CannotAttack));
            Assert.That(m.Attack(0, w.Id, settler.Tile), Is.EqualTo(Rejection.None));
            Assert.That(m.FindUnit(settler.Id), Is.Null);
            Assert.That(w.Hp, Is.EqualTo(100));
        }

        [Test]
        public void 見えない所と射程の外と味方は攻撃できず状態を変えない()
        {
            var m = Field();
            var w = m.Place(0, Item.Warrior, Lab.T(2, 4));
            var archer = m.Place(0, Item.Archer, Lab.T(3, 4));
            var far = m.Place(1, Item.Warrior, Lab.T(9, 4));
            var friend = m.Place(0, Item.Warrior, Lab.T(2, 5));
            m.Start();
            var hash = m.Hash();
            Assert.That(m.Attack(0, w.Id, far.Tile), Is.EqualTo(Rejection.NotVisible));
            Assert.That(m.Attack(0, w.Id, friend.Tile), Is.EqualTo(Rejection.InvalidTarget));
            Assert.That(m.Attack(0, w.Id, Lab.T(7, 7)), Is.EqualTo(Rejection.NotVisible), "見えていないマスは敵がいなくても同じ答え");
            Assert.That(m.Attack(0, w.Id, Lab.T(3, 5)), Is.EqualTo(Rejection.InvalidTarget), "見えている空きマス");
            Assert.That(m.Hash(), Is.EqualTo(hash));
            var near = m.Place(1, Item.Warrior, Lab.T(5, 4));
            m.Start();
            Assert.That(m.Attack(0, w.Id, near.Tile), Is.EqualTo(Rejection.OutOfRange), "近接は距離 1");
            Assert.That(m.Attack(0, archer.Id, near.Tile), Is.EqualTo(Rejection.None), "遠隔は距離 2");
            Assert.That(m.Attack(1, near.Id, archer.Tile), Is.EqualTo(Rejection.NotYourTurn));
        }

        [Test]
        public void 移動は地形の費用を引き移動力が残っていれば1マスは入れ敵の隣で止まる()
        {
            var m = Field((Lab.T(6, 4), Terrain.Forest), (Lab.T(5, 5), Terrain.Mountain));
            var w = m.Place(0, Item.Warrior, Lab.T(4, 4));
            m.Start();
            var reach = m.Reachable(w);
            Assert.That(reach[Lab.T(5, 4)].MovesLeft, Is.EqualTo(1));
            Assert.That(reach[Lab.T(6, 4)].MovesLeft, Is.Zero, "森（2）は残り 1 でも入れる");
            Assert.That(reach.ContainsKey(Lab.T(7, 4)), Is.False);
            Assert.That(reach.ContainsKey(Lab.T(5, 5)), Is.False, "山は通れない");
            Assert.That(m.Move(0, w.Id, Lab.T(6, 4)), Is.EqualTo(Rejection.None));
            Assert.That(w.MovesLeft, Is.Zero);
            Assert.That(m.Move(0, w.Id, Lab.T(7, 4)), Is.EqualTo(Rejection.NoMovesLeft));

            var z = Field();
            var h = z.Place(0, Item.Horseman, Lab.T(4, 4));
            z.Place(1, Item.Warrior, Lab.T(5, 3)); // (5, 4) の隣
            z.Start();
            var r2 = z.Reachable(h);
            Assert.That(r2[Lab.T(5, 4)].MovesLeft, Is.Zero, "敵の隣に入ったら止まる");
            Assert.That(r2.ContainsKey(Lab.T(8, 4)), Is.False, "敵の隣を通り抜けられない");
            Assert.That(z.Move(0, h.Id, Lab.T(5, 3)), Is.EqualTo(Rejection.Unreachable), "敵のいるマスへは動けない");
        }

        [Test]
        public void 遺跡は最初に通った文明が研究を得て消える()
        {
            var ruins = new bool[160];
            ruins[Lab.T(5, 4)] = true;
            var m = Match.Custom(Lab.Config(), Lab.Plain(), ruins);
            m.PlaceCity(0, Lab.T(1, 1));
            m.PlaceCity(1, Lab.T(14, 8));
            var w = m.Place(0, Item.Warrior, Lab.T(4, 4));
            m.Start();
            Assert.That(m.Move(0, w.Id, Lab.T(6, 4)), Is.EqualTo(Rejection.None));
            Assert.That(m.Civs[0].ScienceStock, Is.EqualTo(m.Rules.RuinScience), "通ったマスの遺跡");
            Assert.That(m.HasRuin(Lab.T(5, 4)), Is.False);
            Assert.That(Lab.Of(m, GameEventKind.RuinFound).Count, Is.EqualTo(1));
        }

        /// <summary>文明 1 の都市（人口 3・食料の貯え 7・生産の進み 5）を、文明 0 の剣士が手番の途中で占領する場面。</summary>
        private static (Match M, City Target, City Home, Unit Attacker) Siege()
        {
            var m = Lab.Custom();
            var home = m.PlaceCity(0, Lab.T(2, 4), pop: 2);
            var target = m.PlaceCity(1, Lab.T(7, 4), pop: 3);
            m.PlaceCity(1, Lab.T(13, 7), pop: 1);
            var attacker = m.Place(0, Item.Swordsman, Lab.T(6, 4));
            m.Grant(1, Tech.Archery);
            m.Start(1);
            Assert.That(m.SetProduction(1, target.Id, Item.Archer), Is.EqualTo(Rejection.None));
            m.EndTurn(1); // 文明 1 の精算で収穫・生産の進みが入る
            m.SetCityHp(target, 1);
            return (m, target, home, attacker);
        }

        [Test]
        public void 占領した都市はその手番の精算で新しい持ち主に1回だけ数え前の持ち主では数えない()
        {
            var (m, target, _, attacker) = Siege();
            Assert.That(m.Active, Is.Zero);
            var food = target.FoodStock;
            Assert.That(target.ProductionProgress, Is.GreaterThan(0));
            Assert.That(m.Attack(0, attacker.Id, target.Tile), Is.EqualTo(Rejection.None));
            Assert.That(target.Owner, Is.Zero, "占領");
            Assert.That(Lab.Of(m, GameEventKind.CityCaptured).Count, Is.EqualTo(1));
            Assert.That(target.Pop, Is.EqualTo(2), "人口 −1");
            Assert.That(target.Production, Is.EqualTo(Item.None), "生産の選択は消える");
            Assert.That(target.ProductionProgress, Is.Zero, "進みは消える");
            Assert.That(target.FoodStock, Is.EqualTo(food), "食料の貯えは残る");
            Assert.That(target.Hp, Is.EqualTo(m.Rules.CapturedCityHp));
            Assert.That(attacker.Tile, Is.EqualTo(target.Tile), "攻めた部隊が入る");

            var turn = m.Turn;
            Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.None));
            Assert.That(target.HarvestedBy, Is.Zero, "新しい持ち主の精算で収穫した");
            Assert.That(target.HarvestedTurn, Is.EqualTo(turn));
            Assert.That(target.LastYield, Is.EqualTo(Economy.Harvest(m, target).Yield));
            Assert.That(m.Civs[0].LastIncome, Is.EqualTo(Lab.HarvestedYield(m, 0, turn)), "文明 0 の収入 = この精算で収穫した都市の合計");
            Assert.That(m.EndTurn(1), Is.EqualTo(Rejection.None));
            Assert.That(m.Civs[1].LastIncome, Is.EqualTo(Lab.HarvestedYield(m, 1, turn)));
            Assert.That(target.HarvestedBy, Is.Zero, "前の持ち主の精算では数えない");
            foreach (var w in target.Worked) { Assert.That(Economy.TileOwner(m, w), Is.EqualTo(target.Id), "働くマスも都市と一緒に替わる"); }
        }

        [Test]
        public void 前の持ち主の精算の後に占領した都市はそのターンは収穫せず次のターンから新しい持ち主の分()
        {
            // 文明 0 の都市（収穫済み）を、同じターンの文明 1 の手番で占領する
            var m = Lab.Custom();
            var target = m.PlaceCity(0, Lab.T(7, 4), pop: 3);
            m.PlaceCity(0, Lab.T(2, 4));
            m.PlaceCity(1, Lab.T(13, 7));
            var sword = m.Place(1, Item.Swordsman, Lab.T(8, 4));
            m.Start(0);
            m.SetProduction(0, target.Id, Item.Warrior);
            var turn = m.Turn;
            Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.None));
            Assert.That(target.HarvestedBy, Is.Zero);
            var yieldFor0 = target.LastYield;
            var progress = target.ProductionProgress;
            Assert.That(progress, Is.GreaterThan(0));
            m.SetCityHp(target, 1);
            Assert.That(m.Attack(1, sword.Id, target.Tile), Is.EqualTo(Rejection.None));
            Assert.That(target.Owner, Is.EqualTo(1));
            var food = target.FoodStock;
            Assert.That(m.EndTurn(1), Is.EqualTo(Rejection.None));
            Assert.That(target.HarvestedBy, Is.Zero, "このターンは文明 0 が収穫済み");
            Assert.That(target.LastYield, Is.EqualTo(yieldFor0));
            Assert.That(m.Civs[1].LastIncome, Is.EqualTo(Lab.HarvestedYield(m, 1, turn)), "文明 1 の収入に入らない");
            Assert.That(target.FoodStock, Is.EqualTo(food), "収穫しない都市は成長も生産もしない");
            Assert.That(target.ProductionProgress, Is.Zero);

            m.EndTurn(0);
            m.EndTurn(1);
            Assert.That(target.HarvestedBy, Is.EqualTo(1), "次のターンから新しい持ち主");
            Assert.That(target.HarvestedTurn, Is.EqualTo(turn + 1));
        }

        [Test]
        public void 占領した都市の生産は新しい持ち主の技術で選ぶ()
        {
            var (m, target, _, attacker) = Siege();
            m.Attack(0, attacker.Id, target.Tile);
            Assert.That(m.SetProduction(0, target.Id, Item.Archer), Is.EqualTo(Rejection.TechNotKnown), "前の持ち主の弓術では作れない");
            Assert.That(m.SetProduction(0, target.Id, Item.Warrior), Is.EqualTo(Rejection.None));
        }

        [Test]
        public void 遠隔では占領せず近接は体力0の都市に入って占領する()
        {
            var m = Lab.Custom();
            m.PlaceCity(0, Lab.T(2, 4));
            var target = m.PlaceCity(1, Lab.T(7, 4), pop: 1);
            m.PlaceCity(1, Lab.T(13, 7));
            var cat = m.Place(0, Item.Catapult, Lab.T(5, 4));
            var w = m.Place(0, Item.Warrior, Lab.T(6, 5));
            m.Start();
            m.SetCityHp(target, 10);
            Assert.That(m.Attack(0, cat.Id, target.Tile), Is.EqualTo(Rejection.None));
            Assert.That(target.Hp, Is.Zero);
            Assert.That(target.Owner, Is.EqualTo(1), "遠隔では占領しない");
            Assert.That(m.Attack(0, w.Id, target.Tile), Is.EqualTo(Rejection.None));
            Assert.That(target.Owner, Is.Zero);
        }

        [Test]
        public void 最後の都市と開拓者を失った文明は滅びその場で決着する()
        {
            var m = Lab.Custom();
            m.PlaceCity(0, Lab.T(2, 4));
            var last = m.PlaceCity(1, Lab.T(7, 4), pop: 1);
            var sword = m.Place(0, Item.Swordsman, Lab.T(6, 4));
            m.Start();
            m.SetCityHp(last, 1);
            Assert.That(m.Attack(0, sword.Id, last.Tile), Is.EqualTo(Rejection.None));
            Assert.That(m.IsOver, Is.True);
            Assert.That(m.Winner, Is.Zero);
            Assert.That(m.ByElimination, Is.True);
            Assert.That(m.Civs[1].Eliminated, Is.True);
            var hash = m.Hash();
            Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.GameOver));
            Assert.That(m.Move(0, sword.Id, Lab.T(5, 4)), Is.EqualTo(Rejection.GameOver));
            Assert.That(m.Hash(), Is.EqualTo(hash));
        }
    }
}
