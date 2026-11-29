using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>スキルの対象と効果・英雄の強化とレベル・泉・命令の拒否・複製とハッシュ・データの検証。</summary>
    public sealed class HeroTests
    {
        private static readonly int[] _flatXp = { 0, 100, 100 };
        private static readonly int[] _offsetXp = { 5, 100 };

        private static MatchSetup At(HeroKind blue, HeroKind red, Vec2i bluePos, Vec2i redPos)
        {
            var s = Lab.Empty(blue, red);
            s.HeroAt[0] = bluePos;
            s.HeroAt[1] = redPos;
            return s;
        }

        [Test]
        public void ProjectileHitsOnlyTheFirstEnemyOnItsPath()
        {
            var setup = Lab.Empty(HeroKind.Mage, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(36, 6);
            // 術士の通常攻撃の届かない所から近づいてくる 2 体。
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(44.5, 6)));
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(45.5, 6)));
            var m = Lab.Make(setup);
            var near = m.Actors[m.Actors.Count - 2];
            var far = m.Actors[m.Actors.Count - 1];
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6))), Is.EqualTo(Rejection.None));
            Assert.That(m.Projectiles.Count, Is.EqualTo(1));
            var events = Lab.StepCollect(m, 12);
            Assert.That(Lab.Count(events, GameEventKind.SkillHit), Is.EqualTo(1));
            Assert.That(near.Hp, Is.EqualTo(450 - 90));
            Assert.That(far.Hp, Is.EqualTo(450));
            Assert.That(m.Projectiles, Is.Empty);
        }

        /// <summary>速い弾が端点では触れない相手も、Tick の中の軌跡で当てる。</summary>
        [Test]
        public void FastProjectileSweepsBetweenTickEndpoints()
        {
            var c = Lab.Config();
            c.Mage.Skills[0].Speed = 2 * Lane.Cell;
            var m = Lab.Make(At(HeroKind.Mage, HeroKind.Mage, Lab.C(30, 6), Lab.C(31, 6)), GameRules.From(c));
            var red = Lab.Hero(m, Team.Red);
            Assert.That(m.Issue(Team.Red, Command.Stop()), Is.EqualTo(Rejection.None));
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6))), Is.EqualTo(Rejection.None));
            var start = red.Hp;
            var events = Lab.StepCollect(m, 1);
            Assert.That(Lab.Count(events, GameEventKind.SkillHit, e => e.Other == red.Id), Is.EqualTo(1));
            Assert.That(red.Hp, Is.LessThanOrEqualTo(start - (90 * 100 / 115)));
        }

        [Test]
        public void PiercingLineHitsEveryEnemyOnItAndDashesTheCaster()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(37.5, 6)));
            setup.Minions.Add((Team.Red, MinionKind.Ranged, Lab.C(39, 6.8)));
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(39, 8)));
            var m = Lab.Make(setup);
            var hero = Lab.Hero(m, Team.Blue);
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, Lab.C(40, 6))), Is.EqualTo(Rejection.None));
            Assert.That(Lab.Count(m.Events, GameEventKind.SkillHit), Is.EqualTo(2), "線の幅の外のミニオンは外れる");
            Assert.That(hero.Position, Is.EqualTo(Lab.C(40, 6)));
            Assert.That(m.Actors[m.Actors.Count - 1].Hp, Is.EqualTo(450));
        }

        [Test]
        public void PointRadiusIncludesTheExactEdge([Values(0, 1)] int beyond)
        {
            var setup = Lab.Empty(HeroKind.Mage, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(36, 6);
            var point = Lab.C(40, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, point + new Vec2i((2 * Lane.Cell) + 358 + beyond, 0)));
            var m = Lab.Make(setup);
            var minion = Lab.Minion(m, Team.Red);
            Assert.That(m.Issue(Team.Blue, Command.Cast(1, point)), Is.EqualTo(Rejection.None));
            Assert.That(minion.Hp, Is.EqualTo(beyond == 0 ? 400 : 450));
            Assert.That(minion.ActiveSlow(m.Tick + 1), Is.EqualTo(beyond == 0 ? 40 : 0));
        }

        [Test]
        public void PointAndUnitSkillsRejectOutOfRangeAndMissingTargets()
        {
            var setup = Lab.Empty(HeroKind.Blade, HeroKind.Mage);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(39, 6)));
            var m = Lab.Make(setup);
            var hash = m.Hash();
            Assert.That(m.Issue(Team.Blue, Command.Cast(2, Lab.C(50, 6))), Is.EqualTo(Rejection.NoTarget));
            Assert.That(m.Issue(Team.Blue, Command.Cast(2, Lab.C(39, 6))), Is.EqualTo(Rejection.OutOfRange));
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, Lab.C(36, 6))), Is.EqualTo(Rejection.InvalidTarget), "向きのない方向");
            Assert.That(m.Issue(Team.Blue, Command.Cast(3, Lab.C(39, 6))), Is.EqualTo(Rejection.InvalidSlot));
            Assert.That(m.Issue(Team.Blue, Command.Cast(-1, Lab.C(39, 6))), Is.EqualTo(Rejection.InvalidSlot));
            Assert.That(m.Issue(Team.Blue, Command.Cast(2, new Vec2i(-1, 0))), Is.EqualTo(Rejection.OutsideMap), "位置を使うスキル");
            Assert.That(m.Hash(), Is.EqualTo(hash));

            var mage = Lab.Make(At(HeroKind.Mage, HeroKind.Blade, Lab.C(36, 6), Lab.C(60, 6)));
            Assert.That(mage.Issue(Team.Blue, Command.Cast(2, Lab.C(41.1, 6))), Is.EqualTo(Rejection.OutOfRange));
            Assert.That(mage.Issue(Team.Blue, Command.Cast(2, Lab.C(41, 6))), Is.EqualTo(Rejection.None));
            Assert.That(Lab.Hero(mage, Team.Blue).Position, Is.EqualTo(Lab.C(41, 6)), "転移はその位置へ");
        }

        [Test]
        public void DashStopsAtTheWall()
        {
            var m = Lab.Make(At(HeroKind.Blade, HeroKind.Mage, Lab.C(36, 10), Lab.C(60, 6)));
            var h = Lab.Hero(m, Team.Blue);
            Assert.That(m.Issue(Team.Blue, Command.Cast(0, Lab.C(36, 12))), Is.EqualTo(Rejection.None));
            Assert.That(h.Position, Is.EqualTo(new Vec2i(Lab.C(36, 0).X, Lane.Height - h.Radius)));
        }

        [Test]
        public void ShieldAbsorbsBeforeHealthAndExpires()
        {
            var m = Lab.Make(At(HeroKind.Blade, HeroKind.Mage, Lab.C(36, 6), Lab.C(40, 6)));
            var h = Lab.Hero(m, Team.Blue);
            Assert.That(m.Issue(Team.Blue, Command.Cast(1, h.Position)), Is.EqualTo(Rejection.None));
            Assert.That(h.ActiveShield(m.Tick), Is.EqualTo(100));
            m.Step();
            Assert.That(h.Hp, Is.EqualTo(h.MaxHp), "盾が先に受ける");
            Assert.That(h.ActiveShield(m.Tick), Is.EqualTo(100 - (52 * 100 / 130)));
            Lab.Steps(m, 60);
            Assert.That(h.Shield, Is.EqualTo(0), "3 秒で消える");
        }

        [Test]
        public void SlowAndStunTakeTheStrongerAndLonger()
        {
            var setup = Lab.Empty(HeroKind.Mage, HeroKind.Blade);
            setup.HeroAt[0] = Lab.C(36, 6);
            setup.Minions.Add((Team.Red, MinionKind.Melee, Lab.C(40, 6)));
            var m = Lab.Make(setup);
            var minion = Lab.Minion(m, Team.Red);
            Assert.That(m.Issue(Team.Blue, Command.Cast(1, minion.Position)), Is.EqualTo(Rejection.None));
            Assert.That(m.SpeedOf(minion), Is.EqualTo(128 * 60 / 100));
            Lab.Steps(m, 40);
            Assert.That(m.SpeedOf(minion), Is.EqualTo(128));

            var stun = Lab.Make(At(HeroKind.Blade, HeroKind.Blade, Lab.C(36, 6), Lab.C(37.4, 6)));
            var red = Lab.Hero(stun, Team.Red);
            Assert.That(stun.Issue(Team.Blue, Command.Cast(2, red.Position)), Is.EqualTo(Rejection.None));
            Assert.That(stun.Issue(Team.Red, Command.Move(Lab.C(50, 6))), Is.EqualTo(Rejection.None), "気絶中も命令は受ける");
            var p = red.Position;
            Lab.Steps(stun, 19);
            Assert.That(red.Position, Is.EqualTo(p), "気絶の間は動かない");
            Lab.Steps(stun, 2);
            Assert.That(red.Position, Is.Not.EqualTo(p));
        }

        [Test]
        public void UpgradesRequireFountainGoldAndRespectTheCap()
        {
            var setup = Lab.Empty();
            setup.HeroGold[0] = 300 + 500 + 800 + 299;
            var m = Lab.Make(setup);
            var h = Lab.Hero(m, Team.Blue);
            var hp = h.MaxHp;
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Health)), Is.EqualTo(Rejection.None));
            Assert.That(h.MaxHp, Is.EqualTo(hp + 150));
            Assert.That(h.Hp, Is.EqualTo(h.MaxHp));
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Health)), Is.EqualTo(Rejection.None));
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Health)), Is.EqualTo(Rejection.None));
            Assert.That(h.Gold, Is.EqualTo(299));
            var hash = m.Hash();
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Health)), Is.EqualTo(Rejection.MaxTier));
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Attack)), Is.EqualTo(Rejection.NotEnoughGold));
            Assert.That(m.Issue(Team.Blue, Command.Buy((UpgradeKind)7)), Is.EqualTo(Rejection.InvalidSlot));
            Assert.That(m.Hash(), Is.EqualTo(hash));
            Assert.That(h.GoldSpent, Is.EqualTo(1600));

            setup = Lab.Empty();
            setup.HeroGold[0] = 1000;
            setup.HeroAt[0] = Lab.C(1.5, 8.6);
            m = Lab.Make(setup);
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Speed)), Is.EqualTo(Rejection.NotInFountain));
            setup.HeroAt[0] = Lab.C(1.5, 8.5);
            m = Lab.Make(setup);
            h = Lab.Hero(m, Team.Blue);
            var speed = m.SpeedOf(h);
            var damage = m.HeroDamage(h);
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Speed)), Is.EqualTo(Rejection.None), "泉の縁ちょうど");
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Attack)), Is.EqualTo(Rejection.None));
            Assert.That(m.SpeedOf(h), Is.EqualTo(speed + 15));
            Assert.That(m.HeroDamage(h), Is.EqualTo(damage + 12));
        }

        [Test]
        public void KillingAHeroLevelsUpTheKiller()
        {
            var setup = At(HeroKind.Blade, HeroKind.Mage, Lab.C(36, 6), Lab.C(37, 6));
            setup.HeroHp[1] = 52;
            var m = Lab.Make(setup);
            var blue = Lab.Hero(m, Team.Blue);
            var events = Lab.StepCollect(m, 1);
            Assert.That(blue.Xp, Is.EqualTo(150));
            Assert.That(blue.Level, Is.EqualTo(2));
            Assert.That(blue.MaxHp, Is.EqualTo(620 + 85));
            Assert.That(Lab.Count(events, GameEventKind.LevelUp), Is.EqualTo(1));
            Assert.That(m.HeroDamage(blue), Is.EqualTo(64));
        }

        [Test]
        public void FountainHealsOwnHeroAndHurtsEnemyHero()
        {
            var setup = At(HeroKind.Blade, HeroKind.Blade, Lab.C(1.5, 8), Lab.C(1.5, 4));
            setup.HeroHp[0] = 100;
            var m = Lab.Make(setup);
            var blue = Lab.Hero(m, Team.Blue);
            var red = Lab.Hero(m, Team.Red);
            m.Issue(Team.Red, Command.Stop());
            Lab.Steps(m, 19);
            Assert.That(blue.Hp, Is.EqualTo(100));
            m.Step();
            Assert.That(blue.Hp, Is.EqualTo(100 + 62));
            Assert.That(red.Hp, Is.EqualTo(620 - 200), "固定ダメージ（防御が効かない）");
        }

        [Test]
        public void CommandsAreRejectedWithoutChangingState()
        {
            var m = Lab.Make(Lab.Empty());
            var hash = m.Hash();
            Assert.That(m.Issue(Team.Blue, Command.Move(new Vec2i(-1, 5))), Is.EqualTo(Rejection.OutsideMap));
            Assert.That(m.Issue(Team.Blue, Command.AttackMove(new Vec2i(5, Lane.Height + 1))), Is.EqualTo(Rejection.OutsideMap));
            Assert.That(m.Issue(Team.Blue, Command.Attack(999)), Is.EqualTo(Rejection.InvalidTarget));
            Assert.That(m.Issue(Team.Blue, Command.Attack(m.Base(Team.Blue).Id)), Is.EqualTo(Rejection.InvalidTarget), "味方");
            Assert.That(m.Issue(Team.Blue, Command.Buy(UpgradeKind.Attack)), Is.EqualTo(Rejection.NotEnoughGold));
            Assert.That(m.Hash(), Is.EqualTo(hash));

            var none = Lab.Make(new MatchSetup { Heroes = false });
            Assert.That(none.Issue(Team.Red, Command.Stop()), Is.EqualTo(Rejection.NoHero));
        }

        [Test]
        public void CloneEvolvesIdenticallyAndIndependently()
        {
            var a = new Match(Lab.Rules, 9, new MatchSetup());
            var chaosA = new Chaos(5);
            for (var i = 0; i < 900; i++)
            {
                chaosA.Act(a);
                a.Step();
            }

            var b = a.Clone();
            Assert.That(b.Hash(), Is.EqualTo(a.Hash()));
            var ca = new Chaos(77);
            var cb = new Chaos(77);
            for (var i = 0; i < 900; i++)
            {
                ca.Act(a);
                cb.Act(b);
                a.Step();
                b.Step();
                Assert.That(b.Hash(), Is.EqualTo(a.Hash()), $"Tick {a.Tick}");
            }

            var before = a.Hash();
            b.Issue(Team.Blue, Command.Move(Lab.C(30, 6)));
            Lab.Steps(b, 10);
            Assert.That(a.Hash(), Is.EqualTo(before), "複製を進めても元は変わらない");
        }

        [Test]
        public void HashSeparatesStatesThatLookTheSame()
        {
            var a = Lab.Make(Lab.Empty());
            var b = Lab.Make(Lab.Empty());
            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));
            b.Issue(Team.Blue, Command.AttackMove(Lane.HeroSpawn(Team.Blue)));
            Assert.That(b.Hash(), Is.Not.EqualTo(a.Hash()), "命令の違い");
            var c = Lab.Config();
            c.HeroBounty = 301;
            Assert.That(Lab.Make(Lab.Empty(), GameRules.From(c)).Hash(), Is.Not.EqualTo(a.Hash()), "規則の違い");
        }

        // ---- データの検証 ----

        [Test]
        public void DefaultConfigIsValid()
        {
            Assert.That(new GameConfig().Validate(), Is.Empty);
            Assert.That(Lab.Config().Validate(), Is.Empty);
        }

        private static string Errors(Action<GameConfig> edit)
        {
            var c = Lab.Config();
            edit(c);
            return string.Join("\n", c.Validate());
        }

        [Test]
        public void SkillValidationRejectsWrongCombinations()
        {
            Assert.That(Errors(c => c.Blade.Skills[1].Effects = new[] { new Effect { Kind = EffectKind.Dash, Distance = 100 } }), Does.Contain("移動は方向か位置のスキルだけ"));
            Assert.That(Errors(c => c.Mage.Skills[0].Effects = new[] { new Effect { Kind = EffectKind.Dash, Distance = 100 } }), Does.Contain("弾のスキルに使えない"));
            Assert.That(Errors(c => c.Mage.Skills[1].Range = 0), Does.Contain("Mage.Skills[1] Range"));
            Assert.That(Errors(c => c.Mage.Skills[1].Radius = 0), Does.Contain("Mage.Skills[1] Radius"), "敵への効果に範囲がない");
            Assert.That(Errors(c => c.Blade.Skills[1].Speed = 10), Does.Contain("Speed は方向のスキルだけ"));
            Assert.That(Errors(c => c.Blade.Skills[0].Effects = new[] { new Effect { Kind = EffectKind.Stun, Ticks = 1 }, new Effect { Kind = EffectKind.Stun, Ticks = 1 }, new Effect { Kind = EffectKind.Stun, Ticks = 1 }, new Effect { Kind = EffectKind.Stun, Ticks = 1 }, new Effect { Kind = EffectKind.Stun, Ticks = 1 } }), Does.Contain("Effects は 1〜4"));
            Assert.That(Errors(c => c.Blade.Skills[2].Effects[1].Ticks = 0), Does.Contain("Ticks"));
            Assert.That(Errors(c => c.Blade.Skills[2].Cooldown = 0), Does.Contain("Cooldown"));
            Assert.That(Errors(c => c.Blade.Skills = new[] { c.Blade.Skills[0] }), Does.Contain("Skills は 3 つ"));
            Assert.That(Errors(c => c.Blade.Skills[0].Effects[1].Distance = (4 * Lane.Cell) + 1), Does.Contain("Distance"), "射程より長い移動");
            Assert.That(Errors(c => c.Mage.Skills[2].Effects[0].Distance = 5), Does.Contain("Distance"), "位置の移動は距離を持たない");
            Assert.That(Errors(c => c.Mage.Skills[0].Effects[0].Kind = (EffectKind)99), Does.Contain("種類が不明"));
        }

        [Test]
        public void ConfigValidationChecksDerivedLimits()
        {
            Assert.That(Errors(c =>
            {
                c.LevelXp = new int[18];
                for (var i = 1; i < 18; i++) { c.LevelXp[i] = i * 100; }
                c.Mage.Skills[0].Effects[0].Amount = 10000;
                c.Mage.Skills[0].Effects[0].PerLevel = 10000;
            }), Does.Contain("最大レベルの量"));
            Assert.That(Errors(c => c.Blade.Speed = 400), Does.Contain("Speed（強化の上限まで）"), "強化で半径を超える");
            Assert.That(Errors(c => c.LevelXp = _flatXp), Does.Contain("LevelXp[2]"));
            Assert.That(Errors(c => c.LevelXp = _offsetXp), Does.Contain("先頭は 0"));
            Assert.That(Errors(c => c.LeashRange = c.MinionSense - 1), Does.Contain("LeashRange"));
            Assert.That(
                Errors(c =>
                {
                    c.WaveMelee = 0;
                    c.WaveRanged = 0;
                }),
                Does.Contain("WaveMelee + WaveRanged"));
            Assert.That(Errors(c => c.UpgradePrices = Array.Empty<int>()), Does.Contain("UpgradePrices"));
            var broken = Lab.Config();
            broken.Mage.Skills[1].Range = 0;
            Assert.That(() => GameRules.From(broken), Throws.ArgumentException);
        }

        [Test]
        public void RulesReturnCopiesOfSkills()
        {
            var r = Lab.Rules;
            var s = r.Skill(HeroKind.Mage, 0);
            s.Cooldown = 1;
            s.Effects[0].Amount = 1;
            Assert.That(r.Skill(HeroKind.Mage, 0).Cooldown, Is.EqualTo(100));
            Assert.That(r.Skill(HeroKind.Mage, 0).Effects[0].Amount, Is.EqualTo(90));
            var c = r.ToConfig();
            c.Mage.Skills[0].Cooldown = 1;
            Assert.That(r.Skill(HeroKind.Mage, 0).Cooldown, Is.EqualTo(100));
        }
    }
}
