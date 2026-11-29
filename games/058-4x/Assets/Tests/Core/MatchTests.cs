using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>手番・決着・都市を建てる・乱択の命令の通し（不変条件と固定ハッシュ）。</summary>
    public sealed class MatchTests
    {
        [Test]
        public void ターンは文明0から交互に進み30ターン目の文明1の精算の後にだけスコアで決まる()
        {
            var m = Match.Create(Lab.Config(), 11);
            for (var turn = 1; turn <= 30; turn++)
            {
                Assert.That(m.Turn, Is.EqualTo(turn));
                Assert.That(m.Active, Is.Zero);
                Assert.That(m.EndTurn(1), Is.EqualTo(Rejection.NotYourTurn));
                Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.None));
                Assert.That(m.Active, Is.EqualTo(1));
                Assert.That(m.IsOver, Is.False);
                Assert.That(m.EndTurn(1), Is.EqualTo(Rejection.None));
            }

            Assert.That(m.IsOver, Is.True);
            Assert.That(m.Turn, Is.EqualTo(30));
            Assert.That(m.ByElimination, Is.False);
            Assert.That(m.Civs[0].Score, Is.EqualTo(m.ScoreOf(0)));
            Assert.That(m.Winner, Is.EqualTo(m.Civs[0].Score > m.Civs[1].Score ? 0 : m.Civs[1].Score > m.Civs[0].Score ? 1 : -1));
            Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.GameOver));
        }

        [Test]
        public void 同じスコアなら引き分け()
        {
            // 点対称の地図で両方とも何もしなければ、スコアは同じ
            var m = Match.Create(new GameConfig { Turns = 3 }, 5);
            for (var i = 0; i < 3; i++) { Lab.Round(m); }
            Assert.That(m.IsOver, Is.True);
            Assert.That(m.Civs[0].Score, Is.EqualTo(m.Civs[1].Score));
            Assert.That(m.Winner, Is.EqualTo(-1));
        }

        [Test]
        public void スコアは都市と人口と技術と建物と探索から決まる()
        {
            var m = Lab.Custom();
            var c = m.PlaceCity(0, Lab.T(4, 4), pop: 3);
            m.PlaceCity(1, Lab.T(12, 6));
            m.Grant(0, Tech.Pottery);
            m.GiveBuilding(c, Item.Granary);
            m.Start();
            var explored = m.ExploredCount(0);
            Assert.That(m.ScoreOf(0), Is.EqualTo(10 + 9 + 5 + 2 + (explored / 10)));
        }

        [Test]
        public void 開拓者は離れた建てられるマスにだけ都市を建てる()
        {
            var m = Lab.Custom(null, (Lab.T(9, 4), Terrain.Forest));
            m.PlaceCity(0, Lab.T(2, 4));
            m.PlaceCity(1, Lab.T(13, 7));
            var near = m.Place(0, Item.Settler, Lab.T(4, 4));
            var forest = m.Place(0, Item.Settler, Lab.T(9, 4));
            var ok = m.Place(0, Item.Settler, Lab.T(6, 4));
            var w = m.Place(0, Item.Warrior, Lab.T(6, 6));
            m.Start();
            Assert.That(m.Found(0, near.Id), Is.EqualTo(Rejection.TooCloseToCity));
            Assert.That(m.Found(0, forest.Id), Is.EqualTo(Rejection.BadCitySite));
            Assert.That(m.Found(0, w.Id), Is.EqualTo(Rejection.NotSettler));
            Assert.That(m.Found(1, ok.Id), Is.EqualTo(Rejection.NotYourTurn));
            Assert.That(m.Found(0, 999), Is.EqualTo(Rejection.NoSuchUnit));
            Assert.That(m.Found(0, ok.Id), Is.EqualTo(Rejection.None));
            Assert.That(m.FindUnit(ok.Id), Is.Null);
            var city = m.CityAt(Lab.T(6, 4))!;
            Assert.That(city.Owner, Is.Zero);
            Assert.That(city.Pop, Is.EqualTo(1));
            Assert.That(m.Found(0, near.Id), Is.EqualTo(Rejection.TooCloseToCity));
        }

        [Test]
        public void 複製は以後を共有しない()
        {
            var m = Match.Create(Lab.Config(), 4);
            var c = m.Clone();
            Assert.That(c.Hash(), Is.EqualTo(m.Hash()));
            var settler = c.Units[0];
            Assert.That(c.Found(0, settler.Id), Is.EqualTo(Rejection.None));
            Assert.That(c.Hash(), Is.Not.EqualTo(m.Hash()));
            Assert.That(m.Cities, Is.Empty);
            Assert.That(m.FindUnit(settler.Id), Is.Not.Null);
        }

        // ---- 乱択の命令の通し ----

        /// <summary>手番の文明が出せる命令の候補（受付を通るものと、わざと通らないもの）。</summary>
        private static List<System.Func<Match, Rejection>> Candidates(Match m)
        {
            var civ = m.Active;
            var list = new List<System.Func<Match, Rejection>>();
            foreach (var u in m.Units)
            {
                if (u.Owner != civ) { continue; }
                var id = u.Id;
                foreach (var kv in m.Reachable(u))
                {
                    if (kv.Key != u.Tile) { list.Add(x => x.Move(civ, id, kv.Key)); }
                }

                for (var t = 0; t < m.Board.Count; t++)
                {
                    var tile = t;
                    if (m.CheckAttack(civ, id, tile) == Rejection.None) { list.Add(x => x.Attack(civ, id, tile)); }
                }

                if (u.Kind == Item.Settler) { list.Add(x => x.Found(civ, id)); }
            }

            foreach (var c in m.Cities)
            {
                if (c.Owner != civ) { continue; }
                var id = c.Id;
                for (var item = Item.Settler; item <= Item.Walls; item++)
                {
                    var it = item;
                    list.Add(x => x.SetProduction(civ, id, it));
                }
            }

            for (var t = Tech.Pottery; t <= Tech.Mathematics; t++)
            {
                var tech = t;
                list.Add(x => x.SetResearch(civ, tech));
            }

            return list;
        }

        private static void CheckInvariants(Match m)
        {
            var seen = new HashSet<int>();
            foreach (var u in m.Units)
            {
                Assert.That(seen.Add(u.Tile), Is.True, "1 マスに部隊 1 つ");
                Assert.That(Catalog.Of(m.TerrainAt(u.Tile)).Passable, Is.True);
                Assert.That(u.Hp, Is.InRange(1, 100));
                var city = m.CityAt(u.Tile);
                Assert.That(city == null || city.Owner == u.Owner, Is.True, "敵の都市の上にいない");
            }

            foreach (var c in m.Cities)
            {
                Assert.That(c.Pop, Is.GreaterThanOrEqualTo(1));
                Assert.That(c.Hp, Is.InRange(0, 100));
                if (c.Production != Item.None) { Assert.That(c.ProductionProgress, Is.LessThanOrEqualTo(Catalog.Of(c.Production).Cost)); }
            }
        }

        /// <summary>乱択の命令を 1 手番に最大 8 つ出してから手番を終える。精算ごとに収入と都市の収穫の一致を確かめる。</summary>
        private static Match Play(int seed, int maxTurns = 30)
        {
            var m = Match.Create(new GameConfig { Turns = maxTurns }, seed);
            var random = new SeededRandom(seed * 7919);
            var harvestedIn = new Dictionary<int, HashSet<int>>();
            while (!m.IsOver)
            {
                var civ = m.Active;
                for (var k = 0; k < 8 && !m.IsOver; k++)
                {
                    var cands = Candidates(m);
                    var cmd = cands[random.Next(cands.Count)];
                    var hash = m.Hash();
                    if (cmd(m) != Rejection.None) { Assert.That(m.Hash(), Is.EqualTo(hash), "拒否は状態を変えない"); }
                    CheckInvariants(m);
                }

                if (m.IsOver) { break; }
                var turn = m.Turn;
                Assert.That(m.EndTurn(civ), Is.EqualTo(Rejection.None));
                Assert.That(m.Civs[civ].LastIncome, Is.EqualTo(Lab.HarvestedYield(m, civ, turn)), "収入 = この精算で収穫した都市の合計");
                if (!harvestedIn.TryGetValue(turn, out var set)) { harvestedIn[turn] = set = new HashSet<int>(); }
                foreach (var c in m.Cities)
                {
                    if (c.HarvestedBy == civ && c.HarvestedTurn == turn) { Assert.That(set.Add(c.Id), Is.True, $"都市 {c.Id} をターン {turn} に 2 回数えない"); }
                }

                CheckInvariants(m);
            }

            return m;
        }

        [Test]
        public void 乱択の命令の通しで不変条件を保ち決着する([Range(1, 12)] int seed)
        {
            var m = Play(seed);
            Assert.That(m.IsOver, Is.True);
            Assert.That(m.Turn, Is.LessThanOrEqualTo(30));
        }

        [Test]
        public void 乱択の命令の通しの最終ハッシュは固定値()
        {
            var a = Play(2026);
            var b = Play(2026);
            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));

            // 整数だけで書いているので .NET と Mono（Unity）で一致する
            Assert.That(a.Hash(), Is.EqualTo(0x63537A8Cu), $"ターン {a.Turn}、勝者 {a.Winner}、都市 {a.Cities.Count}、部隊 {a.Units.Count}");
        }
    }
}
