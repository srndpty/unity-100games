using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>人物の移動・弾 4 種・爆発・退場（世界はターンを知らない）。</summary>
    public sealed class WorldTests
    {
        [Test]
        public void 歩く速さの分だけ横へ進み向きが変わる()
        {
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 300);
            var worm = world.Worms[0];
            var x = worm.Px;
            for (var t = 0; t < 64; t++)
            {
                world.Walk(0, 1);
                world.Step();
            }

            Assert.That(worm.Px - x, Is.EqualTo(64 * rules.WalkSpeed / 256));
            Assert.That(worm.Facing, Is.EqualTo(1));
            world.Walk(0, -1);
            world.Step();
            Assert.That(worm.Facing, Is.EqualTo(-1));
        }

        // 1 ピクセル進むごとに 3 ピクセルまで登る。人物は円なので、低い段は角を少しずつ登って越え、高い段は止まる
        [TestCase(3, true)]
        [TestCase(5, true)]
        [TestCase(12, false)]
        public void 低い段は登り高い段では止まる(int height, bool climbs)
        {
            var rules = Lab.Rules();
            var sketch = Lab.Flat().Fill(320, 101, Terrain.Width - 1, 100 + height);
            var world = World.FromSketch(rules, sketch, new[] { (0, 300, World.PlaceAbove(rules, sketch, 300)) });
            var worm = world.Worms[0];
            for (var t = 0; t < 300; t++)
            {
                world.Walk(0, 1);
                world.Step();
            }

            if (climbs)
            {
                Assert.That(worm.Px, Is.GreaterThan(340), "段の上を歩き続ける");
                Assert.That(worm.Py, Is.EqualTo(107 + height));
            }
            else
            {
                Assert.That(worm.Px, Is.LessThan(320), "段の手前で止まる");
                Assert.That(worm.Py, Is.EqualTo(107));
            }
        }

        [Test]
        public void 落ちて着地し安全な高さならダメージは無く高いと受ける()
        {
            var rules = Lab.Rules();
            var low = World.FromSketch(rules, Lab.Flat(), new[] { (0, 500, 300) });
            Lab.Settle(low);
            Assert.That(low.Worms[0].Py, Is.EqualTo(107));
            Assert.That(low.Worms[0].Hp, Is.EqualTo(rules.MaxHp), "低い所からはダメージなし");

            var high = World.FromSketch(rules, Lab.Flat(), new[] { (0, 500, 530) });
            var landed = new List<WorldEvent>();
            while (!high.IsQuiet)
            {
                high.Step();
                landed.AddRange(Lab.Of(high, WorldEventKind.Landed));
                high.ClearEvents();
            }

            Assert.That(landed.Count, Is.EqualTo(1));
            Assert.That(landed[0].Amount, Is.GreaterThan(0));
            Assert.That(high.Worms[0].Hp, Is.EqualTo(rules.MaxHp - landed[0].Amount));
        }

        [Test]
        public void 最大の速さの弾も厚さ1ピクセルの壁をすり抜けない()
        {
            var rules = Lab.Rules();
            var sketch = Lab.Flat().Fill(400, 101, 400, 400);
            var world = World.FromSketch(rules, sketch, new[] { (0, 300, World.PlaceAbove(rules, sketch, 300)) });
            world.Fire(0, Weapon.Bazooka, 0, 100);
            var exploded = new List<WorldEvent>();
            for (var t = 0; t < 120 && exploded.Count == 0; t++)
            {
                world.Step();
                exploded.AddRange(Lab.Of(world, WorldEventKind.Exploded));
            }

            Assert.That(exploded.Count, Is.EqualTo(1));
            Assert.That(exploded[0].X, Is.InRange(390, 399), "壁の手前で破裂");
        }

        private static int BazookaLanding(int wind)
        {
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 200);
            world.SetWind(wind);
            world.Fire(0, Weapon.Bazooka, 45, 50);
            for (var t = 0; t < 600; t++)
            {
                world.Step();
                foreach (var e in world.Events)
                {
                    if (e.Kind == WorldEventKind.Exploded) { return e.X; }
                }
            }

            throw new InvalidOperationException("破裂しない");
        }

        [Test]
        public void バズーカは風で流れる()
        {
            var calm = BazookaLanding(0);
            Assert.That(BazookaLanding(10), Is.GreaterThan(calm));
            Assert.That(BazookaLanding(-10), Is.LessThan(calm));
        }

        [Test]
        public void 手榴弾は跳ねて導火線ちょうどで破裂し風を受けない()
        {
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 200);
            world.SetWind(10);
            world.Fire(0, Weapon.Grenade, 30, 50);
            var bounced = 0;
            for (var t = 1; t < rules.GrenadeFuseTicks; t++)
            {
                world.Step();
                bounced += Lab.Of(world, WorldEventKind.Bounced).Count;
                Assert.That(Lab.Of(world, WorldEventKind.Exploded), Is.Empty, $"{t} Tick");
                world.ClearEvents();
            }

            world.Step();
            var exploded = Lab.Of(world, WorldEventKind.Exploded);
            Assert.That(exploded.Count, Is.EqualTo(1), "導火線の Tick で破裂");
            Assert.That(exploded[0].Weapon, Is.EqualTo(Weapon.Grenade));
            Assert.That(bounced, Is.GreaterThan(0));

            var calm = Lab.FlatWorld(rules, 200);
            calm.Fire(0, Weapon.Grenade, 30, 50);
            Lab.Run(calm, rules.GrenadeFuseTicks);
            Assert.That(Lab.Of(calm, WorldEventKind.Exploded)[0].X, Is.EqualTo(exploded[0].X), "風に依らない");
        }

        [Test]
        public void ダイナマイトは足元に止まって導火線ちょうどで破裂する()
        {
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 300, 900);
            world.Fire(0, Weapon.Dynamite, 0, 1);
            Lab.Run(world, 30);
            var p = world.Projectiles[0];
            Assert.That(p.Resting, Is.True);
            var at = (p.X, p.Y);
            Lab.Run(world, rules.DynamiteFuseTicks - 31);
            Assert.That((p.X, p.Y), Is.EqualTo(at), "跳ねずに止まったまま");
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
            world.ClearEvents();
            world.Step();
            Assert.That(world.Projectiles, Is.Empty);
            Assert.That(Lab.Of(world, WorldEventKind.Exploded)[0].Radius, Is.EqualTo(rules.DynamiteRadius));
            Assert.That(world.Worms[0].Hp, Is.LessThan(rules.MaxHp), "置いたまま逃げなければ巻き込まれる");
        }

        [Test]
        public void ショットガンは光線の最初の人物で破裂する()
        {
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 300, 400);
            world.Fire(0, Weapon.Shotgun, 0, 1);
            var damaged = Lab.Of(world, WorldEventKind.Damaged);
            Assert.That(damaged.Count, Is.EqualTo(1));
            Assert.That(damaged[0].Worm, Is.EqualTo(1));
            Assert.That(damaged[0].Amount, Is.EqualTo(rules.ShotgunDamage), "円の縁で破裂するので最大");
            Assert.That(world.Worms[1].Hp, Is.EqualTo(rules.MaxHp - rules.ShotgunDamage));
            Assert.That(world.Worms[0].Hp, Is.EqualTo(rules.MaxHp), "撃った人物は巻き込まれない");

            var miss = Lab.FlatWorld(rules, 300, 400);
            miss.Fire(0, Weapon.Shotgun, 80, 1);
            Assert.That(Lab.Of(miss, WorldEventKind.Missed).Count, Is.EqualTo(1), "空へ撃てば外れる");
        }

        [TestCase(0, 50)]
        [TestCase(26, 25)]
        [TestCase(45, 1)]
        [TestCase(46, 0)]
        public void 爆発のダメージは距離で減る(int distance, int expected)
        {
            // 人物の中心から distance。円の縁までは distance − 6、半径 40、最大 50
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 500);
            world.Explode(500 + distance, 107, Weapon.Bazooka);
            Assert.That(world.Worms[0].Hp, Is.EqualTo(rules.MaxHp - expected));
        }

        [Test]
        public void 爆風は中心から外へ吹き飛ばす()
        {
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 500);
            world.Explode(480, 107, Weapon.Bazooka);
            Assert.That(world.Worms[0].Vx, Is.GreaterThan(0));
            Assert.That(world.Worms[0].Vy, Is.GreaterThan(0));
            Assert.That(world.Worms[0].Grounded, Is.False);
        }

        [Test]
        public void 水に落ちた人物は1回だけ退場し以後は物理から外れる()
        {
            var rules = Lab.Rules();
            var sketch = new TerrainSketch().Fill(0, 0, 400, 200);
            var world = World.FromSketch(rules, sketch, new[] { (0, 390, World.PlaceAbove(rules, sketch, 390)), (1, 100, World.PlaceAbove(rules, sketch, 100)) });
            var exits = 0;
            for (var t = 0; t < 600; t++)
            {
                world.Walk(0, 1);
                world.Step();
                exits += Lab.Of(world, WorldEventKind.Exited).Count;
                world.ClearEvents();
            }

            var worm = world.Worms[0];
            Assert.That(exits, Is.EqualTo(1), "沈む間の後の Tick で再び数えない");
            Assert.That(worm.Gone, Is.True);
            Assert.That(worm.ExitReason, Is.EqualTo(ExitReason.Drowned));
            var at = (worm.X, worm.Y);
            world.Explode(worm.Px, worm.Py + 10, Weapon.Dynamite);
            Assert.That(Lab.Of(world, WorldEventKind.Damaged).Exists(e => e.Worm == 0), Is.False, "退場した人物は巻き込まれない");
            Lab.Run(world, 10);
            Assert.That((worm.X, worm.Y), Is.EqualTo(at), "動かない");
        }

        [Test]
        public void 盤の左右の外へ出たら1回だけ退場する()
        {
            var rules = Lab.Rules();
            var world = World.FromSketch(rules, Lab.Flat(), new[] { (0, -20, 300), (1, 500, 107) });
            world.Step();
            Assert.That(Lab.Of(world, WorldEventKind.Exited).Count, Is.EqualTo(1));
            Assert.That(world.Worms[0].ExitReason, Is.EqualTo(ExitReason.OutOfBounds));
            world.ClearEvents();
            Lab.Run(world, 20);
            Assert.That(Lab.Of(world, WorldEventKind.Exited), Is.Empty);
        }

        [Test]
        public void 落ち着き待ちの上限で弾を消し全員を止める()
        {
            var rules = Lab.Rules();
            var world = Lab.FlatWorld(rules, 300);
            world.Fire(0, Weapon.Dynamite, 0, 1);
            world.Explode(330, 107, Weapon.Shotgun);
            Assert.That(world.IsQuiet, Is.False);
            world.ForceSettle();
            Assert.That(world.IsQuiet, Is.True);
            Assert.That(world.Projectiles, Is.Empty);
        }

        private static uint Play(int seed, int ticks, World? start = null)
        {
            var rules = Lab.Rules();
            var world = start ?? World.Generate(rules, seed);
            var random = new SeededRandom(seed * 7);
            var weapons = new[] { Weapon.Bazooka, Weapon.Grenade, Weapon.Shotgun, Weapon.Dynamite };
            for (var t = 0; t < ticks; t++)
            {
                var id = random.Next(world.Worms.Count);
                switch (random.Next(30))
                {
                    case 0:
                        world.Fire(id, weapons[random.Next(4)], random.Range(rules.AimMin, rules.AimMax), random.Range(1, 100));
                        break;
                    case 1:
                        world.Jump(id);
                        break;
                    case 2:
                        world.SetWind(random.Range(-10, 10));
                        break;
                    default:
                        if (random.Next(2) == 0) { world.Walk(id, random.Next(2) == 0 ? -1 : 1); }
                        break;
                }

                world.Step();
                world.ClearEvents();
            }

            return world.Hash();
        }

        [Test]
        public void 同じシードと命令なら同じ状態になり複製は以後を共有しない()
        {
            Assert.That(Play(5, 2000), Is.EqualTo(Play(5, 2000)));
            var world = World.Generate(Lab.Rules(), 9);
            Play(9, 300, world);
            var copy = world.Clone();
            Assert.That(copy.Hash(), Is.EqualTo(world.Hash()));
            Assert.That(Play(11, 500, world), Is.EqualTo(Play(11, 500, copy)));
            world.Explode(100, 100, Weapon.Dynamite);
            Assert.That(copy.Hash(), Is.Not.EqualTo(world.Hash()), "複製の地形は別");
        }

        [Test]
        public void 乱数の命令の長い通しでも人物は地形に埋まらず体力は範囲内([Range(1, 12)] int seed)
        {
            var rules = Lab.Rules();
            var world = World.Generate(rules, seed);
            var random = new SeededRandom(seed);
            var weapons = new[] { Weapon.Bazooka, Weapon.Grenade, Weapon.Shotgun, Weapon.Dynamite };
            for (var t = 0; t < 3000; t++)
            {
                var id = random.Next(world.Worms.Count);
                if (random.Next(25) == 0) { world.Fire(id, weapons[random.Next(4)], random.Range(rules.AimMin, rules.AimMax), random.Range(1, 100)); }
                else if (random.Next(40) == 0) { world.Jump(id); }
                else { world.Walk(id, random.Next(2) == 0 ? -1 : 1); }
                world.Step();
                world.ClearEvents();
                foreach (var w in world.Worms)
                {
                    Assert.That(w.Hp, Is.InRange(0, rules.MaxHp));
                    if (!w.Gone) { Assert.That(world.Terrain.CircleOverlaps(w.Px, w.Py, rules.WormRadius), Is.False, $"Tick {t} 人物 {w.Id} が埋まった"); }
                }
            }
        }

        [Test]
        public void 乱数の命令の通しの最終ハッシュは固定値()
        {
            // 整数だけで書いているので .NET と Mono（Unity）で一致する
            Assert.That(Play(2026, 3000), Is.EqualTo(0x38D2F7A0u));
        }
    }
}
