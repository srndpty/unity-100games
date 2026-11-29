using System.Collections.Generic;
using System.Text;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// 霧の窓口の保証（レビュー対応）：遺跡の記憶・問い合わせが霧の中を明かさない・相手の部隊の写し・観測同値性
    /// （隠れた状態だけが違う 2 つの世界で、窓口の答えが全て同じ）。
    /// </summary>
    public sealed class FogTests
    {
        private static readonly int _ruin = Lab.T(6, 4);

        /// <summary>
        /// 文明 0 の斥候が遺跡を見てから離れ、文明 1 の手番で <paramref name="enemyTakes"/> なら霧の中の戦士が遺跡を取る（無ければ文明 1 に戦士がいない）。
        /// 文明 0 の次の手番の始めで返す。
        /// </summary>
        private static (Match M, Unit Scout) RuinWorld(bool enemyTakes)
        {
            var ruins = new bool[160];
            ruins[_ruin] = true;
            var m = Match.Custom(Lab.Config(), Lab.Plain(), ruins);
            m.PlaceCity(0, Lab.T(1, 4));
            var scout = m.Place(0, Item.Warrior, Lab.T(4, 4));
            m.PlaceCity(1, Lab.T(14, 4));
            var raider = enemyTakes ? m.Place(1, Item.Warrior, Lab.T(8, 4)) : null;
            m.Start();
            Assert.That(new CivView(m, 0).HasRuin(_ruin), Is.True, "斥候から遺跡が見える");
            Assert.That(m.Move(0, scout.Id, Lab.T(2, 4)), Is.EqualTo(Rejection.None));
            Assert.That(m.IsVisible(0, _ruin), Is.False, "離れると霧の中");
            Assert.That(m.EndTurn(0), Is.EqualTo(Rejection.None));
            if (raider != null) { Assert.That(m.Move(1, raider.Id, _ruin), Is.EqualTo(Rejection.None)); }
            Assert.That(m.EndTurn(1), Is.EqualTo(Rejection.None));
            Assert.That(m.HasRuin(_ruin), Is.EqualTo(!enemyTakes));
            return (m, scout);
        }

        [Test]
        public void 霧の中で取られた遺跡は最後に見たまま出し再び見ると消える()
        {
            var (m, scout) = RuinWorld(true);
            var view = new CivView(m, 0);
            Assert.That(view.HasRuin(_ruin), Is.True, "霧の中で取られたことは分からない");
            var copy = m.Clone();
            Assert.That(copy.Hash(), Is.EqualTo(m.Hash()), "複製は遺跡の記憶も写す");
            Assert.That(new CivView(copy, 0).HasRuin(_ruin), Is.True);

            Assert.That(m.Move(0, scout.Id, Lab.T(4, 4)), Is.EqualTo(Rejection.None));
            Assert.That(m.IsVisible(0, _ruin), Is.True);
            Assert.That(view.HasRuin(_ruin), Is.False, "再び見ると今の値");
            Assert.That(m.Hash(), Is.Not.EqualTo(copy.Hash()));
            Assert.That(new CivView(copy, 0).HasRuin(_ruin), Is.True, "複製の記憶は元の試合の観測で変わらない");
        }

        /// <summary>窓口から読める物を全て文字にする（相手のスコアは公開の値なので除く）。</summary>
        private static string Observe(Match m, int civ)
        {
            var view = new CivView(m, civ);
            var sb = new StringBuilder();
            sb.Append($"ターン {view.Turn} 手番 {view.Active} 研究 {view.Research} {view.ScienceStock} 収入 {view.LastIncome} 技術 {view.KnownCount} 探索 {view.ExploredCount} スコア {view.Score(civ)}\n");
            for (var t = 0; t < view.Board.Count; t++)
            {
                sb.Append($"{t}:{view.TerrainAt(t)}/{view.HasRuin(t)}/{view.IsVisible(t)}/{view.IsExplored(t)}");
                if (view.UnitAt(t) is { } u) { sb.Append($"/部隊 {u.Id} {u.Owner} {u.Kind} {u.Hp} {u.MovesLeft} {u.Attacked}"); }
                if (view.CityAt(t) is { } c) { sb.Append($"/都市 {c.Id} {c.Owner} {c.Name} {c.Visible} {c.Pop} {c.Hp} {c.Buildings}"); }
                sb.Append('\n');
            }

            foreach (var e in view.VisibleEnemies()) { sb.Append($"敵 {e.Id} {e.Tile}\n"); }
            foreach (var u in view.MyUnits())
            {
                var reach = new List<string>();
                foreach (var kv in view.Reachable(u.Id)) { reach.Add($"{kv.Key}={kv.Value.MovesLeft}<{kv.Value.From}"); }
                reach.Sort(System.StringComparer.Ordinal);
                sb.Append($"部隊 {u.Id} 移動 {string.Join(",", reach)} 建てる {view.CheckFound(u.Id)}\n");
                for (var t = 0; t < view.Board.Count; t++)
                {
                    sb.Append($"{(int)view.CheckAttack(u.Id, t)}");
                    if (view.PreviewAttack(u.Id, t) is { } p) { sb.Append($"[{p}]"); }
                }

                sb.Append('\n');
            }

            foreach (var c in view.MyCities())
            {
                sb.Append($"都市 {c.Id} 見込み {view.ExpectedYield(c.Id)}");
                for (var i = Item.Settler; i <= Item.Walls; i++) { sb.Append($" {view.CanBuild(c.Id, i)}"); }
                sb.Append('\n');
            }

            for (var t = Tech.Pottery; t <= Tech.Mathematics; t++) { sb.Append($"{view.CanResearch(t)} "); }
            return sb.ToString();
        }

        [Test]
        public void 隠れた状態だけが違う2つの世界で窓口の答えは全て同じ()
        {
            // 世界 A：霧の中に敵の戦士がいて、見た遺跡を取った。世界 B：敵の戦士はいない、遺跡は残っている
            var (a, _) = RuinWorld(true);
            var (b, _) = RuinWorld(false);
            Assert.That(a.Hash(), Is.Not.EqualTo(b.Hash()), "本当の状態は違う");
            Assert.That(Observe(a, 0), Is.EqualTo(Observe(b, 0)));
        }

        [Test]
        public void 攻撃の問い合わせは見えていないマスで敵の有無に依らず同じ答え()
        {
            Match World(bool hidden)
            {
                var m = Lab.Custom();
                m.PlaceCity(0, Lab.T(1, 4));
                m.Place(0, Item.Archer, Lab.T(3, 4));
                m.PlaceCity(1, Lab.T(14, 4));
                if (hidden) { m.Place(1, Item.Warrior, Lab.T(8, 4)); }
                m.Start();
                return m;
            }

            var with = World(true);
            var without = World(false);
            var archer = with.Units[0].Id;
            for (var t = 0; t < 160; t++)
            {
                var r = new CivView(with, 0).CheckAttack(archer, t);
                Assert.That(r, Is.EqualTo(new CivView(without, 0).CheckAttack(archer, t)), $"マス {t}");
                if (!with.IsVisible(0, t)) { Assert.That(r, Is.EqualTo(Rejection.NotVisible)); }
            }
        }

        [Test]
        public void 都市を建てる問い合わせは知っている都市だけで決め命令は本当の状態で拒否する()
        {
            // 視界 1・都市の間 6：距離 4 の霧の中の都市は窓口に出ない
            var config = Lab.Config();
            config.UnitSight = 1;
            config.CitySight = 1;
            config.CityMinDistance = 6;
            Match World(bool hiddenCity)
            {
                var m = Lab.Custom(config);
                m.PlaceCity(0, Lab.T(0, 0));
                m.Place(0, Item.Settler, Lab.T(4, 4));
                m.PlaceCity(1, hiddenCity ? Lab.T(8, 4) : Lab.T(15, 9));
                m.Start();
                return m;
            }

            var hidden = World(true);
            var settler = hidden.Units[0].Id;
            Assert.That(hidden.IsVisible(0, Lab.T(8, 4)), Is.False);
            Assert.That(new CivView(hidden, 0).CheckFound(settler), Is.EqualTo(Rejection.None), "見えていない都市で答えを変えない");
            Assert.That(new CivView(World(false), 0).CheckFound(settler), Is.EqualTo(Rejection.None));
            var before = hidden.Hash();
            Assert.That(hidden.Found(0, settler), Is.EqualTo(Rejection.TooCloseToCity), "命令は本当の状態で拒否する");
            Assert.That(hidden.Hash(), Is.EqualTo(before));
        }

        [Test]
        public void 相手の部隊の写しは残りの移動力と攻撃済みを出さない()
        {
            var m = Lab.Custom();
            m.PlaceCity(0, Lab.T(1, 4));
            m.Place(0, Item.Warrior, Lab.T(4, 4));
            m.PlaceCity(1, Lab.T(14, 4));
            var foe = m.Place(1, Item.Horseman, Lab.T(6, 4));
            m.Start(1);
            Assert.That(foe.MovesLeft, Is.EqualTo(4));
            var view = new CivView(m, 0);
            var seen = view.UnitAt(foe.Tile)!.Value;
            Assert.That(seen.MovesLeft, Is.Zero);
            Assert.That(seen.Attacked, Is.False);
            Assert.That(view.VisibleEnemies()[0].MovesLeft, Is.Zero);
            Assert.That(new CivView(m, 1).MyUnits()[0].MovesLeft, Is.EqualTo(4), "自分の部隊は正しい値");
        }

        [Test]
        public void 移動の途中で見えたマスも探索済みになり1マスずつ動かしたときと同じ()
        {
            Match World()
            {
                // 都市（6, 6）が行き先の辺りを探索済みにする（探索していないマスには動かせない）
                var m = Lab.Custom();
                m.PlaceCity(0, Lab.T(6, 6));
                m.Place(0, Item.Horseman, Lab.T(2, 4));
                m.PlaceCity(1, Lab.T(15, 9));
                m.Start();
                return m;
            }

            var once = World();
            var before = once.Clone();
            var steps = World();
            var unit = once.Units[0].Id;
            var target = Lab.T(6, 4);
            var path = Movement.Path(new CivView(once, 0).Reachable(unit), target);
            Assert.That(path.Count, Is.EqualTo(4));
            Assert.That(once.Move(0, unit, target), Is.EqualTo(Rejection.None));
            foreach (var step in path) { Assert.That(steps.Move(0, unit, step), Is.EqualTo(Rejection.None)); }
            var middle = 0;
            for (var t = 0; t < 160; t++)
            {
                Assert.That(once.IsExplored(0, t), Is.EqualTo(steps.IsExplored(0, t)), $"マス {t}");
                if (once.IsExplored(0, t) && !before.IsExplored(0, t) && once.Board.Distance(t, target) > 2) { middle++; }
            }

            Assert.That(middle, Is.GreaterThan(0), "行き先からは見えない、途中で見えたマスも探索済み");
            Assert.That(once.Units[0].Tile, Is.EqualTo(steps.Units[0].Tile));
        }

        [Test]
        public void 霧の中の敵が見えたら移動はそこで止まり残りの移動力を残す()
        {
            // 都市（6, 6）が行き先の辺りを探索済みにする。敵の戦士（6, 2）は都市からも出発点からも見えず、途中の（5, 4）から見える
            var m = Lab.Custom();
            m.PlaceCity(0, Lab.T(6, 6));
            var horse = m.Place(0, Item.Horseman, Lab.T(2, 4));
            m.PlaceCity(1, Lab.T(15, 9));
            var hidden = m.Place(1, Item.Warrior, Lab.T(6, 2));
            m.Start();
            Assert.That(m.IsVisible(0, hidden.Tile), Is.False);
            var target = Lab.T(6, 4);
            Assert.That(new CivView(m, 0).Reachable(horse.Id).ContainsKey(target), Is.True, "見えている物では行ける");
            Assert.That(m.Move(0, horse.Id, target), Is.EqualTo(Rejection.None), "拒否せずに途中まで進む");
            Assert.That(horse.Tile, Is.Not.EqualTo(target));
            Assert.That(m.IsVisible(0, hidden.Tile), Is.True, "敵に気づいた");
            Assert.That(horse.MovesLeft, Is.GreaterThan(0), "支配地域の外で止まれば移動力を残す");
            Assert.That(Lab.Of(m, GameEventKind.MoveStopped), Has.Count.EqualTo(1));
            Assert.That(m.Board.Distance(horse.Tile, hidden.Tile), Is.GreaterThan(1));
        }

        [Test]
        public void 点対称の盤で両方の文明の移動先と経路は鏡写し([Range(1, 5)] int seed)
        {
            var config = new GameConfig();
            var source = Match.Create(config, seed);
            var terrain = new Terrain[source.Board.Count];
            for (var t = 0; t < terrain.Length; t++) { terrain[t] = source.TerrainAt(t); }
            var board = source.Board;
            var checkedTiles = 0;
            for (var p = 0; p < board.Count / 2; p += 5)
            {
                var q = board.Mirror(p);
                if (!Catalog.Of(terrain[p]).Passable || board.Distance(p, q) < 6) { continue; }
                // 同じ場面を、それぞれの文明の手番から始める（手番でない文明の部隊は移動力が無い）
                Match Scene(int active)
                {
                    var m = Match.Custom(config, terrain, seed: seed);
                    m.Place(0, Item.Horseman, p);
                    m.Place(1, Item.Horseman, q);
                    m.Start(active);
                    return m;
                }

                var ma = Scene(0);
                var mb = Scene(1);
                var ra = new CivView(ma, 0).Reachable(ma.Units[0].Id);
                var rb = new CivView(mb, 1).Reachable(mb.Units[1].Id);
                Assert.That(rb.Count, Is.EqualTo(ra.Count), $"マス {p}");
                foreach (var kv in ra)
                {
                    var mirror = board.Mirror(kv.Key);
                    Assert.That(rb.ContainsKey(mirror), Is.True, $"マス {p} → {kv.Key}");
                    Assert.That(rb[mirror].MovesLeft, Is.EqualTo(kv.Value.MovesLeft));
                    var pa = Movement.Path(ra, kv.Key);
                    var pb = Movement.Path(rb, mirror);
                    for (var i = 0; i < pa.Count; i++) { pa[i] = board.Mirror(pa[i]); }
                    Assert.That(pb, Is.EqualTo(pa), $"マス {p} → {kv.Key} の経路");
                }

                checkedTiles++;
            }

            Assert.That(checkedTiles, Is.GreaterThan(3));
        }
    }
}
