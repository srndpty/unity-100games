using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>仕様書の題材固有のテスト：クールダウン中の発動不可・塔の攻撃優先度・死亡/復活とゴールドが二重更新されない。</summary>
    public sealed class SpecTests
    {
        private static GameRules SturdyMinions()
        {
            var c = Lab.Config();
            c.Melee.MaxHp = 100000;
            c.Ranged.MaxHp = 100000;
            return GameRules.From(c);
        }

        // ---- クールダウン ----

        [Test]
        public void CooldownRejectsUntilExactlyTheReadyTick([Values] HeroKind kind, [Values(0, 1, 2)] int slot)
        {
            var setup = Lab.Empty(kind, kind);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(37.2, 6)));
            var m = Lab.Make(setup, SturdyMinions());
            var h = Lab.Hero(m, Team.Blue);
            var cd = m.Rules.Skill(kind, slot).Cooldown;
            Vec2i Aim() => m.Rules.Skill(kind, slot).Targeting == Targeting.Unit ? Lab.Minion(m, Team.Red).Position : h.Position + Lab.C(-2, 0.5);

            Lab.Steps(m, 3);
            var t0 = m.Tick;
            Assert.That(m.Issue(Team.Blue, Command.Cast(slot, Aim())), Is.EqualTo(Rejection.None));
            Assert.That(h.SkillReady(slot), Is.EqualTo(t0 + cd));

            // 同じ Tick の 2 回目は拒否し、状態を変えない。
            var hash = m.Hash();
            Assert.That(m.Issue(Team.Blue, Command.Cast(slot, Aim())), Is.EqualTo(Rejection.OnCooldown));
            Assert.That(m.Hash(), Is.EqualTo(hash));

            // 他のスキルのクールダウンは変わらない。
            for (var other = 0; other < SkillBook.Slots; other++)
            {
                if (other != slot) { Assert.That(h.SkillReady(other), Is.EqualTo(0)); }
            }

            Lab.Steps(m, cd - 1);
            Assert.That(m.Tick, Is.EqualTo(t0 + cd - 1));
            hash = m.Hash();
            Assert.That(m.Issue(Team.Blue, Command.Cast(slot, Aim())), Is.EqualTo(Rejection.OnCooldown));
            Assert.That(m.CanCast(Team.Blue, slot, Aim()), Is.EqualTo(Rejection.OnCooldown));
            Assert.That(m.Hash(), Is.EqualTo(hash), "拒否はハッシュを変えない");

            m.Step();
            Assert.That(m.CanCast(Team.Blue, slot, Aim()), Is.EqualTo(Rejection.None));
            Assert.That(m.Issue(Team.Blue, Command.Cast(slot, Aim())), Is.EqualTo(Rejection.None));
            Assert.That(h.SkillReady(slot), Is.EqualTo(t0 + cd + cd));
        }

        [Test]
        public void CooldownKeepsRunningWhileDeadAndCastingWhileDeadIsRejected()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[0] = Lab.C(36, 4);
            setup.HeroAt[1] = Lab.C(38, 6);
            setup.HeroHp[0] = 1;
            var m = Lab.Make(setup);
            var h = Lab.Hero(m, Team.Blue);
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, h.Position + Lab.C(0, 4))), Is.EqualTo(Rejection.None));
            var ready = h.SkillReady(0);

            m.Step();
            Assert.That(h.Down, Is.True, "術士の通常攻撃で倒れる");
            Assert.That(h.RespawnTick, Is.EqualTo(1 + 120 + 40));
            Assert.That(m.Issue(Team.Blue, Command.Cast(1, h.Position)), Is.EqualTo(Rejection.Dead));
            Assert.That(m.CanCast(Team.Blue, 0, h.Position + Lab.C(1, 0)), Is.EqualTo(Rejection.Dead));

            while (m.Tick < h.RespawnTick) { m.Step(); }
            Assert.That(h.Down, Is.False);
            Assert.That(ready, Is.LessThan(m.Tick), "死んでいる間もクールダウンは進む");
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, h.Position + Lab.C(2, 0))), Is.EqualTo(Rejection.None));
        }

        [Test]
        public void StunnedHeroCannotCast()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.HeroAt[1] = Lab.C(37.4, 6);
            var m = Lab.Make(setup);
            var blue = Lab.Hero(m, Team.Blue);
            Assert.That(m.Issue(Team.Red, Command.Cast(2, blue.Position)), Is.EqualTo(Rejection.None));
            Assert.That(blue.Stunned(m.Tick), Is.True);
            var hash = m.Hash();
            Assert.That(m.Issue(Team.Blue, Command.Cast(1, blue.Position)), Is.EqualTo(Rejection.Stunned));
            Assert.That(m.Hash(), Is.EqualTo(hash));
            Lab.Steps(m, 20);
            Assert.That(blue.Stunned(m.Tick), Is.False);
            Assert.That(m.Issue(Team.Blue, Command.Cast(1, blue.Position)), Is.EqualTo(Rejection.None));
        }

        // ---- 塔の攻撃優先度 ----

        [Test]
        public void TowerPrefersMinionOverCloserHero()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[1] = Lab.C(30, 9);
            setup.HeroLevel[1] = 6;
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(31, 7)));
            var m = Lab.Make(setup);
            var tower = m.Structure(Team.Blue, ActorKind.OuterTower);
            var minion = Lab.Minion(m, Team.Red);
            var hero = Lab.Hero(m, Team.Red);
            Assert.That(Vec2i.DistanceSquared(tower.Position, hero.Position), Is.LessThan(Vec2i.DistanceSquared(tower.Position, minion.Position)));
            m.Step();
            Assert.That(tower.Target, Is.EqualTo(minion.Id));
            Assert.That(Lab.Count(m.Events, GameEventKind.Attacked, e => e.Actor == tower.Id && e.Other == minion.Id), Is.EqualTo(1));
        }

        [Test]
        public void TowerKeepsItsTargetWhenACloserMinionArrives()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[1] = Lab.C(30, 9);
            setup.HeroLevel[1] = 6;
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(36, 6)));
            var m = Lab.Make(setup);
            var tower = m.Structure(Team.Blue, ActorKind.OuterTower);
            var hero = Lab.Hero(m, Team.Red);
            var minion = Lab.Minion(m, Team.Red);
            m.Step();
            Assert.That(tower.Target, Is.EqualTo(hero.Id), "ミニオンが射程外なら英雄");
            var entered = false;
            for (var i = 0; i < 100 && hero.Alive; i++)
            {
                m.Step();
                entered |= Match.InReach(tower, minion, m.Rules.Range(ActorKind.OuterTower))
                    && Vec2i.DistanceSquared(tower.Position, minion.Position) < Vec2i.DistanceSquared(tower.Position, hero.Position);
                Assert.That(tower.Target, Is.EqualTo(hero.Id), $"Tick {m.Tick}");
            }

            Assert.That(entered, Is.True, "より近いミニオンが射程に入った");
        }

        /// <summary>
        /// 射程外の赤の英雄が、青の塔の射程内の青の英雄を Tick 1 に攻撃する。塔が 40 Tick 後（ちょうど）に選び直すとき射程にいれば英雄へ替え、41 Tick 後なら替えない。
        /// それまで（攻め手が射程外の間）塔はミニオンを撃ち続ける。
        /// </summary>
        [TestCase(40, true)]
        [TestCase(41, false)]
        public void TowerSwitchesToHeroThatAttackedAnAllyWithinTheWindow(int after, bool switches)
        {
            var setup = Lab.Empty(HeroKind.Mage, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(34, 6);
            setup.HeroAt[1] = Lab.C(35.6, 4.4);
            setup.HeroLevel[1] = 6;
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(29, 5)));
            var m = Lab.Make(setup, SturdyMinions());
            var tower = m.Structure(Team.Blue, ActorKind.OuterTower);
            var blue = Lab.Hero(m, Team.Blue);
            var red = Lab.Hero(m, Team.Red);
            var minion = Lab.Minion(m, Team.Red);

            m.Step();
            Assert.That(tower.Target, Is.EqualTo(minion.Id));
            Assert.That(m.Issue(Team.Red, Command.Cast(2, blue.Position)), Is.EqualTo(Rejection.None), "断ち切り");
            Assert.That(red.AggressionTick, Is.EqualTo(1));

            // 塔は次の Step（Tick が 1 + after）で選び直す。
            while (m.Tick < after)
            {
                m.Step();
                Assert.That(tower.Target, Is.EqualTo(minion.Id), $"攻め手が射程外の間はミニオン（Tick {m.Tick}）");
            }

            Assert.That(m.Issue(Team.Red, Command.Cast(0, red.Position - Lab.C(4, 0))), Is.EqualTo(Rejection.None), "突進斬りで射程へ入る");
            Assert.That(Match.InReach(tower, red, m.Rules.Range(ActorKind.OuterTower)), Is.True);
            Assert.That(red.AggressionTick, Is.EqualTo(1), "突進斬りは青の英雄に当たらない");
            m.Step();
            Assert.That(m.Tick - red.AggressionTick, Is.EqualTo(after));
            Assert.That(tower.Target, Is.EqualTo(switches ? red.Id : minion.Id));
        }

        [Test]
        public void TowerTargetsAreMirroredForMirroredScenes()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            foreach (var (x, y) in new[] { (30.0, 6.0), (31.0, 7.0), (30.0, 8.5) })
            {
                setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(x, y)));
                setup.Minions.Add((Team.Blue, MinionKind.Melee, Lane.Mirror(Lab.C(x, y))));
            }

            var m = Lab.Make(setup);
            for (var i = 0; i < 200; i++)
            {
                m.Step();
                var blueTower = m.Structure(Team.Blue, ActorKind.OuterTower);
                var redTower = m.Structure(Team.Red, ActorKind.OuterTower);
                var bt = m.Find(blueTower.Target);
                var rt = m.Find(redTower.Target);
                Assert.That(bt == null, Is.EqualTo(rt == null), $"Tick {m.Tick}");
                if (bt != null) { Assert.That(Lane.Mirror(bt.Position), Is.EqualTo(rt!.Position), $"Tick {m.Tick}"); }
            }
        }

        // ---- 死亡・復活とゴールド ----

        [Test]
        public void MutualKillPaysEachBountyOnceAndRespawnsOnce()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.HeroAt[1] = Lab.C(37, 6);
            setup.HeroHp[0] = 40;
            setup.HeroHp[1] = 52;
            var m = Lab.Make(setup);
            var blue = Lab.Hero(m, Team.Blue);
            var red = Lab.Hero(m, Team.Red);

            var events = Lab.StepCollect(m, 1);
            Assert.That(blue.Down && red.Down, Is.True, "同じ Tick の相討ち");
            Assert.That(Lab.Count(events, GameEventKind.Died), Is.EqualTo(2));
            Assert.That(Lab.Count(events, GameEventKind.GoldEarned, e => e.Other == (int)GoldReason.HeroKill), Is.EqualTo(2));
            Assert.That(blue.Gold, Is.EqualTo(300));
            Assert.That(red.Gold, Is.EqualTo(300));
            Assert.That(blue.Kills, Is.EqualTo(1));
            Assert.That(red.Kills, Is.EqualTo(1));
            Assert.That(blue.Level, Is.EqualTo(1), "倒れかけの英雄は経験値を得ない");

            // 倒れた英雄の帳簿・体力は以後変わらず、復活は 1 回だけ。
            Lab.StepCollect(m, 500, events);
            Assert.That(Lab.Count(events, GameEventKind.Died), Is.EqualTo(2));
            Assert.That(Lab.Count(events, GameEventKind.Respawned), Is.EqualTo(2));
            Assert.That(blue.Gold, Is.EqualTo(300));
            Assert.That(red.Gold, Is.EqualTo(300));
            Assert.That(blue.Deaths, Is.EqualTo(1));
            Assert.That(blue.Hp, Is.EqualTo(blue.MaxHp));
            Assert.That(blue.Position, Is.EqualTo(Lane.HeroSpawn(Team.Blue)));
        }

        [Test]
        public void DyingActorIgnoresLaterHitsInTheSameTick()
        {
            var c = Lab.Config();
            c.Melee.MaxHp = 100;
            var setup = Lab.Empty();
            setup.HeroAt[0] = Lab.C(29.5, 7);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(30.5, 7)));
            var m = Lab.Make(setup, GameRules.From(c));
            var tower = m.Structure(Team.Blue, ActorKind.OuterTower);
            var hero = Lab.Hero(m, Team.Blue);
            var minion = Lab.Minion(m, Team.Red);

            var events = Lab.StepCollect(m, 1);
            Assert.That(Lab.Count(events, GameEventKind.Attacked, e => e.Other == minion.Id), Is.EqualTo(2), "塔と英雄が同じ Tick に攻撃");
            Assert.That(Lab.Count(events, GameEventKind.Damaged, e => e.Other == minion.Id), Is.EqualTo(1), "倒れかけには効かない");
            Assert.That(Lab.Count(events, GameEventKind.Died, e => e.Actor == minion.Id && e.Other == tower.Id), Is.EqualTo(1), "とどめは先に当てた塔");
            Assert.That(hero.Gold, Is.EqualTo(0));
            Assert.That(hero.LastHits, Is.EqualTo(0));
            Assert.That(m.Find(minion.Id), Is.Null, "倒れたミニオンは取り除く");
        }

        [Test]
        public void HeroLastHitPaysOnce()
        {
            var c = Lab.Config();
            c.Melee.MaxHp = 100;
            var setup = Lab.Empty();
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(37, 6)));
            var m = Lab.Make(setup, GameRules.From(c));
            var hero = Lab.Hero(m, Team.Blue);
            var events = Lab.StepCollect(m, 200);
            Assert.That(Lab.Count(events, GameEventKind.Died), Is.EqualTo(1));
            Assert.That(Lab.Count(events, GameEventKind.GoldEarned), Is.EqualTo(1));
            Assert.That(hero.Gold, Is.EqualTo(20));
            Assert.That(hero.LastHits, Is.EqualTo(1));
            Assert.That(hero.Xp, Is.EqualTo(30));
        }

        [Test]
        public void PurseIgnoresTheSameEventTwice()
        {
            var p = new Purse(0);
            Assert.That(p.Earn(10, 5), Is.True);
            Assert.That(p.Earn(10, 5), Is.False);
            Assert.That(p.Earn(10, 4), Is.False, "古い番号も受け取らない");
            Assert.That(p.Earn(7, 6), Is.True);
            Assert.That(p.Gold, Is.EqualTo(17));
            Assert.That(p.TrySpend(18), Is.False);
            Assert.That(p.TrySpend(17), Is.True);
            Assert.That(p.Gold, Is.EqualTo(0));
            Assert.That(p.Earned - p.Spent, Is.EqualTo(p.Gold));
        }

        [Test]
        public void RandomPlayKeepsLedgerAndDeathRespawnAlternation([Values(1, 2, 3, 4)] int seed)
        {
            var c = Lab.Config();
            c.PassiveGold = 2;
            var m = new Match(GameRules.From(c), seed, new MatchSetup { BlueHero = HeroKind.Blade, RedHero = HeroKind.Mage });
            var chaos = new Chaos(seed);
            var died = new HashSet<int>();
            var lastHits = new int[2];
            for (var i = 0; i < 6000 && m.Status == MatchStatus.Running; i++)
            {
                // スキルでの死亡は命令の時点で起き、その出来事は次の Step で消えるので、命令の直後の出来事も合わせて見る。
                var start = m.Events.Count;
                chaos.Act(m);
                var issued = new List<GameEvent>();
                for (var k = start; k < m.Events.Count; k++) { issued.Add(m.Events[k]); }
                m.Step();
                issued.AddRange(m.Events);
                foreach (var e in issued)
                {
                    var a = e.Kind == GameEventKind.Died || e.Kind == GameEventKind.Respawned ? e.Actor : -1;
                    if (a < 0) { continue; }
                    var hero = m.Find(a);
                    if (hero == null || !hero.IsHero)
                    {
                        Assert.That(died.Add(a), Is.True, "ミニオン・建物の死亡は 1 回");
                        continue;
                    }

                    // 英雄は死亡と復活が交互（同じ番号を負と正で記録）。
                    if (e.Kind == GameEventKind.Died) { Assert.That(died.Add(a), Is.True, $"Tick {m.Tick} 二重の死亡"); }
                    else { Assert.That(died.Remove(a), Is.True, $"Tick {m.Tick} 死んでいない英雄の復活"); }
                }

                Assert.That(Lab.Count(issued, GameEventKind.GoldDuplicate), Is.EqualTo(0));
                foreach (Team t in new[] { Team.Blue, Team.Red })
                {
                    var h = Lab.Hero(m, t);
                    Assert.That(h.Gold, Is.GreaterThanOrEqualTo(0));
                    Assert.That(h.GoldEarned - h.GoldSpent, Is.EqualTo(h.Gold));
                    Assert.That(h.LastHits, Is.GreaterThanOrEqualTo(lastHits[(int)t]));
                    lastHits[(int)t] = h.LastHits;
                    Assert.That(h.Down, Is.EqualTo(!h.Alive));
                }
            }
        }
    }
}
