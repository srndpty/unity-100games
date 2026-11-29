using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>六角形のマスと地図の生成。</summary>
    public sealed class MapTests
    {
        // 奇数行を右へずらす並びの隣（偶数行・奇数行）：素朴な参照
        private static readonly (int Dc, int Dr)[] _evenRow = { (1, 0), (0, -1), (-1, -1), (-1, 0), (-1, 1), (0, 1) };
        private static readonly (int Dc, int Dr)[] _oddRow = { (1, 0), (1, -1), (0, -1), (-1, 0), (0, 1), (1, 1) };

        private static List<int> NaiveNeighbors(int index)
        {
            int col = index % 16, row = index / 16;
            var list = new List<int>();
            foreach (var (dc, dr) in (row & 1) == 0 ? _evenRow : _oddRow)
            {
                int c = col + dc, r = row + dr;
                if (c >= 0 && c < 16 && r >= 0 && r < 10) { list.Add((r * 16) + c); }
            }

            list.Sort();
            return list;
        }

        [Test]
        public void 並びと軸座標の変換は全てのマスで往復する()
        {
            var board = Lab.Board;
            for (var i = 0; i < board.Count; i++)
            {
                Assert.That(board.IndexOf(board.HexOf(i)), Is.EqualTo(i));
            }

            Assert.That(board.IndexOf(new Hex(-50, 3)), Is.EqualTo(-1));
        }

        [Test]
        public void 隣と距離は並びの素朴な隣の表と幅優先の距離に一致する()
        {
            var board = Lab.Board;
            for (var i = 0; i < board.Count; i++)
            {
                var ours = new List<int>(board.Neighbors(i));
                ours.Sort();
                Assert.That(ours, Is.EqualTo(NaiveNeighbors(i)), $"マス {i}");
            }

            for (var a = 0; a < board.Count; a++)
            {
                var dist = new int[board.Count];
                for (var i = 0; i < dist.Length; i++) { dist[i] = -1; }
                var queue = new Queue<int>();
                dist[a] = 0;
                queue.Enqueue(a);
                while (queue.Count > 0)
                {
                    var x = queue.Dequeue();
                    foreach (var n in NaiveNeighbors(x))
                    {
                        if (dist[n] >= 0) { continue; }
                        dist[n] = dist[x] + 1;
                        queue.Enqueue(n);
                    }
                }

                for (var b = 0; b < board.Count; b++) { Assert.That(board.Distance(a, b), Is.EqualTo(dist[b]), $"{a} → {b}"); }
            }
        }

        [Test]
        public void 点対称の向かいは距離と隣を保つ()
        {
            var board = Lab.Board;
            for (var a = 0; a < board.Count; a++)
            {
                for (var b = 0; b < board.Count; b++) { Assert.That(board.Distance(board.Mirror(a), board.Mirror(b)), Is.EqualTo(board.Distance(a, b))); }
            }
        }

        [Test]
        public void 地図は点対称で開始地点がつながり遺跡は対称に置く([Range(1, 120)] int seed)
        {
            var rules = GameRules.From(Lab.Config());
            var map = MapGen.Generate(rules, RandomSeries.Derive(seed, 0, RandomPurpose.Map));
            var board = rules.Board;
            var ruins = 0;
            for (var i = 0; i < board.Count; i++)
            {
                Assert.That(map.Terrain[board.Mirror(i)], Is.EqualTo(map.Terrain[i]), $"マス {i}");
                Assert.That(map.Ruins[board.Mirror(i)], Is.EqualTo(map.Ruins[i]));
                if (map.Ruins[i])
                {
                    ruins++;
                    Assert.That(Catalog.Of(map.Terrain[i]).Passable, Is.True, "遺跡は通れるマス");
                }
            }

            Assert.That(ruins, Is.EqualTo(rules.Ruins));
            Assert.That(map.Starts[1], Is.EqualTo(board.Mirror(map.Starts[0])));
            Assert.That(MapGen.Connected(board, map.Terrain, map.Starts[0], map.Starts[1]), Is.True);
            foreach (var s in map.Starts)
            {
                Assert.That(Catalog.Of(map.Terrain[s]).CityOk, Is.True, "開始地点に都市を建てられる");
                foreach (var nb in board.Neighbors(s)) { Assert.That(Catalog.Of(map.Terrain[nb]).Passable, Is.True); }
            }
        }

        [Test]
        public void 試合の始めは各文明に開拓者と戦士があり文明0の手番()
        {
            var m = Match.Create(Lab.Config(), 7);
            Assert.That(m.Turn, Is.EqualTo(1));
            Assert.That(m.Active, Is.Zero);
            for (var civ = 0; civ < 2; civ++)
            {
                var mine = new List<Item>();
                foreach (var u in m.Units)
                {
                    if (u.Owner == civ) { mine.Add(u.Kind); }
                }

                Assert.That(mine, Is.EquivalentTo(new[] { Item.Settler, Item.Warrior }));
            }

            Assert.That(m.Hash(), Is.EqualTo(Match.Create(Lab.Config(), 7).Hash()), "同じシードなら同じ");
            Assert.That(m.Hash(), Is.Not.EqualTo(Match.Create(Lab.Config(), 8).Hash()));
        }

        [Test]
        public void 設定の範囲の外と奇数の高さは拒否する()
        {
            Assert.That(Lab.Config().Validate(), Is.Empty);
            Assert.That(new GameConfig { Height = 9 }.Validate(), Is.Not.Empty);
            Assert.That(new GameConfig { Ruins = 3 }.Validate(), Is.Not.Empty);
            Assert.That(new GameConfig { DamageMin = 70, DamageMax = 60 }.Validate(), Is.Not.Empty);
            Assert.That(new GameConfig { Turns = 0 }.Validate(), Is.Not.Empty);
            Assert.Throws<System.ArgumentException>(() => GameRules.From(new GameConfig { Turns = 0 }));
        }
    }
}
