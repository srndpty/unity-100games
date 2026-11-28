using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>題材固有：爆破後の地形と当たり判定が一致する（地形マスクの削り・変わった範囲・円の重なり）。</summary>
    public sealed class TerrainTests
    {
        /// <summary>素朴な参照：bool の 2 次元配列に同じ式で塗り・削る。</summary>
        private sealed class Reference
        {
            private readonly bool[,] _solid = new bool[Terrain.Width, Terrain.Height];

            public bool this[int x, int y] => x >= 0 && y >= 0 && x < Terrain.Width && y < Terrain.Height && _solid[x, y];

            public void Fill(int x0, int y0, int x1, int y1)
            {
                for (var y = Math.Max(0, y0); y <= Math.Min(Terrain.Height - 1, y1); y++)
                {
                    for (var x = Math.Max(0, x0); x <= Math.Min(Terrain.Width - 1, x1); x++) { _solid[x, y] = true; }
                }
            }

            public int Carve(int cx, int cy, int r)
            {
                var n = 0;
                for (var y = Math.Max(0, cy - r); y <= Math.Min(Terrain.Height - 1, cy + r); y++)
                {
                    for (var x = Math.Max(0, cx - r); x <= Math.Min(Terrain.Width - 1, cx + r); x++)
                    {
                        long dx = x - cx, dy = y - cy;
                        if ((dx * dx) + (dy * dy) <= (long)r * r && _solid[x, y])
                        {
                            _solid[x, y] = false;
                            n++;
                        }
                    }
                }

                return n;
            }
        }

        private static void AssertSame(Terrain terrain, Reference reference, string label)
        {
            for (var y = 0; y < Terrain.Height; y++)
            {
                for (var x = 0; x < Terrain.Width; x++)
                {
                    if (terrain.IsSolid(x, y) != reference[x, y]) { Assert.Fail($"{label}: ({x},{y}) がマスク {terrain.IsSolid(x, y)}・参照 {reference[x, y]}"); }
                }
            }
        }

        [Test]
        public void 爆発で削った地形は素朴な参照と全ピクセルで一致する()
        {
            var rules = Lab.Rules();
            var world = World.FromSketch(rules, new TerrainSketch().Fill(0, 0, Terrain.Width - 1, 300).Fill(400, 300, 700, 420), Array.Empty<(int, int, int)>());
            var reference = new Reference();
            reference.Fill(0, 0, Terrain.Width - 1, 300);
            reference.Fill(400, 300, 700, 420);
            var random = new SeededRandom(57);
            var weapons = new[] { Weapon.Bazooka, Weapon.Grenade, Weapon.Shotgun, Weapon.Dynamite };
            for (var i = 0; i < 200; i++)
            {
                // 盤の端・角・外にかかる中心も含める
                var cx = random.Next(Terrain.Width + 120) - 60;
                var cy = random.Next(Terrain.Height + 120) - 60;
                var weapon = weapons[random.Next(4)];
                var before = world.Terrain.Revision;
                world.Explode(cx, cy, weapon);
                var removed = reference.Carve(cx, cy, rules.Blast(weapon).Radius);
                var exploded = Lab.Of(world, WorldEventKind.Exploded);
                Assert.That(exploded[exploded.Count - 1].Amount, Is.EqualTo(removed), $"{i} 回目の削った数");
                Assert.That(world.Terrain.Revision, Is.EqualTo(before + 1));
                world.ClearEvents();
                if (i % 40 == 39) { AssertSame(world.Terrain, reference, $"{i + 1} 回の後"); }
            }

            AssertSame(world.Terrain, reference, "最後");
        }

        [Test]
        public void 変わった範囲は実際に変わったピクセルを全て含む()
        {
            var rules = Lab.Rules();
            var world = World.FromSketch(rules, Lab.Flat(300), Array.Empty<(int, int, int)>());
            var random = new SeededRandom(3);
            for (var i = 0; i < 30; i++)
            {
                var before = new bool[Terrain.Width, Terrain.Height];
                for (var y = 0; y < Terrain.Height; y++)
                {
                    for (var x = 0; x < Terrain.Width; x++) { before[x, y] = world.Terrain.IsSolid(x, y); }
                }

                var revision = world.Terrain.Revision;
                world.Explode(random.Next(Terrain.Width), random.Next(320), Weapon.Dynamite);
                var rect = world.Terrain.ChangedSince(revision);
                for (var y = 0; y < Terrain.Height; y++)
                {
                    for (var x = 0; x < Terrain.Width; x++)
                    {
                        if (before[x, y] != world.Terrain.IsSolid(x, y)) { Assert.That(rect.Contains(x, y), Is.True, $"({x},{y}) が {rect} の外"); }
                    }
                }
            }

            Assert.That(world.Terrain.ChangedSince(world.Terrain.Revision).IsEmpty, Is.True, "最新の版の後は空");
            Assert.That(world.Terrain.ChangedSince(0).Union(PixelRect.Empty), Is.EqualTo(world.Terrain.ChangedSince(0)));
        }

        [Test]
        public void 円の重なりは全ピクセルの素朴な判定と一致する()
        {
            var rules = Lab.Rules();
            var world = World.FromSketch(rules, new TerrainSketch().Fill(0, 0, Terrain.Width - 1, 200).Hole(300, 190, 30).Fill(600, 260, 601, 300), Array.Empty<(int, int, int)>());
            var t = world.Terrain;
            var random = new SeededRandom(9);
            for (var i = 0; i < 3000; i++)
            {
                var cx = random.Next(Terrain.Width + 20) - 10;
                var cy = random.Next(320) - 10;
                var r = 1 + random.Next(10);
                var naive = false;
                for (var dy = -r; dy <= r && !naive; dy++)
                {
                    for (var dx = -r; dx <= r && !naive; dx++)
                    {
                        if ((dx * dx) + (dy * dy) <= r * r && t.IsSolid(cx + dx, cy + dy)) { naive = true; }
                    }
                }

                Assert.That(t.CircleOverlaps(cx, cy, r), Is.EqualTo(naive), $"({cx},{cy}) r {r}");
            }
        }

        [Test]
        public void 削った穴の上にいた人物は落ちて穴の底で止まる()
        {
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 300, 800);
            var worm = world.Worms[0];
            Assert.That(worm.Grounded, Is.True);
            world.Explode(worm.Px, 100, Weapon.Dynamite);
            Lab.Settle(world);
            Assert.That(world.IsQuiet, Is.True);
            Assert.That(worm.Gone, Is.False);
            Assert.That(worm.Py, Is.LessThan(100), "穴の中まで落ちた");
            Assert.That(world.Terrain.CircleOverlaps(worm.Px, worm.Py, rules.WormRadius), Is.False, "地形に埋まらない");
            Assert.That(world.Terrain.CircleOverlaps(worm.Px, worm.Py - 1, rules.WormRadius), Is.True, "穴の底に立っている");
        }

        [Test]
        public void 生成は同じシードで同じ地形になり水より上に人物が立つ([Range(1, 20)] int seed)
        {
            var rules = Lab.Rules();
            var a = World.Generate(rules, seed);
            var b = World.Generate(rules, seed);
            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));
            Assert.That(World.Generate(rules, seed + 1000).Hash(), Is.Not.EqualTo(a.Hash()));
            Assert.That(a.Worms.Count, Is.EqualTo(rules.TeamSize * 2));
            foreach (var w in a.Worms)
            {
                Assert.That(w.Py, Is.GreaterThan(rules.WaterLevel + rules.WormRadius));
                Assert.That(a.Terrain.CircleOverlaps(w.Px, w.Py, rules.WormRadius), Is.False);
                Assert.That(w.Grounded, Is.True);
                Assert.That(w.Team == 0 ? w.Px < Terrain.Width / 2 : w.Px > Terrain.Width / 2, Is.True, "チームは左右に分かれる");
            }

            Lab.Run(a, 5);
            foreach (var w in a.Worms) { Assert.That(w.Gone, Is.False, "置いた直後に落ちて退場しない"); }
        }
    }
}
