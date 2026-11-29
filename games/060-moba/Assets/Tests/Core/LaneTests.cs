using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>ミニオンのレーン FSM・波・建物の無敵の順・点対称。</summary>
    public sealed class LaneTests
    {
        private static GameRules Sturdy()
        {
            var c = Lab.Config();
            c.Melee.MaxHp = 100000;
            return GameRules.From(c);
        }

        [Test]
        public void MinionWithoutTargetsAdvancesAlongTheCenterLine()
        {
            var setup = Lab.Empty();
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(40, 8)));
            var m = Lab.Make(setup);
            var a = Lab.Minion(m, Team.Red);
            var x = a.Position.X;
            Lab.Steps(m, 20);
            Assert.That(a.MinionState, Is.EqualTo(MinionState.Advance));
            Assert.That(a.Position.X, Is.LessThan(x), "赤は左へ進む");
            Assert.That(a.Position.Y, Is.LessThan(Lab.C(40, 8).Y), "中心線へ寄る");
            Assert.That(a.Target, Is.EqualTo(-1));
        }

        [Test]
        public void MinionsChaseThenEngageThenAdvanceWhenTheTargetDies()
        {
            var setup = Lab.Empty();
            setup.Minions.Add((Team.Blue, MinionKind.Melee, Lab.C(36, 6)));
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(40.5, 6)));
            var m = Lab.Make(setup);
            var blue = Lab.Minion(m, Team.Blue);
            var red = Lab.Minion(m, Team.Red);
            m.Step();
            Assert.That(blue.MinionState, Is.EqualTo(MinionState.Chase));
            Assert.That(blue.Target, Is.EqualTo(red.Id));
            var states = new List<MinionState>();
            for (var i = 0; i < 2000 && red.Alive && blue.Alive; i++)
            {
                m.Step();
                if (states.Count == 0 || states[states.Count - 1] != blue.MinionState) { states.Add(blue.MinionState); }
            }

            Assert.That(states, Has.Member(MinionState.Engage));
            var survivor = blue.Alive ? blue : red;
            m.Step();
            Assert.That(survivor.MinionState, Is.EqualTo(MinionState.Advance), "標的が消えたら前進に戻る");
        }

        /// <summary>英雄が感知の中で先を歩き続けると、持ち場から 8 マスで諦めて戻る。戻る間は近くの英雄も狙わず、着いたら前進から狙い直す。</summary>
        [Test]
        public void MinionGivesUpAtTheLeashAndIgnoresTargetsWhileReturning()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(35, 6);
            setup.HeroLevel[0] = 6;
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(40, 6)));
            var m = Lab.Make(setup, Sturdy());
            var hero = Lab.Hero(m, Team.Blue);
            var minion = Lab.Minion(m, Team.Red);
            m.Step();
            Assert.That(minion.Target, Is.EqualTo(hero.Id));
            var anchor = minion.Anchor;
            Assert.That(anchor, Is.EqualTo(Lab.C(40, 6)));

            var t = 0;
            while (minion.MinionState != MinionState.Return && t++ < 400)
            {
                m.Issue(Team.Blue, Command.Move(minion.Position - Lab.C(5, 0)));
                m.Step();
                Assert.That(minion.MinionState, Is.EqualTo(MinionState.Chase).Or.EqualTo(MinionState.Return));
            }

            Assert.That(minion.MinionState, Is.EqualTo(MinionState.Return));
            Assert.That(Lane.Within(minion.Position, anchor, m.Rules.LeashRange + m.Rules.Speed(MinionKind.Melee)), Is.True);
            Assert.That(Lane.Within(minion.Position, anchor, m.Rules.LeashRange - (2 * m.Rules.Speed(MinionKind.Melee))), Is.False, "8 マスを超えたら諦める（その Tick に 1 歩戻る）");

            // 戻る間は、すぐ後ろについてくる英雄を狙わない。
            while (minion.MinionState == MinionState.Return && t++ < 800)
            {
                m.Issue(Team.Blue, Command.Move(minion.Position - Lab.C(1.2, 0)));
                m.Step();
                Assert.That(minion.Target, Is.EqualTo(-1));
            }

            Assert.That(minion.MinionState, Is.EqualTo(MinionState.Advance));
            Assert.That(Lane.Within(minion.Position, anchor, m.Rules.Speed(MinionKind.Melee)), Is.True);
            m.Step();
            Assert.That(minion.Target, Is.EqualTo(hero.Id), "着いたら狙い直す");
        }

        [Test]
        public void MinionSwitchesToHeroThatAttacksAnAllyHero()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[0] = Lab.C(35, 8);
            setup.HeroAt[1] = Lab.C(39, 8.5);
            setup.Minions.Add((Team.Blue, MinionKind.Melee, Lab.C(36, 6)));
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(37.4, 6)));
            var m = Lab.Make(setup, Sturdy());
            var blueMinion = Lab.Minion(m, Team.Blue);
            var redMinion = Lab.Minion(m, Team.Red);
            var redHero = Lab.Hero(m, Team.Red);
            Lab.Steps(m, 5);
            Assert.That(blueMinion.Target, Is.EqualTo(redMinion.Id));
            Assert.That(m.Issue(Team.Red, Command.Attack(Lab.Hero(m, Team.Blue).Id)), Is.EqualTo(Rejection.None));
            var switched = false;
            for (var i = 0; i < 40 && !switched; i++)
            {
                m.Step();
                switched = blueMinion.Target == redHero.Id;
            }

            Assert.That(switched, Is.True);
        }

        [Test]
        public void WavesSpawnOnScheduleAndGrowEveryFiveWaves()
        {
            var setup = new MatchSetup { Heroes = false };
            var m = Lab.Make(setup);
            Lab.Steps(m, 199);
            Assert.That(m.Waves, Is.EqualTo(0));
            m.Step();
            Assert.That(m.Waves, Is.EqualTo(1));
            var count = 0;
            foreach (var a in m.Actors)
            {
                if (a.IsMinion) { count++; }
            }

            Assert.That(count, Is.EqualTo(10));
            Assert.That(Lab.Minion(m, Team.Blue).MaxHp, Is.EqualTo(450));
            Lab.Steps(m, 600 * 5);
            Assert.That(m.Waves, Is.EqualTo(6));
            var newest = m.Actors[m.Actors.Count - 1];
            Assert.That(newest.Kind, Is.EqualTo(ActorKind.RangedMinion));
            Assert.That(newest.MaxHp, Is.EqualTo(330), "6 波目は +10%");
            Assert.That(newest.MinionDamage, Is.EqualTo(24));
        }

        [Test]
        public void StructuresAreInvulnerableInOrder()
        {
            var m = Lab.Make(Lab.Empty());
            var inner = m.Structure(Team.Red, ActorKind.InnerTower);
            var redBase = m.Base(Team.Red);
            Assert.That(m.Invulnerable(m.Structure(Team.Red, ActorKind.OuterTower)), Is.False);
            Assert.That(m.Invulnerable(inner), Is.True);
            Assert.That(m.Invulnerable(redBase), Is.True);
            var hash = m.Hash();
            Assert.That(m.Issue(Team.Blue, Command.Attack(inner.Id)), Is.EqualTo(Rejection.Invulnerable));
            Assert.That(m.Issue(Team.Blue, Command.Attack(redBase.Id)), Is.EqualTo(Rejection.Invulnerable));
            Assert.That(m.Hash(), Is.EqualTo(hash));

            var setup = Lab.Empty();
            setup.StructureHp.Add((Team.Red, ActorKind.OuterTower, 0));
            m = Lab.Make(setup);
            Assert.That(m.Invulnerable(m.Structure(Team.Red, ActorKind.InnerTower)), Is.False);
            Assert.That(m.Invulnerable(m.Base(Team.Red)), Is.True);
            Assert.That(m.Issue(Team.Blue, Command.Attack(m.Structure(Team.Red, ActorKind.InnerTower).Id)), Is.EqualTo(Rejection.None));
        }

        [Test]
        public void MinionsSkipInvulnerableStructures()
        {
            var setup = Lab.Empty();
            setup.Minions.Add((Team.Blue, MinionKind.Melee, Lab.C(53, 5)));
            var m = Lab.Make(setup);
            m.Step();
            var minion = Lab.Minion(m, Team.Blue);
            Assert.That(minion.Target, Is.EqualTo(-1), "外塔が残る内塔は狙わない");
            Assert.That(minion.MinionState, Is.EqualTo(MinionState.Advance));
        }

        [Test]
        public void InvulnerableBaseTakesNoDamage()
        {
            var setup = Lab.Empty();
            setup.HeroAt[0] = Lab.C(52, 3.8);
            setup.StructureHp.Add((Team.Red, ActorKind.OuterTower, 0));
            setup.StructureHp.Add((Team.Red, ActorKind.InnerTower, 2500));
            var m = Lab.Make(setup);
            var redBase = m.Base(Team.Red);
            var inner = m.Structure(Team.Red, ActorKind.InnerTower);
            Assert.That(m.Issue(Team.Blue, Command.Attack(inner.Id)), Is.EqualTo(Rejection.None));
            var events = Lab.StepCollect(m, 200);
            Assert.That(redBase.Hp, Is.EqualTo(redBase.MaxHp));
            Assert.That(inner.Hp, Is.LessThan(inner.MaxHp));
            Assert.That(Lab.Count(events, GameEventKind.Damaged, e => e.Other == redBase.Id), Is.EqualTo(0));
        }

        /// <summary>英雄なし（同じ英雄が泉で待つ）の通しは、2 陣営が回した形のまま進み、制限時間で引き分けになる。</summary>
        [Test]
        public void MirroredMatchStaysMirroredAndEndsInADrawAtTheTimeLimit()
        {
            var c = Lab.Config();
            c.TimeLimitTicks = 6000;
            var m = new Match(GameRules.From(c), 3, new MatchSetup { BlueHero = HeroKind.Blade, RedHero = HeroKind.Blade });
            var maxMinions = 0;
            while (m.Status == MatchStatus.Running)
            {
                m.Step();
                var minions = 0;
                foreach (var a in m.Actors)
                {
                    if (a.IsMinion) { minions++; }
                    if (a.Team != Team.Blue) { continue; }
                    var twin = m.Find(a.Id + 1);
                    Assert.That(twin, Is.Not.Null, $"Tick {m.Tick} {a}");
                    Assert.That(twin!.Team, Is.EqualTo(Team.Red));
                    Assert.That(twin.Kind, Is.EqualTo(a.Kind));
                    Assert.That(twin.Position, Is.EqualTo(Lane.Mirror(a.Position)), $"Tick {m.Tick} {a} / {twin}");
                    Assert.That(twin.Hp, Is.EqualTo(a.Hp), $"Tick {m.Tick} {a} / {twin}");
                    Assert.That(twin.MinionState, Is.EqualTo(a.MinionState));
                }

                maxMinions = System.Math.Max(maxMinions, minions);
            }

            Assert.That(m.Tick, Is.EqualTo(6000));
            Assert.That(m.EndReason, Is.EqualTo(EndReason.TimeUp));
            Assert.That(m.Winner, Is.Null);
            Assert.That(maxMinions, Is.GreaterThanOrEqualTo(10));
        }

        [Test]
        public void TimeLimitJudgesByTowersThenBaseHealth()
        {
            var c = Lab.Config();
            c.TimeLimitTicks = 1200;
            var rules = GameRules.From(c);
            var setup = new MatchSetup { Heroes = false, Waves = false };
            setup.StructureHp.Add((Team.Red, ActorKind.OuterTower, 0));
            setup.StructureHp.Add((Team.Blue, ActorKind.Base, 100));
            var m = Lab.Make(setup, rules);
            Lab.Steps(m, 1200);
            Assert.That(m.Winner, Is.EqualTo(Team.Blue), "壊した塔の数が先");

            setup = new MatchSetup { Heroes = false, Waves = false };
            setup.StructureHp.Add((Team.Blue, ActorKind.Base, 2999));
            m = Lab.Make(setup, rules);
            Lab.Steps(m, 1199);
            Assert.That(m.Status, Is.EqualTo(MatchStatus.Running));
            m.Step();
            Assert.That(m.Winner, Is.EqualTo(Team.Red), "次に基地の残り体力の割合");
            Assert.That(m.EndReason, Is.EqualTo(EndReason.TimeUp));
        }

        [Test]
        public void DestroyingTheBaseEndsTheMatchAndLaterCommandsAreRejected()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(65.6, 6);
            setup.HeroAt[1] = Lab.C(60, 10);
            setup.StructureHp.Add((Team.Red, ActorKind.OuterTower, 0));
            setup.StructureHp.Add((Team.Red, ActorKind.InnerTower, 0));
            setup.StructureHp.Add((Team.Red, ActorKind.Base, 50));
            var m = Lab.Make(setup);
            Assert.That(m.Issue(Team.Blue, Command.Attack(m.Base(Team.Red).Id)), Is.EqualTo(Rejection.None));
            var events = Lab.StepCollect(m, 1);
            Assert.That(m.Status, Is.EqualTo(MatchStatus.Finished));
            Assert.That(m.Winner, Is.EqualTo(Team.Blue));
            Assert.That(m.EndReason, Is.EqualTo(EndReason.BaseDestroyed));
            Assert.That(Lab.Count(events, GameEventKind.GameOver), Is.EqualTo(1));
            Assert.That(Lab.Count(events, GameEventKind.GoldEarned), Is.EqualTo(0), "始めから壊れていた塔の報酬はない");

            var hash = m.Hash();
            Assert.That(m.Issue(Team.Blue, Command.Move(Lab.C(30, 6))), Is.EqualTo(Rejection.NotRunning));
            Assert.That(m.Issue(Team.Red, Command.Cast(0, Lab.C(30, 6))), Is.EqualTo(Rejection.NotRunning));
            m.Step();
            Assert.That(m.Events, Is.Empty, "決着の後の Step は出来事を消すだけ");
            Assert.That(m.Tick, Is.EqualTo(1));
            Assert.That(m.Hash(), Is.EqualTo(hash));
        }

        [Test]
        public void BothBasesFallingInTheSameTickIsADraw()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(65.6, 6);
            setup.HeroAt[1] = Lane.Mirror(Lab.C(65.6, 6));
            foreach (Team t in new[] { Team.Blue, Team.Red })
            {
                setup.StructureHp.Add((t, ActorKind.OuterTower, 0));
                setup.StructureHp.Add((t, ActorKind.InnerTower, 0));
                setup.StructureHp.Add((t, ActorKind.Base, 50));
            }

            var m = Lab.Make(setup);
            Assert.That(m.Issue(Team.Blue, Command.Attack(m.Base(Team.Red).Id)), Is.EqualTo(Rejection.None));
            Assert.That(m.Issue(Team.Red, Command.Attack(m.Base(Team.Blue).Id)), Is.EqualTo(Rejection.None));
            m.Step();
            Assert.That(m.Status, Is.EqualTo(MatchStatus.Finished));
            Assert.That(m.Winner, Is.Null);
        }

        [Test]
        public void DestroyingATowerPaysTheOtherHeroOnce()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(45, 2.2);
            setup.HeroLevel[0] = 6;
            setup.StructureHp.Add((Team.Red, ActorKind.OuterTower, 60));
            var m = Lab.Make(setup);
            var tower = m.Structure(Team.Red, ActorKind.OuterTower);
            Assert.That(m.Issue(Team.Blue, Command.Attack(tower.Id)), Is.EqualTo(Rejection.None));
            var events = Lab.StepCollect(m, 100);
            Assert.That(tower.Down, Is.True);
            Assert.That(Lab.Count(events, GameEventKind.GoldEarned, e => e.Other == (int)GoldReason.Tower), Is.EqualTo(1));
            Assert.That(Lab.Hero(m, Team.Blue).Gold, Is.EqualTo(150));
            Assert.That(m.Invulnerable(m.Structure(Team.Red, ActorKind.InnerTower)), Is.False);
        }
    }
}
