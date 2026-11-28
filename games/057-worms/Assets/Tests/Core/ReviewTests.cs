using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// レビューで見つかった境界：ショットガンの選び直し・退場の後の順番・狙いの初期値・落ち着き待ちの打ち切りの接地・落下ダメージ・状態ハッシュ・片方のチームが空の世界。
    /// </summary>
    public sealed class ReviewTests
    {
        private static readonly int[] _afterFirstOut = { 2, 4, 2 };

        private static void NextTurn(Battle b)
        {
            var turn = b.Turn;
            if (b.Phase == TurnPhase.Aiming) { Assert.That(b.Skip(b.ActiveWorm), Is.EqualTo(Rejection.None)); }
            for (var i = 0; i < 20000 && b.Turn == turn && !b.IsOver; i++) { b.Step(); }
            Assert.That(b.Turn, Is.GreaterThan(turn), "次のターンへ進む");
        }

        /// <summary>2 回のダイナマイトで体力 0 にする（精算で取り除かれる）。</summary>
        private static void Kill(Battle b, int id)
        {
            var w = b.World.Worms[id];
            b.World.Explode(w.Px, w.Py, Weapon.Dynamite);
            b.World.Explode(w.Px, w.Py, Weapon.Dynamite);
            Assert.That(w.Hp, Is.Zero);
        }

        /// <summary>平らな地面に 6 人：チーム 0 が番号 0・2・4、チーム 1 が番号 1・3・5（互いに 150 ピクセル以上離す）。</summary>
        private static Battle Six() => Battle.FromWorld(Lab.FlatWorld(Lab.Rules(), 100, 860, 250, 700, 400, 550), 1);

        [Test]
        public void ショットガンを選び直しても撃てる回数は戻らない()
        {
            var b = Battle.FromWorld(Lab.FlatWorld(Lab.Rules(), 200, 760, 300, 660), 1);
            Assert.That(b.Select(0, Weapon.Shotgun), Is.EqualTo(Rejection.None));
            Assert.That(b.SetAim(0, 80), Is.EqualTo(Rejection.None));
            Assert.That(b.Fire(0, 1), Is.EqualTo(Rejection.None));
            Assert.That(b.ShotsLeft, Is.EqualTo(1));
            var hash = b.Hash();
            Assert.That(b.Select(0, Weapon.Shotgun), Is.EqualTo(Rejection.None), "同じ武器を選び直すのは何も起きない成功");
            Assert.That(b.ShotsLeft, Is.EqualTo(1), "撃てる回数は戻らない");
            Assert.That(b.Hash(), Is.EqualTo(hash));
            Assert.That(b.Fire(0, 1), Is.EqualTo(Rejection.None));
            Assert.That(b.Phase, Is.EqualTo(TurnPhase.Retreat));
            Assert.That(b.Select(0, Weapon.Shotgun), Is.EqualTo(Rejection.WrongPhase));
            Assert.That(b.Fire(0, 1), Is.EqualTo(Rejection.WrongPhase), "3 発目は撃てない");
            Assert.That(b.ShotsFired, Is.EqualTo(2));
        }

        [Test]
        public void 今の人物が退場したらチームの次の人物から回る()
        {
            var b = Six();
            Assert.That(b.ActiveWorm, Is.EqualTo(0));
            Kill(b, 0);
            var team0 = new List<int>();
            for (var i = 0; i < 6; i++)
            {
                NextTurn(b);
                if (b.ActiveTeam == 0) { team0.Add(b.ActiveWorm); }
            }

            Assert.That(team0, Is.EqualTo(_afterFirstOut), "退場した 0 の次の 2 を飛ばさない");
        }

        [Test]
        public void 後ろの人物が退場しても前回の次の人物になる()
        {
            var b = Six();
            Kill(b, 2); // 0 の番に、次の 2 が退場
            NextTurn(b);
            Assert.That(b.ActiveWorm, Is.EqualTo(1));
            NextTurn(b);
            Assert.That(b.ActiveWorm, Is.EqualTo(4), "0 の次の残っている人物");
            NextTurn(b);
            NextTurn(b);
            Assert.That(b.ActiveWorm, Is.EqualTo(0), "一巡して先頭へ");
        }

        [Test]
        public void 複数人が同時に退場しても前回の次の残っている人物になる()
        {
            var b = Six();
            NextTurn(b);
            NextTurn(b);
            Assert.That(b.ActiveWorm, Is.EqualTo(2));
            Kill(b, 2);
            Kill(b, 4);
            NextTurn(b);
            Assert.That(b.ActiveWorm, Is.EqualTo(3));
            NextTurn(b);
            Assert.That(b.ActiveWorm, Is.EqualTo(0), "2 の次の 4 も退場したので 0");
            Assert.That(b.Remaining(0), Is.EqualTo(1));
        }

        [Test]
        public void 狙いの初期値は規則の範囲に収める()
        {
            var narrow = Battle.FromWorld(Lab.FlatWorld(Lab.Rules(new BattleConfig { AimMax = 10 }), 300, 600), 1);
            Assert.That(narrow.Aim, Is.EqualTo(10));
            Assert.That(narrow.SetAim(0, 9), Is.EqualTo(Rejection.None), "範囲の中で 1 度ずつ動かせる");
            var wide = Battle.FromWorld(Lab.FlatWorld(Lab.Rules(), 300, 600), 1);
            Assert.That(wide.Aim, Is.EqualTo(Battle.DefaultAim));
        }

        [Test]
        public void 落ち着き待ちの打ち切りでは宙の人物を接地にせず次のTickから落ちる()
        {
            var world = Lab.FlatWorld(Lab.Rules(), 300, 600);
            var w = world.Worms[0];
            Assert.That(world.Jump(0), Is.True);
            Lab.Run(world, 3);
            Assert.That(w.Grounded, Is.False);
            var y = w.Y;
            world.ForceSettle();
            Assert.That(w.Vy, Is.Zero);
            Assert.That(w.Grounded, Is.False, "宙のまま");
            Assert.That(world.Jump(0), Is.False, "宙では跳べない");
            Assert.That(world.IsQuiet, Is.False);
            Lab.Settle(world);
            Assert.That(w.Grounded, Is.True);
            Assert.That(w.Y, Is.LessThan(y), "落ちて着地する");
            Assert.That(world.Worms[1].Grounded, Is.True, "地面の上の人物は接地のまま");
        }

        [Test]
        public void 落下ダメージは安全な速さを超えた分に比例して切り捨てる()
        {
            var rules = Lab.Rules();
            var safe = rules.FallSafeSpeed;
            Assert.That(World.FallDamage(rules, safe - 1), Is.Zero);
            Assert.That(World.FallDamage(rules, safe), Is.Zero, "安全な速さちょうどは 0");
            Assert.That(World.FallDamage(rules, safe + 63), Is.Zero);
            Assert.That(World.FallDamage(rules, safe + 64), Is.EqualTo(1), "最初の 1 ダメージ（4 × 64 ÷ 256）");
            Assert.That(World.FallDamage(rules, safe + 256), Is.EqualTo(rules.FallDamagePerStep));
            Assert.That(World.FallDamage(rules, safe + 400), Is.EqualTo(6));
        }

        [Test]
        public void 歩いている向きとチームも状態のハッシュに入る()
        {
            var a = Lab.FlatWorld(Lab.Rules(), 300, 600);
            var b = a.Clone();
            Assert.That(b.Hash(), Is.EqualTo(a.Hash()));
            b.Walk(0, 1);
            Assert.That(b.Hash(), Is.Not.EqualTo(a.Hash()), "次の Step で歩くかどうか");

            var rules = Lab.Rules();
            var sketch = Lab.Flat();
            var y = World.PlaceAbove(rules, sketch, 300);
            var t0 = World.FromSketch(rules, sketch, new[] { (0, 300, y), (1, 600, y) });
            var t1 = World.FromSketch(rules, sketch, new[] { (1, 300, y), (0, 600, y) });
            Assert.That(t1.Hash(), Is.Not.EqualTo(t0.Hash()), "同じ位置でもチームが違う");
        }

        [TestCase(Weapon.Bazooka)]
        [TestCase(Weapon.Grenade)]
        public void 薄い壁に接して撃っても弾は壁の向こうへ抜けない(Weapon weapon)
        {
            // 人物の中心 x 100（縁は 106）、厚さ 1 の壁 x 107。発射位置（中心から 10）は壁の向こう
            var rules = Lab.Rules();
            var sketch = Lab.Flat().Fill(107, 101, 107, 300);
            var y = World.PlaceAbove(rules, sketch, 100);
            var world = World.FromSketch(rules, sketch, new[] { (0, 100, y), (1, 600, World.PlaceAbove(rules, sketch, 600)) });
            Assert.That(world.Terrain.CircleOverlaps(100, y, rules.WormRadius), Is.False, "人物は壁に埋まっていない");
            world.Face(0, 1);
            world.Fire(0, weapon, 0, 50);
            Lab.Run(world, 200);
            foreach (var p in world.Projectiles) { Assert.That(p.Px, Is.LessThan(107), "弾が壁の向こうにない"); }
            foreach (var e in Lab.Of(world, WorldEventKind.Exploded)) { Assert.That(e.X, Is.LessThanOrEqualTo(107), "壁の手前で破裂する"); }
            if (weapon == Weapon.Bazooka)
            {
                Assert.That(Lab.Of(world, WorldEventKind.Exploded).Count, Is.EqualTo(1), "最初に触れた点で破裂");
            }
        }

        [Test]
        public void 片方のチームに人物がいない世界からは始めない()
        {
            var rules = Lab.Rules();
            var sketch = Lab.Flat();
            var y = World.PlaceAbove(rules, sketch, 300);
            var solo = World.FromSketch(rules, sketch, new[] { (0, 300, y), (0, 600, y) });
            Assert.Throws<ArgumentException>(() => Battle.FromWorld(solo, 1));
        }
    }
}
