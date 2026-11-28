using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>盤の生成と設定の検証。</summary>
    public sealed class SetupTests
    {
        [Test]
        public void 標準の盤は外周と偶数の柱が硬い壁で開始のL字は空いている()
        {
            var match = Match.Create(Lab.Config(), 1);
            var arena = match.Arena;
            Assert.That(arena.Width, Is.EqualTo(15));
            Assert.That(arena.Height, Is.EqualTo(13));
            for (var r = 0; r < arena.Height; r++)
            {
                for (var c = 0; c < arena.Width; c++)
                {
                    var tile = arena.TileAt(arena.Index(c, r));
                    var pillar = Arena.IsStandardPillar(arena.Width, arena.Height, c, r);
                    Assert.That(tile == Tile.Hard, Is.EqualTo(pillar), $"({c},{r})");
                    if (Arena.IsSpawnClearing(arena.Width, arena.Height, c, r)) { Assert.That(tile, Is.EqualTo(Tile.Floor)); }
                }
            }

            foreach (var f in match.Fighters)
            {
                Assert.That(f.Alive, Is.True);
                Assert.That(f.Column, Is.EqualTo(Arena.SpawnColumn(15, f.Seat)));
                Assert.That(f.Row, Is.EqualTo(Arena.SpawnRow(13, f.Seat)));
                Assert.That(f.Range, Is.EqualTo(2));
                Assert.That(f.Capacity, Is.EqualTo(1));
            }

            Assert.That(match.Fighters[0].Column, Is.EqualTo(1), "左上");
            Assert.That(match.Fighters[0].Row, Is.EqualTo(11));
            Assert.That(match.Fighters[3].Column, Is.EqualTo(13), "右下");
            Assert.That(match.Fighters[3].Row, Is.EqualTo(1));
        }

        [Test]
        public void 壊せる壁とアイテムの数は設定どおりでアイテムは全て壁の下()
        {
            Assert.That(Arena.SoftCandidateCount(15, 13), Is.EqualTo(101));
            for (var seed = 1; seed <= 30; seed++)
            {
                var arena = Match.Create(Lab.Config(), seed).Arena;
                int soft = 0, fire = 0, bomb = 0;
                for (var cell = 0; cell < arena.CellCount; cell++)
                {
                    if (arena.TileAt(cell) == Tile.Soft) { soft++; }
                    var item = arena.ItemUnder(cell);
                    if (item != Item.None) { Assert.That(arena.TileAt(cell), Is.EqualTo(Tile.Soft)); }
                    if (item == Item.Fire) { fire++; }
                    if (item == Item.Bomb) { bomb++; }
                    Assert.That(arena.VisibleItem(cell), Is.EqualTo(Item.None));
                }

                Assert.That(soft, Is.EqualTo(75));
                Assert.That(fire, Is.EqualTo(8));
                Assert.That(bomb, Is.EqualTo(8));
            }
        }

        [Test]
        public void 同じシードなら同じ盤で範囲内のどの割合でもシードで盤が変わる([Values(1, 30, 75, 99)] int percent)
        {
            var config = Lab.Config();
            config.SoftWallPercent = percent;
            config.FireItems = 0;
            config.BombItems = 0;
            Assert.That(Match.Create(config, 5).Hash(), Is.EqualTo(Match.Create(config, 5).Hash()));
            var hashes = new HashSet<uint>();
            for (var seed = 1; seed <= 10; seed++) { hashes.Add(Match.Create(config, seed).Hash()); }
            Assert.That(hashes.Count, Is.EqualTo(10));
        }

        [Test]
        public void 割合が0と100の盤も作れる()
        {
            var config = Lab.Config();
            config.SoftWallPercent = 0;
            config.FireItems = 0;
            config.BombItems = 0;
            Assert.That(Match.Create(config, 1).Arena.TileAt(Lab.Cell(Match.Create(config, 1), 5, 5)), Is.EqualTo(Tile.Floor));
            config.SoftWallPercent = 100;
            config.FireItems = 50;
            config.BombItems = 50;
            var full = Match.Create(config, 1).Arena;
            var soft = 0;
            for (var cell = 0; cell < full.CellCount; cell++)
            {
                if (full.TileAt(cell) == Tile.Soft) { soft++; }
            }

            Assert.That(soft, Is.EqualTo(101));
        }

        [Test]
        public void 既定の設定は有効()
        {
            Assert.That(Lab.Config().Validate(), Is.Empty);
        }

        private static void AssertBounds(Action<MatchConfig, int> set, int min, int max)
        {
            var ok = Lab.Config();
            set(ok, min);
            Assert.That(ok.Validate(), Is.Empty, $"下限 {min}");
            ok = Lab.Config();
            set(ok, max);
            Assert.That(ok.Validate(), Is.Empty, $"上限 {max}");
            var low = Lab.Config();
            set(low, min - 1);
            Assert.That(low.Validate(), Is.Not.Empty, $"下限 − 1");
            var high = Lab.Config();
            set(high, max + 1);
            Assert.That(high.Validate(), Is.Not.Empty, $"上限 + 1");
        }

        [Test]
        public void 各値の境界()
        {
            AssertBounds((c, v) => c.FuseTicks = v, 30, 600);
            AssertBounds((c, v) => c.FireTicks = v, 1, 120);
            AssertBounds((c, v) => c.Speed = v, 1, 128);
            AssertBounds((c, v) => c.CornerAssist = v, 0, 127);
            AssertBounds((c, v) => c.TimeLimitTicks = v, 60, 36000);
            AssertBounds((c, v) => { c.MaxRange = v; c.InitialRange = 1; }, 1, 15);
            AssertBounds((c, v) => c.InitialRange = v, 1, 8);
            AssertBounds((c, v) => { c.MaxBombs = v; c.InitialBombs = 1; }, 1, 10);
            AssertBounds((c, v) => c.InitialBombs = v, 1, 8);
        }

        [Test]
        public void アイテムの数が壁の数を超えると拒否する()
        {
            var config = Lab.Config();
            config.SoftWallPercent = 20;
            config.FireItems = 10;
            config.BombItems = 10;
            Assert.That(Arena.SoftWallCount(config), Is.EqualTo(20));
            Assert.That(config.Validate(), Is.Empty, "ちょうど");
            config.BombItems = 11;
            Assert.That(config.Validate(), Is.Not.Empty, "1 超え");
            Assert.Throws<ArgumentException>(() => Match.Create(config, 1));
            config.FireItems = int.MaxValue;
            Assert.That(config.Validate(), Is.Not.Empty, "桁あふれしない");
        }

        [Test]
        public void 渡した設定を後から書き換えても試合に効かない()
        {
            var config = Lab.Config();
            var match = Match.Create(config, 1);
            config.Speed = 100;
            config.FuseTicks = 0;
            match.Step(Lab.Only(0, Dir.Right));
            Assert.That(match.Fighters[0].Body.X, Is.EqualTo(256 + 15));
            Assert.That(match.Rules.Speed, Is.EqualTo(15));
            Assert.That(match.Rules.FuseTicks, Is.EqualTo(150));
            Assert.Throws<ArgumentNullException>(() => Match.Create(null!, 1));
        }

        [Test]
        public void 公開する規則は変更できない()
        {
            // 公開の口は読み取りだけ（setter も公開のフィールドもない）なので、検証を通らない値を試合の途中に入れられない
            var type = typeof(MatchRules);
            Assert.That(type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance), Is.Empty);
            foreach (var p in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                Assert.That(p.SetMethod, Is.Null, p.Name);
            }

            Assert.That(typeof(Match).GetProperty("Config"), Is.Null, "書き換えられる設定は公開しない");
        }

        [Test]
        public void 規則から作った設定を書き換えても元の試合と複製に効かない()
        {
            var match = Match.Create(Lab.Config(), 1);
            var clone = match.Clone();
            var derived = clone.Rules.ToConfig();
            derived.FuseTicks = 30;
            derived.Speed = 0;
            Assert.That(clone.Rules.FuseTicks, Is.EqualTo(150));
            Assert.That(match.Rules.Speed, Is.EqualTo(15));
            clone.Step(Lab.Only(0, Dir.Right));
            match.Step(Lab.Only(0, Dir.Right));
            Assert.That(clone.Hash(), Is.EqualTo(match.Hash()), "複製と元は同じ規則で進む");
        }

        [Test]
        public void 地図の誤りを拒否する()
        {
            Assert.Throws<ArgumentException>(() => Lab.Map(Lab.Config(), "###", "#x#", "###"));
            Assert.Throws<ArgumentException>(() => Lab.Map(Lab.Config(), "###", "#0", "###"));
            Assert.Throws<ArgumentException>(() => Lab.Map(Lab.Config(), "###"));
        }
    }
}
