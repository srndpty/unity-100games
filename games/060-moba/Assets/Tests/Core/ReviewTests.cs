using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>コードレビュー（PR）の指摘の回帰テスト：即時の方向スキルの最初の接触、弾の最後の Tick、盾の重ね方、ダメージの記録、倒れた後の弾、移動の完了。</summary>
    public sealed class ReviewTests
    {
        /// <summary>剣士の Q を「貫通しない・移動しない・ダメージだけ」に替えた規則（即時の方向スキルの接触の検証用）。</summary>
        private static GameRules SingleLine(bool pierce = false)
        {
            var c = Lab.Config();
            var q = c.Blade.Skills[0];
            q.Pierce = pierce;
            q.Effects = new[] { new Effect { Kind = EffectKind.Damage, Amount = 10 } };
            return GameRules.From(c);
        }

        private static List<int> HitTargets(IReadOnlyList<GameEvent> events)
        {
            var r = new List<int>();
            foreach (var e in events)
            {
                if (e.Kind == GameEventKind.SkillHit) { r.Add(e.Other); }
            }

            return r;
        }

        /// <summary>
        /// 中心の投影ではミニオン（半径 358）が手前でも、1 単位でも先に体に触れる英雄（半径 410、0.05 マス奥）に当たる（P2-1）。
        /// </summary>
        [Test]
        public void InstantLineHitsTheBodyItTouchesFirst()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.HeroAt[1] = Lab.C(38.05, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(38, 6)));
            var m = Lab.Make(setup, SingleLine());
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6))), Is.EqualTo(Rejection.None));
            Assert.That(HitTargets(m.Events), Is.EqualTo(new[] { Lab.Hero(m, Team.Red).Id }));
        }

        [Test]
        public void InstantLineTouchingOnlyAtTheEndIsStrictAndTiesGoToTheSmallerId([Values(-1, 0)] int extra)
        {
            // 線の終わり（4 マス先）の向こうで、体の縁がちょうど届く所（0）は当たらず、1 単位内側（-1）は当たる（弾と同じく、接するだけでは触れない）。
            var reach = 717 + 358;
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(40, 6) + new Vec2i(reach + extra, 0)));
            var m = Lab.Make(setup, SingleLine());
            m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6)));
            Assert.That(HitTargets(m.Events).Count, Is.EqualTo(extra < 0 ? 1 : 0));

            // 線の両側に対称に置いた 2 体は同時に触れるので、番号の小さい方。
            setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(38, 6.5)));
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(38, 5.5)));
            m = Lab.Make(setup, SingleLine());
            m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6)));
            Assert.That(HitTargets(m.Events), Is.EqualTo(new[] { m.Actors[m.Actors.Count - 2].Id }));

            // 貫通なら両方。
            m = Lab.Make(setup, SingleLine(pierce: true));
            m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6)));
            Assert.That(HitTargets(m.Events).Count, Is.EqualTo(2));
        }

        /// <summary>
        /// 射程が速さの整数倍でない弾（768 × 2 ＋ 192）は、最後の Tick を 0.25 Tick で飛び終える。
        /// 向かってくるミニオンとの間は、その時刻までに 224（1 Tick を弾が使うと 320）縮むので、隙間 1000 では当たらない（P2-2）。
        /// </summary>
        [Test]
        public void LastProjectileTickUsesOnlyTheTimeTheShotIsInFlight()
        {
            var c = Lab.Config();
            c.Mage.Skills[0].Range = (768 * 2) + 192;
            var setup = Lab.Empty(HeroKind.Mage, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.HeroAt[1] = Lab.C(60, 10);
            var x0 = 2792;
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(36, 6) + new Vec2i(x0, 0)));
            var m = Lab.Make(setup, GameRules.From(c));
            var minion = Lab.Minion(m, Team.Red);
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6))), Is.EqualTo(Rejection.None));
            var events = Lab.StepCollect(m, 3);
            Assert.That(minion.Position.X - Lab.C(36, 6).X, Is.EqualTo(x0 - (3 * 128)), "ミニオンはまっすぐ 3 Tick 進んだ");
            Assert.That(m.Projectiles, Is.Empty, "3 Tick で飛び終える");
            Assert.That(Lab.Count(events, GameEventKind.SkillHit), Is.EqualTo(0));

            // 隙間を 1 Tick の 224 以内（940 未満）にすれば最後の Tick に当たる。
            setup.Minions.Clear();
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(36, 6) + new Vec2i(x0 - 80, 0)));
            m = Lab.Make(setup, GameRules.From(c));
            m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6)));
            Assert.That(Lab.Count(Lab.StepCollect(m, 3), GameEventKind.SkillHit), Is.EqualTo(1));
        }

        [Test]
        public void WeakerShieldDoesNotShortenAStrongerOne()
        {
            var c = Lab.Config();
            c.Blade.Skills[2] = new SkillDef
            {
                Name = "小盾",
                Targeting = Targeting.Self,
                Cooldown = 1,
                Effects = new[] { new Effect { Kind = EffectKind.Shield, Amount = 50, Ticks = 20 } },
            };
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.HeroAt[1] = Lab.C(60, 6);
            var m = Lab.Make(setup, GameRules.From(c));
            var h = Lab.Hero(m, Team.Blue);
            m.Issue(Team.Blue, Command.Cast(1, h.Position));
            var until = h.ShieldUntil;
            m.Step();
            m.Issue(Team.Blue, Command.Cast(2, h.Position));
            Assert.That(h.ActiveShield(m.Tick), Is.EqualTo(100), "量は大きい方");
            Assert.That(h.ShieldUntil, Is.EqualTo(until), "期限は遅い方");
            Lab.Steps(m, 70);
            m.Issue(Team.Blue, Command.Cast(2, h.Position));
            Assert.That(h.ActiveShield(m.Tick), Is.EqualTo(50), "切れた後は新しい盾");
        }

        [Test]
        public void DamageEventRecordsOnlyTheHealthLost()
        {
            var c = Lab.Config();
            c.Melee.MaxHp = 100;
            var setup = Lab.Empty();
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(30.5, 7)));
            var m = Lab.Make(setup, GameRules.From(c));
            var minion = Lab.Minion(m, Team.Red);
            var events = Lab.StepCollect(m, 1);
            Assert.That(Lab.Count(events, GameEventKind.Damaged, e => e.Other == minion.Id && e.Amount == 100), Is.EqualTo(1), "塔の 120 のうち残りの 100");
        }

        /// <summary>撃った後に倒れた英雄の弾は当たり、ダメージは与えるが、塔とミニオンの「味方の英雄を攻撃した」の印は付けない（P3）。</summary>
        [Test]
        public void ShotFromAFallenHeroHitsButDoesNotMarkAggression()
        {
            var setup = Lab.Empty(HeroKind.Mage, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(39, 4);
            setup.HeroAt[1] = Lab.C(42, 4);
            setup.HeroHp[0] = 1;
            var m = Lab.Make(setup);
            var blue = Lab.Hero(m, Team.Blue);
            var red = Lab.Hero(m, Team.Red);
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, red.Position)), Is.EqualTo(Rejection.None));
            var events = Lab.StepCollect(m, 6);
            Assert.That(blue.Down, Is.True, "撃った後に倒れた");
            Assert.That(Lab.Count(events, GameEventKind.SkillHit, e => e.Other == red.Id), Is.EqualTo(1));
            Assert.That(red.Hp, Is.LessThan(red.MaxHp));
            Assert.That(blue.AggressionTick, Is.EqualTo(-1));
        }

        [Test]
        public void MoveOrderEndsOnlyWhereTheHeroActuallyIs()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(30, 4);
            setup.HeroAt[1] = Lab.C(60, 6);
            var m = Lab.Make(setup);
            var h = Lab.Hero(m, Team.Blue);
            m.Issue(Team.Blue, Command.Move(Lab.C(32, 4)));
            Lab.Steps(m, 20);
            Assert.That(h.Order, Is.EqualTo(OrderKind.None));
            Assert.That(Lane.Within(h.Position, Lab.C(32, 4), Match.ArriveSlack), Is.True);

            // 塔の中心は押し出されて着けないので、命令は続く（着いたことにしない）。
            var tower = m.Structure(Team.Blue, ActorKind.OuterTower);
            m.Issue(Team.Blue, Command.Move(tower.Position));
            Lab.Steps(m, 60);
            Assert.That(h.Order, Is.EqualTo(OrderKind.Move));
            Assert.That(Lane.Within(h.Position, tower.Position, tower.Radius + h.Radius - 1), Is.False, "塔に入らない");
        }

        [Test]
        public void SelfSkillIgnoresTheMousePosition()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(36, 6);
            var m = Lab.Make(setup);
            Assert.That(m.Issue(Team.Blue, Command.Cast(1, new Vec2i(-5000, -5000))), Is.EqualTo(Rejection.None));
        }

        [Test]
        public void DirectionReachIsValidated()
        {
            var c = Lab.Config();
            c.Mage.Skills[0].Range = (12 * Lane.Cell) - 100;
            c.Mage.Skills[0].Radius = 200;
            Assert.That(string.Join("\n", c.Validate()), Does.Contain("Range + Radius"));
        }
    }
}
