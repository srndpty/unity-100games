using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>霧：文明の窓口（CivView）は見えている・探索済みの物だけを出す。</summary>
    public sealed class CivViewTests
    {
        [Test]
        public void 見えていない敵の部隊と都市の中身は出さず見た都市の位置は覚える()
        {
            var m = Lab.Custom();
            m.PlaceCity(0, Lab.T(2, 4));
            var foeCity = m.PlaceCity(1, Lab.T(8, 4), pop: 4);
            m.PlaceCity(1, Lab.T(14, 8));
            var scout = m.Place(0, Item.Warrior, Lab.T(6, 4));
            var hidden = m.Place(1, Item.Warrior, Lab.T(12, 2));
            m.Start();
            var view = new CivView(m, 0);
            Assert.That(view.VisibleEnemies().Exists(u => u.Id == hidden.Id), Is.False, "霧の中の部隊");
            Assert.That(view.UnitAt(hidden.Tile), Is.Null);
            Assert.That(view.TerrainAt(Lab.T(15, 9)), Is.Null, "探索していない地形");
            var seen = view.CityAt(foeCity.Tile);
            Assert.That(seen, Is.Not.Null);
            Assert.That(seen!.Value.Visible, Is.True);
            Assert.That(seen.Value.Pop, Is.EqualTo(4));

            // 斥候が離れると、都市は位置と持ち主だけ
            Assert.That(m.Move(0, scout.Id, Lab.T(4, 4)), Is.EqualTo(Rejection.None));
            Assert.That(m.IsVisible(0, foeCity.Tile), Is.False);
            var remembered = view.CityAt(foeCity.Tile);
            Assert.That(remembered, Is.Not.Null, "見た都市の位置は覚える");
            Assert.That(remembered!.Value.Visible, Is.False);
            Assert.That(remembered.Value.Pop, Is.Zero, "人口は出さない");
            Assert.That(remembered.Value.Owner, Is.EqualTo(1));
            Assert.That(view.CityAt(Lab.T(14, 8)), Is.Null, "見ていない都市は出さない");
        }

        [Test]
        public void 観戦の窓口は霧を除いて全てを出し試合の霧は変えない()
        {
            var m = Lab.Custom();
            m.PlaceCity(0, Lab.T(2, 4));
            var far = m.PlaceCity(1, Lab.T(14, 8), pop: 3);
            var hidden = m.Place(1, Item.Warrior, Lab.T(12, 2));
            m.Start();
            var normal = new CivView(m, 0);
            var observer = CivView.Observer(m, 0);
            Assert.That(normal.Omniscient, Is.False);
            Assert.That(observer.Omniscient, Is.True);
            Assert.That(observer.VisibleEnemies().Exists(u => u.Id == hidden.Id), Is.True);
            Assert.That(observer.CityAt(far.Tile)!.Value.Pop, Is.EqualTo(3));
            for (var t = 0; t < m.Board.Count; t++) { Assert.That(observer.TerrainAt(t), Is.EqualTo(m.TerrainAt(t))); }
            Assert.That(observer.IsVisible(-1) || observer.IsVisible(m.Board.Count), Is.False, "盤の外は見えない");
            Assert.That(normal.VisibleEnemies().Exists(u => u.Id == hidden.Id), Is.False, "通常の窓口は霧のまま");
            Assert.That(m.IsExplored(0, far.Tile), Is.False, "観戦の窓口は探索の記録を変えない");
        }

        [Test]
        public void 移動先は見えている物だけで決め霧の中の部隊の位置を明かさない()
        {
            var m = Lab.Custom();
            m.PlaceCity(0, Lab.T(1, 1));
            m.PlaceCity(1, Lab.T(14, 8));
            var w = m.Place(0, Item.Horseman, Lab.T(5, 4));
            var scout = m.Place(0, Item.Warrior, Lab.T(9, 6)); // (8, 4) を探索してから離れる
            m.Start();
            Assert.That(m.Move(0, scout.Id, Lab.T(11, 6)), Is.EqualTo(Rejection.None));
            m.Place(1, Item.Warrior, Lab.T(9, 4)); // (8, 4) の隣。今は見えていない
            var view = new CivView(m, 0);
            Assert.That(m.IsVisible(0, Lab.T(9, 4)), Is.False);
            Assert.That(m.IsExplored(0, Lab.T(8, 4)), Is.True);
            var seen = view.Reachable(w.Id);
            var real = m.Reachable(w);
            Assert.That(seen[Lab.T(8, 4)].MovesLeft, Is.GreaterThan(0), "見えていない敵の隣でも止まらない見込み（位置を明かさない）");
            Assert.That(real[Lab.T(8, 4)].MovesLeft, Is.Zero, "本当は支配地域で止まる");
        }

        [Test]
        public void 乱択の通しの全ての局面で窓口の中身は見えている範囲だけ([Range(1, 6)] int seed)
        {
            var m = Match.Create(new GameConfig(), seed);
            var random = new IntGeometry.SeededRandom(seed);
            for (var step = 0; step < 600 && !m.IsOver; step++)
            {
                var civ = m.Active;
                var view = new CivView(m, civ);
                foreach (var e in view.VisibleEnemies()) { Assert.That(m.IsVisible(civ, e.Tile), Is.True); }
                foreach (var c in view.KnownCities())
                {
                    Assert.That(m.IsExplored(civ, c.Tile), Is.True, "知っている都市は探索済みのマス");
                    if (c.Owner != civ && !m.IsVisible(civ, c.Tile)) { Assert.That(c.Pop, Is.Zero); }
                }

                for (var t = 0; t < m.Board.Count; t++)
                {
                    Assert.That(view.TerrainAt(t) != null, Is.EqualTo(m.IsExplored(civ, t)));
                    if (m.IsVisible(civ, t)) { Assert.That(m.IsExplored(civ, t), Is.True, "見えていれば探索済み"); }
                }

                // 無作為に動かすか手番を終える
                var mine = view.MyUnits();
                if (mine.Count > 0 && random.Next(4) != 0)
                {
                    var u = mine[random.Next(mine.Count)];
                    if (u.Kind == Item.Settler && view.CheckFound(u.Id) == Rejection.None) { m.Found(civ, u.Id); continue; }
                    var targets = new List<int>(view.Reachable(u.Id).Keys);
                    m.Move(civ, u.Id, targets[random.Next(targets.Count)]);
                }
                else
                {
                    m.EndTurn(civ);
                }
            }
        }
    }
}
