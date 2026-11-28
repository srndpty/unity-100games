using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>設置・アイテム・倒れる・決着・順位・再現性。</summary>
    public sealed class MatchTests
    {
        private static readonly string[] _lane =
        {
            "#########",
            "#0.....1#",
            "#.#.#.#.#",
            "#2.....3#",
            "#########",
        };

        [Test]
        public void 同じマスへの二度目の設置は拒否され状態は変わらない()
        {
            var config = Lab.Config();
            config.InitialBombs = 2;
            var two = Lab.Map(config, _lane);
            two.Step(Lab.Only(0, Dir.None, bomb: true));
            var hash = two.Clone();
            two.Step(Lab.Only(0, Dir.None, bomb: true));
            var rejected = Lab.Of(two.Events, MatchEventKind.PlaceRejected);
            Assert.That(rejected.Count, Is.EqualTo(1));
            Assert.That(rejected[0].Verdict, Is.EqualTo(PlaceVerdict.Occupied));
            Assert.That(two.Bombs.Count, Is.EqualTo(1));
            Assert.That(two.Fighters[0].Placed, Is.EqualTo(1));
            hash.Step(Lab.Idle());
            Assert.That(two.Hash(), Is.EqualTo(hash.Hash()), "拒否は何も変えない");
        }

        [Test]
        public void 置ける数を超える設置は拒否される()
        {
            var match = Lab.Map(Lab.Config(), _lane);
            match.Step(Lab.Only(0, Dir.None, bomb: true));
            Lab.Run(match, 20, Lab.Only(0, Dir.Right));
            Assert.That(match.CheckPlace(0), Is.EqualTo(PlaceVerdict.NoBombLeft));
            match.Step(Lab.Only(0, Dir.None, bomb: true));
            Assert.That(Lab.Of(match.Events, MatchEventKind.PlaceRejected)[0].Verdict, Is.EqualTo(PlaceVerdict.NoBombLeft));
            Assert.That(match.Bombs.Count, Is.EqualTo(1));
        }

        [Test]
        public void 倒れた人物と不参加の座席は置けない()
        {
            var match = Lab.Map(Lab.Config(), "#######",
                "#0...1#",
                "#..2..#",
                "#######");
            Assert.That(match.CheckPlace(3), Is.EqualTo(PlaceVerdict.Absent));
            match.AddBomb(2, 3, 1, 2, 1);
            match.Step(Lab.Only(3, Dir.None, bomb: true));
            Assert.That(match.Bombs.Count, Is.EqualTo(1), "不参加の座席の入力は無視");
            match.Step(Lab.Idle());
            Assert.That(match.Fighters[2].Alive, Is.False);
            Assert.That(match.IsOver, Is.False);
            Assert.That(match.CheckPlace(2), Is.EqualTo(PlaceVerdict.Down));
            match.Step(Lab.Only(2, Dir.None, bomb: true));
            Assert.That(match.Bombs.Count, Is.Zero, "倒れた人物の入力は無視");
        }

        [Test]
        public void アイテムを取ると上限まで伸びる()
        {
            var config = Lab.Config();
            config.MaxRange = 3;
            var match = Lab.Map(config, "#######",
                "#0ffb1#",
                "#2...3#",
                "#######");
            Lab.Run(match, 60, Lab.Only(0, Dir.Right));
            var f = match.Fighters[0];
            Assert.That(f.Range, Is.EqualTo(3), "2 + 1 + 1 だが上限 3");
            Assert.That(f.Capacity, Is.EqualTo(2));
            Assert.That(match.Arena.VisibleItem(Lab.Cell(match, 4, 2)), Is.EqualTo(Item.None));
        }

        [Test]
        public void 壁の下のアイテムは燃え終わってから出る()
        {
            var match = Lab.Map(Lab.Config(), "#########",
                "#0.....1#",
                "#..B....#",
                "#2.....3#",
                "#########");
            match.AddBomb(0, 5, 2, 1, 2);
            match.Step(Lab.Idle());
            var cell = Lab.Cell(match, 3, 2);
            Assert.That(match.Arena.VisibleItem(cell), Is.EqualTo(Item.None), "まだ壁");
            for (var i = 1; i < match.Config.FireTicks; i++)
            {
                match.Step(Lab.Idle());
                Assert.That(match.Arena.TileAt(cell), Is.EqualTo(Tile.Soft), $"{i} Tick 後");
            }

            match.Step(Lab.Idle());
            Assert.That(match.Arena.TileAt(cell), Is.EqualTo(Tile.Floor), "FireTicks 後に床");
            Assert.That(match.Arena.VisibleItem(cell), Is.EqualTo(Item.Bomb));
        }

        [Test]
        public void 炎の上に歩いて入ると倒れる()
        {
            var match = Lab.Map(Lab.Config(), _lane);
            match.AddBomb(1, 4, 3, 1, 1);
            match.Step(Lab.Idle());
            Assert.That(match.Arena.IsBurning(Lab.Cell(match, 3, 3)), Is.True);
            Lab.Run(match, 25, Lab.Only(0, Dir.Right));
            Assert.That(match.Fighters[0].Alive, Is.True, "まだ 2 列目");
            match.Step(Lab.Only(0, Dir.Right));
            Assert.That(match.Fighters[0].Alive, Is.False);
            Assert.That(match.Fighters[0].Column, Is.EqualTo(3));
        }

        [Test]
        public void 最後の一人が勝ち()
        {
            var match = Lab.Map(Lab.Config(), _lane);
            match.AddBomb(1, 1, 1, 10, 1);
            match.AddBomb(1, 1, 3, 20, 1);
            match.AddBomb(0, 7, 3, 30, 1);
            // 2 → 0 → 1 の順に自分のいるマスの爆弾で倒れる
            Lab.Run(match, 10, Lab.Idle());
            Assert.That(match.Fighters[2].Alive, Is.False);
            Assert.That(match.Fighters[0].Alive, Is.True);
            Lab.Run(match, 10, Lab.Idle());
            Assert.That(match.Fighters[0].Alive, Is.False);
            Assert.That(match.IsOver, Is.False);
            Lab.Run(match, 30, Lab.Idle());
            Assert.That(match.IsOver, Is.True);
            Assert.That(match.Winner, Is.EqualTo(3));
            Assert.That(match.TimedOut, Is.False);
            Assert.That(match.Tick, Is.EqualTo(30), "決着の Tick で止まる");
            Assert.That(match.Rank(3), Is.EqualTo(1));
            Assert.That(match.Rank(1), Is.EqualTo(2));
            Assert.That(match.Rank(0), Is.EqualTo(3));
            Assert.That(match.Rank(2), Is.EqualTo(4));
        }

        [Test]
        public void 同時に全員が倒れたら引き分けで順位は同着()
        {
            var match = Lab.Map(Lab.Config(), "#######",
                "#0.1..#",
                "#######");
            match.AddBomb(0, 2, 1, 1, 1);
            match.Step(Lab.Idle());
            Assert.That(match.IsOver, Is.True);
            Assert.That(match.Winner, Is.EqualTo(-1));
            Assert.That(match.Rank(0), Is.EqualTo(1));
            Assert.That(match.Rank(1), Is.EqualTo(1));
            Assert.That(match.Rank(2), Is.Zero, "不参加");
            Assert.That(Lab.Of(match.Events, MatchEventKind.Ended).Count, Is.EqualTo(1));
        }

        [Test]
        public void 時間切れは引き分け()
        {
            var config = Lab.Config();
            config.TimeLimitTicks = 60;
            var match = Lab.Map(config, _lane);
            Lab.Run(match, 59, Lab.Idle());
            Assert.That(match.IsOver, Is.False);
            Assert.That(match.RemainingTicks, Is.EqualTo(1));
            match.Step(Lab.Idle());
            Assert.That(match.IsOver, Is.True);
            Assert.That(match.TimedOut, Is.True);
            Assert.That(match.Winner, Is.EqualTo(-1));
            Assert.That(match.Rank(0), Is.EqualTo(1));
        }

        [Test]
        public void 決着の後は何も進まず置けない()
        {
            var match = Lab.Map(Lab.Config(), "#######",
                "#0..1.#",
                "#######");
            match.AddBomb(0, 4, 1, 1, 1);
            match.Step(Lab.Idle());
            Assert.That(match.Winner, Is.EqualTo(0));
            var hash = match.Hash();
            match.Step(Lab.Only(0, Dir.Right, bomb: true));
            Assert.That(match.Hash(), Is.EqualTo(hash));
            Assert.That(match.Events.Count, Is.Zero);
            Assert.That(match.CheckPlace(0), Is.EqualTo(PlaceVerdict.GameOver));
        }

        [Test]
        public void 入力が足りない座席は入力なしとして扱い_nullは拒否する()
        {
            var match = Lab.Map(Lab.Config(), _lane);
            match.Step(new[] { new FighterInput(Dir.Right, false) });
            Assert.That(match.Fighters[0].Body.X, Is.EqualTo(Units.Tile + 15));
            Assert.That(match.Fighters[1].Body.X, Is.EqualTo(7 * Units.Tile));
            Assert.Throws<ArgumentNullException>(() => match.Step(null!));
        }

        [Test]
        public void 始めた後は爆弾を直接置けない()
        {
            var match = Lab.Map(Lab.Config(), _lane);
            Assert.Throws<ArgumentException>(() => match.AddBomb(0, 2, 2, 10, 1), "柱");
            match.Step(Lab.Idle());
            Assert.Throws<InvalidOperationException>(() => match.AddBomb(0, 3, 1, 10, 1));
        }

        private static List<uint> Play(int seed, int ticks, Match? start = null)
        {
            var match = start ?? Match.Create(Lab.Config(), seed);
            var random = new SeededRandom(seed);
            var inputs = new FighterInput[Match.Seats];
            var hashes = new List<uint>();
            for (var t = 0; t < ticks && !match.IsOver; t++)
            {
                for (var s = 0; s < Match.Seats; s++) { inputs[s] = new FighterInput((Dir)random.Next(5), random.Next(20) == 0); }
                match.Step(inputs);
                hashes.Add(match.Hash());
            }

            return hashes;
        }

        [Test]
        public void 同じシードと入力なら同じ状態をたどる()
        {
            Assert.That(Play(7, 3000), Is.EqualTo(Play(7, 3000)));
            Assert.That(Play(7, 50), Is.Not.EqualTo(Play(8, 50)));
        }

        [Test]
        public void 乱数の入力の通しの最終ハッシュは固定値()
        {
            // 整数だけで書いているので .NET と Mono（Unity）で一致する
            var hashes = Play(7, 3000);
            Assert.That(hashes.Count, Is.EqualTo(180), "4 人とも無作為に置くので早く決着する");
            Assert.That(hashes[hashes.Count - 1], Is.EqualTo(0x7968ECB6u), $"{hashes.Count} Tick");
        }

        [Test]
        public void 複製は以後を共有しない()
        {
            var match = Match.Create(Lab.Config(), 3);
            Play(3, 200, match);
            var copy = match.Clone();
            Assert.That(copy.Hash(), Is.EqualTo(match.Hash()));
            var a = Play(11, 300, match);
            var b = Play(11, 300, copy);
            Assert.That(a, Is.EqualTo(b));
        }

        [Test]
        public void ハッシュは爆弾の持ち主と通過の印の違いを区別する()
        {
            var a = Lab.Map(Lab.Config(), _lane);
            a.AddBomb(0, 1, 3, 50, 1);
            var b = Lab.Map(Lab.Config(), _lane);
            b.AddBomb(1, 1, 3, 50, 1);
            Assert.That(a.Hash(), Is.Not.EqualTo(b.Hash()), "持ち主");

            // 同じ持ち主・位置の爆弾でも、上にいる人物に通過の印があるか（0 の上）ないか（0 の隣）で以後が分かれる
            var c = Lab.Map(Lab.Config(), _lane);
            c.AddBomb(0, 2, 3, 50, 1);
            var d = Lab.Map(Lab.Config(), _lane);
            d.AddBomb(0, 1, 3, 50, 1);
            Assert.That(c.Bombs[0].PassMask, Is.Zero);
            Assert.That(d.Bombs[0].PassMask, Is.EqualTo(1));
            Assert.That(c.Hash(), Is.Not.EqualTo(d.Hash()));
        }

        [Test]
        public void ハッシュは規則の違いを区別する()
        {
            var config = Lab.Config();
            config.FuseTicks = 151;
            Assert.That(Lab.Map(config, _lane).Hash(), Is.Not.EqualTo(Lab.Map(Lab.Config(), _lane).Hash()));
        }

        [Test]
        public void 乱数の入力の長い通しでも不変条件を守る([Range(1, 20)] int seed)
        {
            var match = Match.Create(Lab.Config(), seed);
            var random = new SeededRandom(seed + 1000);
            var inputs = new FighterInput[Match.Seats];
            for (var t = 0; t < 4000 && !match.IsOver; t++)
            {
                for (var s = 0; s < Match.Seats; s++) { inputs[s] = new FighterInput((Dir)random.Next(5), random.Next(15) == 0); }
                match.Step(inputs);
                foreach (var f in match.Fighters)
                {
                    var own = 0;
                    foreach (var b in match.Bombs)
                    {
                        if (b.Owner == f.Seat) { own++; }
                    }

                    Assert.That(f.Placed, Is.EqualTo(own));
                    Assert.That(f.Placed, Is.LessThanOrEqualTo(f.Capacity));
                    Assert.That(f.Range, Is.InRange(match.Config.InitialRange, match.Config.MaxRange));
                    if (!f.Alive) { continue; }

                    // 生きている人物は、通れないマスに重ならない
                    for (var c = 0; c < match.Width; c++)
                    {
                        for (var r = 0; r < match.Height; r++)
                        {
                            var cellBox = new Box(c * Units.Tile, r * Units.Tile, Units.Tile, Units.Tile);
                            if (f.Body.Overlaps(cellBox)) { Assert.That(match.IsSolidFor(f.Seat, c, r), Is.False, $"Tick {match.Tick} 座席 {f.Seat}"); }
                        }
                    }
                }
            }
        }
    }
}
