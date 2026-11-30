using System;
using System.Collections.Generic;
using System.Diagnostics;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>Tick の計測と、Mono・.NET で一致する固定ハッシュ。</summary>
    public sealed class PerfTests
    {
        /// <summary>両陣営で 60 体のミニオンと英雄 2 人が戦う場面の Step の時間（p50・p95）。目標は p95 が 1 Tick の予算（50 ms）の 1 割以内。</summary>
        [Test]
        public void StepWithSixtyMinionsStaysWithinBudget()
        {
            var setup = new MatchSetup { BlueHero = HeroKind.Blade, RedHero = HeroKind.Mage, Waves = false };
            setup.HeroAt[0] = Lab.C(34, 6);
            setup.HeroAt[1] = Lab.C(38, 6);
            for (var i = 0; i < 30; i++)
            {
                var y = 1.5 + (i % 10 * 0.9);
                var x = 31 - (i / 10 * 1.2);
                setup.Minions.Add((Team.Blue, i % 3 == 0 ? MinionKind.Ranged : MinionKind.Melee, Lab.C(x, y)));
                setup.Minions.Add((Team.Red, i % 3 == 0 ? MinionKind.Ranged : MinionKind.Melee, Lane.Mirror(Lab.C(x, y))));
            }

            var c = Lab.Config();
            c.Melee.MaxHp = 100000;
            c.Ranged.MaxHp = 100000;
            var m = new Match(GameRules.From(c), 1, setup);
            var chaos = new Chaos(3);
            var samples = new List<double>();
            var sw = new Stopwatch();
            for (var i = 0; i < 700; i++)
            {
                chaos.Act(m);
                sw.Restart();
                m.Step();
                sw.Stop();
                if (i >= 100) { samples.Add(sw.Elapsed.TotalMilliseconds); }
            }

            var alive = 0;
            foreach (var a in m.Actors)
            {
                if (a.IsMinion) { alive++; }
            }

            Assert.That(alive, Is.EqualTo(60), "計測の間ずっと 60 体が動いている");
            samples.Sort();
            var p50 = samples[samples.Count / 2];
            var p95 = samples[(int)(samples.Count * 0.95)];
            TestContext.WriteLine($"Step p50 {p50:F3} ms, p95 {p95:F3} ms（ミニオン 60・英雄 2、{samples.Count} 回）");
            Assert.That(p95, Is.LessThan(5.0));
        }

        /// <summary>乱数の命令で 1 試合を通した最終状態のハッシュ（整数と Tick だけなので Mono と .NET で同じ値）。</summary>
        [Test]
        public void RandomPlayEndsInAFixedHash()
        {
            var m = new Match(Lab.Rules, 12345, new MatchSetup { BlueHero = HeroKind.Blade, RedHero = HeroKind.Mage });
            var chaos = new Chaos(12345);
            for (var i = 0; i < 6000 && m.Status == MatchStatus.Running; i++)
            {
                chaos.Act(m);
                m.Step();
            }

            TestContext.WriteLine($"Tick {m.Tick} hash 0x{m.Hash():X8} 命令 {chaos.Issued} 受付 {chaos.Accepted}");
            Assert.That(chaos.Accepted, Is.GreaterThan(chaos.Issued / 4));
            Assert.That(m.Hash(), Is.EqualTo(0x00F76358u));
        }
    }
}
