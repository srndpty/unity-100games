using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る補助。</summary>
    internal static class Lab
    {
        /// <summary>
        /// テストの数の計算の基準の設定（既定の値は試遊で替えるので、テストが頼る値はここで固定する）。自動のゴールドは 0。
        /// </summary>
        public static GameConfig Config()
        {
            var c = new GameConfig
            {
                TimeLimitTicks = 15 * 60 * 20,
                FirstWaveTick = 200,
                WaveInterval = 600,
                WaveMelee = 3,
                WaveRanged = 2,
                WaveGrowthEvery = 5,
                WaveGrowthPercent = 10,
                TowerBonusPercent = 20,
                MinionStructurePercent = 100,
                MinionSense = 6 * Lane.Cell,
                LeashRange = 8 * Lane.Cell,
                CallForHelpTicks = 40,
                HeroAcquireRange = 6 * Lane.Cell,
                TowerGold = 150,
                HeroBounty = 300,
                HeroXpBase = 120,
                HeroXpPerLevel = 30,
                XpRange = 9 * Lane.Cell,
                LevelXp = new[] { 0, 100, 240, 420, 640, 900 },
                RespawnBaseTicks = 120,
                RespawnPerLevelTicks = 40,
                FountainRadius = 5 * Lane.Cell / 2,
                FountainHealPercent = 10,
                FountainDamage = 200,
                PassiveGold = 0,
                StartGold = 0,
                UpgradeAttack = 12,
                UpgradeHealth = 150,
                UpgradeSpeed = 15,
                UpgradePrices = new[] { 300, 500, 800 },
            };
            c.Melee = new MinionStats { MaxHp = 450, Damage = 12, Range = 820, Cooldown = 25, Speed = 128, Radius = 358, Gold = 20, Xp = 30 };
            c.Ranged = new MinionStats { MaxHp = 300, Damage = 22, Range = 5 * Lane.Cell, Cooldown = 32, Speed = 128, Radius = 358, Gold = 15, Xp = 30 };
            c.OuterTower = new StructureStats { MaxHp = 2000, Damage = 120, Range = 7 * Lane.Cell, Cooldown = 20, Radius = 920 };
            c.InnerTower = new StructureStats { MaxHp = 2500, Damage = 150, Range = 7 * Lane.Cell, Cooldown = 20, Radius = 920 };
            c.Base = new StructureStats { MaxHp = 3000, Radius = 1640 };
            c.Blade = SkillBook.DefaultBlade();
            c.Blade.MaxHp = 620;
            c.Blade.HpPerLevel = 85;
            c.Blade.Damage = 60;
            c.Blade.DamagePerLevel = 4;
            c.Blade.Range = 1229;
            c.Blade.Cooldown = 20;
            c.Blade.Speed = 174;
            c.Blade.Radius = 410;
            c.Blade.Armor = 30;
            c.Mage = SkillBook.DefaultMage();
            c.Mage.MaxHp = 480;
            c.Mage.HpPerLevel = 70;
            c.Mage.Damage = 52;
            c.Mage.DamagePerLevel = 3;
            c.Mage.Range = 5632;
            c.Mage.Cooldown = 22;
            c.Mage.Speed = 169;
            c.Mage.Radius = 410;
            c.Mage.Armor = 15;

            // スキルの量もテストの基準で固定する（既定は試遊で替える）。
            c.Mage.Skills[0].Effects[0].Amount = 90;
            c.Mage.Skills[0].Effects[0].PerLevel = 30;
            c.Mage.Skills[1].Effects[0].Amount = 50;
            c.Mage.Skills[1].Effects[0].PerLevel = 20;
            return c;
        }

        public static GameRules Rules => GameRules.From(Config());

        /// <summary>マス単位の位置（小数可）。</summary>
        public static Vec2i C(double x, double y) => new((int)Math.Round(x * Lane.Cell), (int)Math.Round(y * Lane.Cell));

        public static MatchSetup Empty(HeroKind blue = HeroKind.Blade, HeroKind red = HeroKind.Mage) => new()
        {
            BlueHero = blue,
            RedHero = red,
            Waves = false,
        };

        public static Match Make(MatchSetup setup, GameRules? rules = null) => new(rules ?? Rules, 1, setup);

        public static void Steps(Match m, int n)
        {
            for (var i = 0; i < n; i++) { m.Step(); }
        }

        public static List<GameEvent> StepCollect(Match m, int n, List<GameEvent>? into = null)
        {
            into ??= new List<GameEvent>();
            for (var i = 0; i < n; i++)
            {
                m.Step();
                into.AddRange(m.Events);
            }

            return into;
        }

        public static int Count(IEnumerable<GameEvent> events, GameEventKind kind, Func<GameEvent, bool>? where = null)
        {
            var n = 0;
            foreach (var e in events)
            {
                if (e.Kind == kind && (where == null || where(e))) { n++; }
            }

            return n;
        }

        public static Actor Minion(Match m, Team team)
        {
            foreach (var a in m.Actors)
            {
                if (a.IsMinion && a.Team == team) { return a; }
            }

            throw new InvalidOperationException("ミニオンがいない");
        }

        public static Actor Hero(Match m, Team team) => m.Hero(team) ?? throw new InvalidOperationException("英雄がいない");
    }
}
