using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：連鎖爆発が重複しない。連鎖の順序と、素朴な不動点の参照実装との照合。</summary>
    public sealed class ChainTests
    {
        private static Match Open()
        {
            return Lab.Map(Lab.Config(), "###########",
                "#0.......1#",
                "#.........#",
                "#.........#",
                "#.........#",
                "#.........#",
                "#2.......3#",
                "###########");
        }

        private static List<int> DetonatedIds(Match match)
        {
            var ids = new List<int>();
            foreach (var e in Lab.Of(match.Events, MatchEventKind.Detonated)) { ids.Add(e.BombId); }
            return ids;
        }

        [Test]
        public void 爆風が届いた爆弾は同じTickに連鎖して1回だけ爆発する()
        {
            var match = Open();
            var a = match.AddBomb(0, 2, 3, 1, 3);
            var b = match.AddBomb(1, 4, 3, 100, 1);
            match.Step(Lab.Idle());
            var detonated = Lab.Of(match.Events, MatchEventKind.Detonated);
            Assert.That(detonated.Count, Is.EqualTo(2));
            Assert.That(detonated[0].BombId, Is.EqualTo(a.Id));
            Assert.That(detonated[0].Cause, Is.EqualTo(0), "導火線");
            Assert.That(detonated[0].Order, Is.EqualTo(1));
            Assert.That(detonated[1].BombId, Is.EqualTo(b.Id));
            Assert.That(detonated[1].Cause, Is.EqualTo(a.Id), "連鎖の元");
            Assert.That(detonated[1].Order, Is.EqualTo(2));
            Assert.That(match.Bombs.Count, Is.Zero);
            Assert.That(match.Fighters[0].Placed, Is.Zero);
            Assert.That(match.Fighters[1].Placed, Is.Zero);
        }

        [Test]
        public void 二つの爆風が同じ爆弾に届いても1回()
        {
            var match = Open();
            match.AddBomb(0, 2, 3, 1, 3);
            var middle = match.AddBomb(0, 4, 3, 100, 1);
            match.AddBomb(0, 6, 3, 1, 3);
            match.Step(Lab.Idle());
            var ids = DetonatedIds(match);
            Assert.That(ids.Count, Is.EqualTo(3));
            Assert.That(ids.FindAll(id => id == middle.Id).Count, Is.EqualTo(1));
            Assert.That(match.Fighters[0].Placed, Is.Zero, "置いた数は爆発ごとに 1 ずつ戻る");
        }

        [Test]
        public void 互いに届き合う爆弾も1回ずつ()
        {
            var match = Open();
            var a = match.AddBomb(0, 2, 3, 1, 3);
            var b = match.AddBomb(1, 4, 3, 1, 3);
            match.Step(Lab.Idle());
            var detonated = Lab.Of(match.Events, MatchEventKind.Detonated);
            Assert.That(detonated.ConvertAll(e => e.BombId), Is.EqualTo(new[] { a.Id, b.Id }));
            Assert.That(detonated[1].Cause, Is.EqualTo(0), "導火線で先に列に入っていた");
        }

        [Test]
        public void 互いに届き合う連鎖の爆弾も1回ずつ()
        {
            var match = Open();
            var a = match.AddBomb(0, 2, 3, 1, 3);
            var b = match.AddBomb(1, 4, 3, 50, 3);
            var c = match.AddBomb(1, 4, 5, 50, 3);
            match.Step(Lab.Idle());
            Assert.That(DetonatedIds(match), Is.EqualTo(new[] { a.Id, b.Id, c.Id }));
        }

        [Test]
        public void 爆発の順番は導火線の通し番号のあと見つけた順()
        {
            var match = Open();

            // 中心の周りの 4 個を左・下・右・上の順に置く（番号は走査の順と逆）
            var left = match.AddBomb(0, 3, 3, 90, 1);
            var down = match.AddBomb(0, 4, 2, 90, 1);
            var right = match.AddBomb(0, 5, 3, 90, 1);
            var up = match.AddBomb(0, 4, 4, 90, 1);
            var center = match.AddBomb(0, 4, 3, 1, 1);
            var far = match.AddBomb(1, 8, 5, 1, 1);
            match.Step(Lab.Idle());
            Assert.That(DetonatedIds(match), Is.EqualTo(new[] { center.Id, far.Id, up.Id, right.Id, down.Id, left.Id }));
        }

        [Test]
        public void 一つの壁に二つの爆風が当たっても壊れるのは1回でアイテムは1個だけ出る()
        {
            var match = Lab.Map(Lab.Config(), "#########",
                "#0.....1#",
                "#...F...#",
                "#2.....3#",
                "#########");
            match.AddBomb(0, 2, 2, 1, 3);
            match.AddBomb(1, 6, 2, 1, 3);
            match.Step(Lab.Idle());
            Assert.That(Lab.Of(match.Events, MatchEventKind.WallBroken).Count, Is.EqualTo(1));
            Assert.That(Lab.Of(match.Events, MatchEventKind.ItemBurned).Count, Is.Zero, "壁の下のアイテムは燃えない");
            var wall = Lab.Cell(match, 4, 2);
            Assert.That(match.Arena.TileAt(wall), Is.EqualTo(Tile.Soft), "燃え終わるまでは壁");

            var revealed = Lab.RunUntil(match, MatchEventKind.ItemRevealed);
            Assert.That(Lab.Of(revealed, MatchEventKind.ItemRevealed).Count, Is.EqualTo(1));
            Assert.That(match.Arena.TileAt(wall), Is.EqualTo(Tile.Floor));
            Assert.That(match.Arena.VisibleItem(wall), Is.EqualTo(Item.Fire));
        }

        [Test]
        public void 床のアイテムに二つの爆風が当たっても消えるのは1回()
        {
            var match = Lab.Map(Lab.Config(), "#########",
                "#0.....1#",
                "#...b...#",
                "#2.....3#",
                "#########");
            match.AddBomb(0, 2, 2, 1, 3);
            match.AddBomb(1, 6, 2, 1, 3);
            match.Step(Lab.Idle());
            var burned = Lab.Of(match.Events, MatchEventKind.ItemBurned);
            Assert.That(burned.Count, Is.EqualTo(1));
            Assert.That(burned[0].Item, Is.EqualTo(Item.Bomb));
            Assert.That(match.Arena.VisibleItem(Lab.Cell(match, 4, 2)), Is.EqualTo(Item.None));
        }

        [Test]
        public void 燃えている壁に後から爆風が来ても壊れるのは1回()
        {
            var match = Lab.Map(Lab.Config(), "#########",
                "#0.....1#",
                "#...B...#",
                "#2.....3#",
                "#########");
            match.AddBomb(0, 2, 2, 1, 3);
            match.AddBomb(1, 6, 2, 10, 3);
            match.Step(Lab.Idle());
            Assert.That(Lab.Of(match.Events, MatchEventKind.WallBroken).Count, Is.EqualTo(1));
            var second = Lab.RunUntil(match, MatchEventKind.Detonated);
            Assert.That(Lab.Of(second, MatchEventKind.WallBroken).Count, Is.Zero);
            Assert.That(Lab.Cells(second, MatchEventKind.Flame), Has.Member(Lab.Cell(match, 4, 2)), "燃えている壁で止まる");
            Assert.That(Lab.Cells(second, MatchEventKind.Flame), Has.No.Member(Lab.Cell(match, 3, 2)), "壁の向こう");
            var revealed = Lab.RunUntil(match, MatchEventKind.ItemRevealed);
            Assert.That(Lab.Of(revealed, MatchEventKind.ItemRevealed).Count, Is.EqualTo(1));
        }

        [Test]
        public void 連鎖の結果は素朴な不動点と一致する([Range(1, 200)] int seed)
        {
            var match = Match.Create(Lab.Config(), seed);
            var random = new SeededRandom(seed * 7919);
            var floors = new List<int>();
            for (var cell = 0; cell < match.Arena.CellCount; cell++)
            {
                if (match.Arena.TileAt(cell) == Tile.Floor) { floors.Add(cell); }
            }

            for (var i = 0; i < 14 && floors.Count > 0; i++)
            {
                var k = random.Next(floors.Count);
                var cell = floors[k];
                floors.RemoveAt(k);
                match.AddBomb(random.Next(Match.Seats), match.Arena.Column(cell), match.Arena.Row(cell), 1 + random.Next(3), 1 + random.Next(6));
            }

            var before = match.Clone();

            // 参照：導火線が尽きる爆弾から始め、爆発する集合が増えなくなるまで全てを走査し直す
            var exploded = new SortedSet<int>();
            foreach (var b in before.Bombs)
            {
                if (b.Fuse == 1) { exploded.Add(b.Id); }
            }

            var flames = new SortedSet<int>();
            var walls = new SortedSet<int>();
            var items = new SortedSet<int>();
            var scan = new List<BlastCell>();
            var grew = true;
            while (grew)
            {
                grew = false;
                foreach (var b in before.Bombs)
                {
                    if (!exploded.Contains(b.Id)) { continue; }
                    scan.Clear();
                    BlastScan.Scan(before, before.Arena.Column(b.Cell), before.Arena.Row(b.Cell), b.Range, scan);
                    foreach (var hit in scan)
                    {
                        flames.Add(hit.Cell);
                        if (hit.Stop == BlastProbe.Wall) { walls.Add(hit.Cell); }
                        if (hit.Stop == BlastProbe.Item) { items.Add(hit.Cell); }
                        if (hit.Stop == BlastProbe.Bomb && exploded.Add(before.BombAt(hit.Cell)!.Id)) { grew = true; }
                    }
                }
            }

            match.Step(Lab.Idle());
            var ids = DetonatedIds(match);
            Assert.That(new SortedSet<int>(ids), Is.EqualTo(exploded), "爆発した集合");
            Assert.That(ids.Count, Is.EqualTo(exploded.Count), "1 個につき 1 回");
            Assert.That(Lab.Cells(match.Events, MatchEventKind.Flame), Is.EqualTo(flames), "燃えるマス");
            Assert.That(Lab.Cells(match.Events, MatchEventKind.WallBroken), Is.EqualTo(walls), "壊れた壁");
            Assert.That(Lab.Of(match.Events, MatchEventKind.WallBroken).Count, Is.EqualTo(walls.Count), "壁は 1 回ずつ");
            Assert.That(Lab.Cells(match.Events, MatchEventKind.ItemBurned), Is.EqualTo(items));
            foreach (var f in match.Fighters)
            {
                var own = 0;
                foreach (var b in match.Bombs)
                {
                    if (b.Owner == f.Seat) { own++; }
                }

                Assert.That(f.Placed, Is.EqualTo(own), "置いた数と盤の爆弾");
            }
        }
    }
}
