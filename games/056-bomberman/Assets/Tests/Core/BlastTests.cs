using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：硬い壁で爆風が止まる（走査の単体と対戦の両方）。</summary>
    public sealed class BlastTests
    {
        private static List<BlastCell> Scan(Lab.TextField field, int column, int row, int range)
        {
            var output = new List<BlastCell>();
            BlastScan.Scan(field, column, row, range, output);
            return output;
        }

        [Test]
        public void 硬い壁の手前で止まり壁のマスと向こう側は燃えない()
        {
            var field = new Lab.TextField(
                ".......",
                "...#...",
                ".......",
                ".#.....",
                ".......");
            var cells = Scan(field, 3, 2, 5);

            // 上 (3,3) は柱なので上は 0 マス。左・右・下は盤の端まで
            var set = new HashSet<int>();
            foreach (var c in cells) { set.Add(c.Cell); }
            Assert.That(set, Has.No.Member(field.Cell(3, 3)), "柱のマス");
            Assert.That(set, Has.No.Member(field.Cell(3, 4)), "柱の向こう");
            Assert.That(set, Has.Member(field.Cell(0, 2)), "左は盤の端まで");
            Assert.That(set, Has.Member(field.Cell(6, 2)), "右は盤の端まで");
            Assert.That(set, Has.Member(field.Cell(3, 0)), "下は盤の端まで");
        }

        [Test]
        public void 火力が届く長さでも硬い壁は越えない()
        {
            var field = new Lab.TextField(".#.......");
            var cells = Scan(field, 0, 0, 8);
            Assert.That(cells.Count, Is.EqualTo(1), "中心だけ");
        }

        [Test]
        public void 壊せる壁と爆弾とアイテムはそのマスを含めて止まる()
        {
            var field = new Lab.TextField(
                "...i...",
                "...+...",
                ".o.....",
                ".......");

            // 中心 (3,1)：上は (3,2) の壁で止まる、左は (1,1) ではなく行 1 には何もない
            var cells = Scan(field, 3, 1, 3);
            var stops = new Dictionary<int, BlastProbe>();
            foreach (var c in cells) { stops[c.Cell] = c.Stop; }
            Assert.That(stops[field.Cell(3, 2)], Is.EqualTo(BlastProbe.Wall));
            Assert.That(stops.ContainsKey(field.Cell(3, 3)), Is.False, "壁の向こうのアイテム");

            // 中心 (1,0)：上の (1,1) の爆弾で止まる
            var fromBelow = Scan(field, 1, 0, 3);
            var lastUp = fromBelow[1];
            Assert.That(lastUp.Cell, Is.EqualTo(field.Cell(1, 1)));
            Assert.That(lastUp.Stop, Is.EqualTo(BlastProbe.Bomb));
            Assert.That(fromBelow.Exists(c => c.Cell == field.Cell(1, 2)), Is.False);
        }

        [Test]
        public void 走査の順は中心と上右下左()
        {
            var field = new Lab.TextField(
                "...",
                "...",
                "...");
            var cells = Scan(field, 1, 1, 1);
            var expected = new[] { field.Cell(1, 1), field.Cell(1, 2), field.Cell(2, 1), field.Cell(1, 0), field.Cell(0, 1) };
            Assert.That(cells.ConvertAll(c => c.Cell), Is.EqualTo(expected));
        }

        [Test]
        public void 対戦の爆発でも柱の向こうは燃えず人物は倒れない()
        {
            // (2,1) の爆弾の上は柱 (2,2)。2 は柱の向こうの (2,3) にいる
            var match = Lab.Map(Lab.Config(), "#########",
                "#.2.....#",
                "#.#1#.#.#",
                "#......0#",
                "#########");
            match.AddBomb(0, 2, 1, 1, 2);
            match.Step(Lab.Idle());
            var flames = Lab.Cells(match.Events, MatchEventKind.Flame);
            Assert.That(flames, Has.Member(Lab.Cell(match, 4, 1)), "右へ 2 マス");
            Assert.That(flames, Has.No.Member(Lab.Cell(match, 5, 1)), "火力 2 の先");
            Assert.That(flames, Has.No.Member(Lab.Cell(match, 2, 2)), "柱");
            Assert.That(flames, Has.No.Member(Lab.Cell(match, 2, 3)), "柱の向こう");
            Assert.That(match.Fighters[2].Alive, Is.True);
            Assert.That(match.Fighters[0].Alive, Is.True);
        }

        [Test]
        public void 外周の壁も越えない()
        {
            var match = Lab.Map(Lab.Config(), "#####",
                "#..1#",
                "#.#.#",
                "#0..#",
                "#####");
            match.AddBomb(1, 3, 3, 1, 8);
            match.Step(Lab.Idle());
            var flames = Lab.Cells(match.Events, MatchEventKind.Flame);
            foreach (var cell in flames)
            {
                Assert.That(match.Arena.TileAt(cell), Is.Not.EqualTo(Tile.Hard));
            }

            Assert.That(match.Fighters[1].Alive, Is.False, "爆弾の上にいた");
        }
    }
}
