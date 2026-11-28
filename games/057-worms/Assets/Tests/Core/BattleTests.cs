using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>ターン管理：段階・受付と拒否（題材固有：ターン外の操作を拒否）・精算（題材固有：落下死を 2 度数えない）・決着。</summary>
    public sealed class BattleTests
    {
        private static readonly int[] _order = { 0, 1, 2, 3, 0, 1 };

        /// <summary>平らな地面に、チーム 0（番号 0・2）とチーム 1（番号 1・3）を 2 人ずつ。</summary>
        private static Battle Duel(BattleConfig? config = null)
        {
            var rules = Lab.Rules(config);
            return Battle.FromWorld(Lab.FlatWorld(rules, 200, 760, 300, 660), 1);
        }

        private static void RunUntil(Battle b, System.Func<bool> done, int limit = 20000)
        {
            for (var i = 0; i < limit && !done(); i++) { b.Step(); }
            Assert.That(done(), Is.True, "条件に届かない");
        }

        private static List<BattleEvent> Collect(Battle b, int ticks, BattleEventKind kind)
        {
            var list = new List<BattleEvent>();
            for (var i = 0; i < ticks; i++)
            {
                b.Step();
                foreach (var e in b.Events)
                {
                    if (e.Kind == kind) { list.Add(e); }
                }
            }

            return list;
        }

        [Test]
        public void ターンはチームを交代し各チームの人物を順に回る()
        {
            var b = Duel();
            var order = new List<int> { b.ActiveWorm };
            for (var i = 0; i < 5; i++)
            {
                Assert.That(b.Skip(b.ActiveWorm), Is.EqualTo(Rejection.None));
                var turn = b.Turn;
                RunUntil(b, () => b.Turn > turn);
                order.Add(b.ActiveWorm);
            }

            Assert.That(order, Is.EqualTo(_order));
        }

        [Test]
        public void 今の人物以外と相手のチームの命令は拒否し状態を変えない()
        {
            var b = Duel();
            var hash = b.Hash();
            for (var worm = 1; worm <= 3; worm++)
            {
                Assert.That(b.Walk(worm, 1), Is.EqualTo(Rejection.NotYourTurn));
                Assert.That(b.Jump(worm), Is.EqualTo(Rejection.NotYourTurn));
                Assert.That(b.SetAim(worm, 10), Is.EqualTo(Rejection.NotYourTurn));
                Assert.That(b.Select(worm, Weapon.Grenade), Is.EqualTo(Rejection.NotYourTurn));
                Assert.That(b.Fire(worm, 50), Is.EqualTo(Rejection.NotYourTurn));
                Assert.That(b.Skip(worm), Is.EqualTo(Rejection.NotYourTurn));
            }

            Assert.That(b.Hash(), Is.EqualTo(hash), "拒否は何も変えない");
            Assert.That(b.SetAim(0, b.Rules.AimMax + 1), Is.EqualTo(Rejection.InvalidValue));
            Assert.That(b.Fire(0, 0), Is.EqualTo(Rejection.InvalidValue));
            Assert.That(b.Fire(0, 101), Is.EqualTo(Rejection.InvalidValue));
            Assert.That(b.Walk(0, 2), Is.EqualTo(Rejection.InvalidValue));
            Assert.That(b.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void 撃った後の退避では歩けるが撃てず狙いも武器も変えられない()
        {
            var b = Duel();
            Assert.That(b.SetAim(0, 60), Is.EqualTo(Rejection.None));
            Assert.That(b.Fire(0, 30), Is.EqualTo(Rejection.None));
            Assert.That(b.Phase, Is.EqualTo(TurnPhase.Retreat));
            var hash = b.Hash();
            Assert.That(b.Fire(0, 30), Is.EqualTo(Rejection.WrongPhase), "2 発目");
            Assert.That(b.SetAim(0, 10), Is.EqualTo(Rejection.WrongPhase));
            Assert.That(b.Select(0, Weapon.Grenade), Is.EqualTo(Rejection.WrongPhase));
            Assert.That(b.Skip(0), Is.EqualTo(Rejection.WrongPhase));
            Assert.That(b.Hash(), Is.EqualTo(hash));
            Assert.That(b.Walk(0, -1), Is.EqualTo(Rejection.None), "退避中は歩ける");
            Assert.That(b.Jump(0), Is.EqualTo(Rejection.None));
        }

        [Test]
        public void 落ち着き待ちと決着の後は全ての命令を拒否する()
        {
            var b = Duel();
            b.Skip(0);
            Assert.That(b.Phase, Is.EqualTo(TurnPhase.Settling));
            var hash = b.Hash();
            Assert.That(b.Walk(0, 1), Is.EqualTo(Rejection.WrongPhase));
            Assert.That(b.Jump(0), Is.EqualTo(Rejection.WrongPhase));
            Assert.That(b.Fire(0, 50), Is.EqualTo(Rejection.WrongPhase));
            Assert.That(b.Face(0, -1), Is.EqualTo(Rejection.WrongPhase));
            Assert.That(b.Hash(), Is.EqualTo(hash));

            var over = Battle.FromWorld(Lab.FlatWorld(Lab.Rules(), 200, 760), 1);
            over.World.Explode(760, 107, Weapon.Dynamite);
            over.World.Explode(760, 107, Weapon.Dynamite);
            over.Skip(0);
            RunUntil(over, () => over.IsOver);
            Assert.That(over.Winner, Is.EqualTo(0));
            var overHash = over.Hash();
            Assert.That(over.Walk(over.ActiveWorm, 1), Is.EqualTo(Rejection.GameOver));
            Assert.That(over.Fire(over.ActiveWorm, 50), Is.EqualTo(Rejection.GameOver));
            over.Step();
            Assert.That(over.Hash(), Is.EqualTo(overHash), "決着の後は進まない");
            foreach (var e in over.Events) { Assert.That(e.Kind, Is.EqualTo(BattleEventKind.Rejected), "直前の拒否のほかに出来事は無い"); }
            over.Step();
            Assert.That(over.Events, Is.Empty);
        }

        [Test]
        public void ショットガンは2発まで撃て3発目と撃った後の持ち替えは拒否する()
        {
            var b = Duel();
            Assert.That(b.Select(0, Weapon.Shotgun), Is.EqualTo(Rejection.None));
            Assert.That(b.ShotsLeft, Is.EqualTo(2));
            Assert.That(b.SetAim(0, 80), Is.EqualTo(Rejection.None));
            Assert.That(b.Fire(0, 1), Is.EqualTo(Rejection.None));
            Assert.That(b.Phase, Is.EqualTo(TurnPhase.Aiming), "2 発目のために構えのまま");
            Assert.That(b.Select(0, Weapon.Bazooka), Is.EqualTo(Rejection.WeaponLocked));
            Assert.That(b.SetAim(0, 70), Is.EqualTo(Rejection.None), "2 発目の狙いは変えられる");
            Assert.That(b.Fire(0, 1), Is.EqualTo(Rejection.None));
            Assert.That(b.Phase, Is.EqualTo(TurnPhase.Retreat));
            Assert.That(b.Fire(0, 1), Is.EqualTo(Rejection.WrongPhase), "3 発目");
        }

        [Test]
        public void 構えの時間切れで次のターンへ進む()
        {
            var config = new BattleConfig { TurnTicks = 60 };
            var b = Duel(config);
            for (var i = 0; i < 59; i++) { b.Step(); }
            Assert.That(b.Phase, Is.EqualTo(TurnPhase.Aiming));
            b.Step();
            Assert.That(b.Phase, Is.EqualTo(TurnPhase.Settling));
            RunUntil(b, () => b.Turn == 2);
            Assert.That(b.ActiveTeam, Is.EqualTo(1));
        }

        [Test]
        public void 今の人物がダメージを受けたら構えを打ち切る()
        {
            var b = Duel();
            b.World.Explode(208, 107, Weapon.Shotgun); // 円の縁まで 2、半径 12
            b.Step();
            Assert.That(b.Phase, Is.EqualTo(TurnPhase.Settling));
        }

        [Test]
        public void 落ち着き待ちは上限で打ち切って全員を止める()
        {
            var config = new BattleConfig { SettleCapTicks = 60, RetreatTicks = 0 };
            var b = Duel(config);
            b.Select(0, Weapon.Dynamite);
            b.Fire(0, 1);
            var forced = Collect(b, 80, BattleEventKind.ForcedSettle);
            Assert.That(forced.Count, Is.EqualTo(1));
            Assert.That(b.Turn, Is.EqualTo(2), "導火線を待たずに次のターン");
            Assert.That(b.World.Projectiles, Is.Empty);
        }

        [Test]
        public void 水に落ちた人物は精算で1回だけ取り除き人数を1減らす()
        {
            // チーム 0 の番号 0 が島の端から歩いて水に落ちる
            var rules = Lab.Rules();
            var sketch = new TerrainSketch().Fill(0, 0, 400, 200).Fill(560, 0, Terrain.Width - 1, 200);
            var world = World.FromSketch(rules, sketch, new[]
            {
                (0, 390, World.PlaceAbove(rules, sketch, 390)),
                (1, 800, World.PlaceAbove(rules, sketch, 800)),
                (0, 100, World.PlaceAbove(rules, sketch, 100)),
                (1, 900, World.PlaceAbove(rules, sketch, 900)),
            });
            var b = Battle.FromWorld(world, 1);
            var eliminated = new List<BattleEvent>();
            for (var t = 0; t < 20000 && b.Turn < 8; t++)
            {
                if (b.ActiveWorm == 0 && b.Phase == TurnPhase.Aiming) { b.Walk(0, 1); }
                else if (b.Phase == TurnPhase.Aiming) { b.Skip(b.ActiveWorm); }
                b.Step();
                foreach (var e in b.Events)
                {
                    if (e.Kind == BattleEventKind.Eliminated) { eliminated.Add(e); }
                }
            }

            Assert.That(eliminated.Count, Is.EqualTo(1), "沈む間・次のターン以後も数えない");
            Assert.That(eliminated[0].Worm, Is.EqualTo(0));
            Assert.That(eliminated[0].Elimination, Is.EqualTo(Elimination.Drowned));
            Assert.That(b.Remaining(0), Is.EqualTo(1));
            Assert.That(b.IsOver, Is.False);
            Assert.That(b.IsEliminated(0), Is.True);
        }

        [Test]
        public void 体力0で水に落ちても2つの爆発を受けても取り除くのは1回()
        {
            var b = Duel();
            var target = b.World.Worms[3];

            // 2 回の爆発で体力 0 にし、さらに吹き飛んで落ちる
            b.World.Explode(target.Px, target.Py, Weapon.Dynamite);
            b.World.Explode(target.Px, target.Py, Weapon.Dynamite);
            Assert.That(target.Hp, Is.Zero);
            b.Skip(0);
            var eliminated = Collect(b, 2000, BattleEventKind.Eliminated);
            Assert.That(eliminated.FindAll(e => e.Worm == 3).Count, Is.EqualTo(1));
            Assert.That(b.Remaining(1), Is.EqualTo(1));
            Assert.That(target.Gone, Is.True, "取り除いた人物は物理から外す");
        }

        [Test]
        public void 片方のチームが全滅したら決着し同時なら引き分け()
        {
            var b = Duel();
            foreach (var id in new[] { 1, 3 })
            {
                var w = b.World.Worms[id];
                b.World.Explode(w.Px, w.Py, Weapon.Dynamite);
                b.World.Explode(w.Px, w.Py, Weapon.Dynamite);
            }

            b.Skip(0);
            RunUntil(b, () => b.IsOver);
            Assert.That(b.Winner, Is.EqualTo(0));

            var draw = Battle.FromWorld(Lab.FlatWorld(Lab.Rules(), 300, 340), 1);
            draw.World.Explode(320, 107, Weapon.Dynamite);
            draw.World.Explode(320, 107, Weapon.Dynamite);
            draw.Skip(0);
            RunUntil(draw, () => draw.IsOver);
            Assert.That(draw.Winner, Is.EqualTo(-1));
        }

        [Test]
        public void 上限のターンでは残りの体力の合計で決める()
        {
            var config = new BattleConfig { MaxTurns = 2 };
            var b = Duel(config);
            b.World.Explode(760, 110, Weapon.Shotgun);
            b.Skip(0);
            RunUntil(b, () => b.Turn == 2);
            b.Skip(b.ActiveWorm);
            RunUntil(b, () => b.IsOver);
            Assert.That(b.Turn, Is.EqualTo(2));
            Assert.That(b.TotalHp(0), Is.GreaterThan(b.TotalHp(1)));
            Assert.That(b.Winner, Is.EqualTo(0));
        }

        [Test]
        public void 風はターンごとにシードで決まり複製は以後を共有しない()
        {
            var a = Battle.Create(new BattleConfig(), 7);
            var c = Battle.Create(new BattleConfig(), 7);
            Assert.That(a.Hash(), Is.EqualTo(c.Hash()));
            var winds = new HashSet<int>();
            for (var i = 0; i < 8; i++)
            {
                winds.Add(a.Wind);
                Assert.That(a.Wind, Is.InRange(-a.Rules.MaxWind, a.Rules.MaxWind));
                a.Skip(a.ActiveWorm);
                var turn = a.Turn;
                RunUntil(a, () => a.Turn > turn);
            }

            Assert.That(winds.Count, Is.GreaterThan(2));
            var copy = a.Clone();
            Assert.That(copy.Hash(), Is.EqualTo(a.Hash()));
            a.Fire(a.ActiveWorm, 50);
            Assert.That(copy.Phase, Is.EqualTo(TurnPhase.Aiming));
            Assert.That(copy.World.Projectiles, Is.Empty);
        }
    }
}
