using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>AI の計画（レビュー対応）：障害物の回り込み・作っている軍を数える・役割・何も起きない攻撃をしない。</summary>
    public sealed class AiPlanTests
    {
        private static int T(int col, int row) => (row * 16) + col;

        private static Terrain[] Plain()
        {
            var t = new Terrain[160];
            for (var i = 0; i < t.Length; i++) { t[i] = Terrain.Grassland; }
            return t;
        }

        /// <summary>文明 0 の手番で、AI の命令を手番の終わりまで当て、出した命令を返す。</summary>
        private static List<Command> RunTurn(Match m, AiPlayer ai)
        {
            var list = new List<Command>();
            for (var k = 0; k < MatchFlow.MaxAiCommands && m.Active == 0 && !m.IsOver; k++)
            {
                var cmd = ai.Next(new CivView(m, 0));
                list.Add(cmd);
                if (m.Apply(0, cmd) != Rejection.None) { ai.Rejected(cmd); }
            }

            return list;
        }

        /// <summary>研究と生産の命令を当てながら、部隊の役割が決まるまで AI を進める（部隊の命令は当てない）。</summary>
        private static void UntilRoles(Match m, AiPlayer ai, int unit)
        {
            for (var k = 0; k < 20; k++)
            {
                var cmd = ai.Next(new CivView(m, 0));
                if (ai.RoleOf(unit) != null) { return; }
                Assert.That(m.Apply(0, cmd), Is.EqualTo(Rejection.None), cmd.ToString());
            }

            Assert.Fail("役割が決まらない");
        }

        [Test]
        public void 経路の費用は山を回り込み届かない所は届かないとする()
        {
            // 列 6 の行 2〜6 が山の壁（両方の視界の中）。（5, 4）から（8, 4）へは壁の端を回る
            var t = Plain();
            for (var row = 2; row <= 6; row++) { t[T(6, row)] = Terrain.Mountain; }
            var m = Match.Custom(new GameConfig(), t);
            m.PlaceCity(0, T(8, 4));
            m.Place(0, Item.Warrior, T(5, 4));
            m.PlaceCity(1, T(15, 9));
            m.Start();
            var view = new CivView(m, 0);
            var field = AiPlayer.CostField(view, new[] { T(8, 4) }, true);
            Assert.That(m.Board.Distance(T(5, 4), T(8, 4)), Is.EqualTo(3));
            Assert.That(field[T(5, 4)], Is.GreaterThan(3).And.LessThan(AiPlayer.NoPath), "壁の端を回る");
            Assert.That(field[T(6, 4)], Is.EqualTo(AiPlayer.NoPath), "山の上には立てない");

            // 見えている水で囲まれた所は届かない（探索していないマスは通れると見なすので、囲みは見えている所に置く）
            var island = Plain();
            foreach (var nb in m.Board.Neighbors(T(3, 3))) { island[nb] = Terrain.Water; }
            var mi = Match.Custom(new GameConfig(), island);
            mi.PlaceCity(0, T(10, 5));
            mi.Place(0, Item.Warrior, T(3, 3));
            mi.PlaceCity(1, T(15, 9));
            mi.Start();
            Assert.That(AiPlayer.CostField(new CivView(mi, 0), new[] { T(3, 3) }, true)[T(10, 5)], Is.EqualTo(AiPlayer.NoPath));
        }

        [Test]
        public void 守りの軍は目的地から一度遠ざかる経路でも都市へ向かう()
        {
            var t = Plain();
            for (var row = 2; row <= 6; row++) { t[T(6, row)] = Terrain.Mountain; }
            var m = Match.Custom(new GameConfig(), t);
            var city = m.PlaceCity(0, T(8, 4));
            var w = m.Place(0, Item.Warrior, T(5, 4));
            m.Place(0, Item.Horseman, T(1, 8)); // 探索は騎兵が受け持つ
            m.PlaceCity(1, T(15, 9));
            m.Start();
            var ai = new AiPlayer(new AiSettings());
            var before = AiPlayer.CostField(new CivView(m, 0), new[] { city.Tile }, true)[w.Tile];
            RunTurn(m, ai);
            Assert.That(ai.RoleOf(w.Id)?.Role, Is.EqualTo(AiPlayer.Role.Defend));
            Assert.That(w.Tile, Is.Not.EqualTo(T(5, 4)), "直線の距離は縮まらなくても動く");
            var after = AiPlayer.CostField(new CivView(m, 0), new[] { city.Tile }, true)[w.Tile];
            Assert.That(after, Is.LessThan(before), "経路の費用は減る");
        }

        [Test]
        public void ほかの都市で作っている軍も数えて同じ不足を何度も埋めない()
        {
            // 敵を見た後の軍の目標 = 都市 2 × 1 ＋ 2 = 4。軍は 3（1 つ足りない）
            var m = Match.Custom(new GameConfig(), Plain());
            var a = m.PlaceCity(0, T(2, 2));
            var b = m.PlaceCity(0, T(2, 7));
            m.Place(0, Item.Warrior, a.Tile);
            m.Place(0, Item.Warrior, b.Tile);
            m.Place(0, Item.Warrior, T(3, 2));
            m.Grant(0, Tech.Pottery);
            m.Grant(0, Tech.Writing);
            m.PlaceCity(1, T(15, 9));
            m.Place(1, Item.Warrior, T(4, 2));
            m.Start();
            var ai = new AiPlayer(new AiSettings { CityTarget = 2, ArmyPerCity = 1 });
            RunTurn(m, ai);
            var military = 0;
            foreach (var c in m.Cities)
            {
                if (c.Owner == 0 && c.Production is Item.Warrior or Item.Archer or Item.Horseman or Item.Swordsman or Item.Catapult) { military++; }
            }

            Assert.That(ai.EnemySeen, Is.True);
            Assert.That(military, Is.EqualTo(1), "足りない 1 つを 1 つの都市だけが作る");
        }

        [Test]
        public void 守りは動ける部隊から選び都市の隣を通る軍を全て守りにしない()
        {
            // 都市（8, 4）には誰もいない。X（距離 2）は移動力を使い切り、Y（距離 3）は動ける
            var m = Match.Custom(new GameConfig(), Plain());
            var city = m.PlaceCity(0, T(8, 4));
            var x = m.Place(0, Item.Warrior, T(6, 6));
            var y = m.Place(0, Item.Warrior, T(11, 4));
            m.Place(0, Item.Horseman, T(1, 8)); // 探索は騎兵が受け持つ
            m.PlaceCity(1, T(15, 9));
            m.Start();
            Assert.That(m.Move(0, x.Id, T(6, 5)), Is.EqualTo(Rejection.None));
            Assert.That(m.Move(0, x.Id, T(7, 5)), Is.EqualTo(Rejection.None));
            Assert.That(x.MovesLeft, Is.Zero);
            Assert.That(m.Board.Distance(x.Tile, city.Tile), Is.EqualTo(1), "X は隣に着いた（隣は守りに選ぶ）");

            // X が隣にいる場面：守りは X（隣）、Y は守りにならない
            var ai = new AiPlayer(new AiSettings());
            UntilRoles(m, ai, x.Id);
            Assert.That(ai.RoleOf(x.Id)?.Role, Is.EqualTo(AiPlayer.Role.Defend));
            Assert.That(ai.RoleOf(y.Id)?.Role, Is.Not.EqualTo(AiPlayer.Role.Defend), "都市ごとに守りは 1 つ");

            // X が隣でなく移動力も無い場面：動ける Y を守りに選ぶ
            var m2 = Match.Custom(new GameConfig(), Plain());
            var c2 = m2.PlaceCity(0, T(8, 4));
            var x2 = m2.Place(0, Item.Warrior, T(4, 4));
            var y2 = m2.Place(0, Item.Warrior, T(11, 4));
            m2.Place(0, Item.Horseman, T(1, 8));
            m2.PlaceCity(1, T(15, 9));
            m2.Start();
            Assert.That(m2.Move(0, x2.Id, T(6, 4)), Is.EqualTo(Rejection.None));
            Assert.That(x2.MovesLeft, Is.Zero);
            Assert.That(m2.Board.Distance(x2.Tile, c2.Tile), Is.EqualTo(2));
            var ai2 = new AiPlayer(new AiSettings());
            UntilRoles(m2, ai2, y2.Id);
            Assert.That(ai2.RoleOf(y2.Id)?.Role, Is.EqualTo(AiPlayer.Role.Defend), "移動力の無い近い部隊ではなく、動ける部隊");
            Assert.That(ai2.RoleOf(y2.Id)?.Tile, Is.EqualTo(c2.Tile));
        }

        [Test]
        public void 体力0の敵の都市へ遠隔で攻撃しない()
        {
            var m = Match.Custom(new GameConfig(), Plain());
            m.PlaceCity(0, T(2, 4));
            m.Place(0, Item.Warrior, T(2, 4));
            var archer = m.Place(0, Item.Archer, T(7, 4));
            var foe = m.PlaceCity(1, T(9, 4));
            m.PlaceCity(1, T(15, 9));
            m.SetCityHp(foe, 0);
            m.Start();
            var view = new CivView(m, 0);
            var p = view.PreviewAttack(archer.Id, foe.Tile);
            Assert.That(p, Is.Not.Null, "攻撃そのものは受け付ける");
            Assert.That(p!.Value.ToDefender, Is.Zero);
            Assert.That(p.Value.Captures, Is.False, "遠隔では占領できない");
            foreach (var cmd in RunTurn(m, new AiPlayer(new AiSettings())))
            {
                Assert.That(cmd.Kind == CommandKind.Attack && cmd.Tile == foe.Tile, Is.False, "何も起きない攻撃");
            }
        }
    }
}
