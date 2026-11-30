using System.Collections.Generic;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>CPU の英雄と、人間の席の操縦役（実際の右クリック・キー・HUD の意図で操作する）。</summary>
    public sealed class CpuTests
    {
        /// <summary>操縦役が入力の経路だけで CPU の基地を壊し、結果の画面へ進む。命令は全て狙いどおりに実行される。</summary>
        [TestCase(HeroKind.Blade, 2)]
        [TestCase(HeroKind.Mage, 6)]
        public void PilotDestroysTheCpuBaseThroughRealInput(HeroKind hero, int seed)
        {
            var f = AppLab.Flow(seed);
            AppLab.Start(f, hero);
            var match = f.Match!;
            var pilot = AppLab.PlayOut(f, CpuSettings.Sharp());
            Assert.That(match.EndReason, Is.EqualTo(EndReason.BaseDestroyed));
            Assert.That(match.Winner, Is.EqualTo(Team.Blue));
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(f.Outcome, Is.EqualTo(Outcome.Win));
            Assert.That(pilot.Mismatched, Is.EqualTo(0));
            Assert.That(pilot.Accepted, Is.GreaterThan(100));
            Assert.That(pilot.Planned, Is.EqualTo(pilot.Accepted + pilot.Rejected + pilot.Mismatched + pilot.Lost), "判断の命令は 4 つのどれか 1 つに数える");
            Assert.That(pilot.Rejected, Is.EqualTo(0), "操縦役の命令は全て受け付けられる");
            var me = match.Hero(Team.Blue)!;
            Assert.That(me.Tier(UpgradeKind.Attack) + me.Tier(UpgradeKind.Health) + me.Tier(UpgradeKind.Speed), Is.GreaterThan(0), "強化の画面で買った");
            Assert.That(me.LastHits, Is.GreaterThan(0));
            TestContext.WriteLine($"{hero} seed {seed}: {match.Tick / 20} 秒 hash 0x{match.Hash():X8}");
        }

        [Test]
        public void PilotMatchIsReproducibleAndEndsInAFixedHash()
        {
            uint Run()
            {
                var f = AppLab.Flow(6);
                AppLab.Start(f, HeroKind.Mage);
                var m = f.Match!;
                AppLab.PlayOut(f, CpuSettings.Sharp());
                return m.Hash();
            }

            var a = Run();
            Assert.That(Run(), Is.EqualTo(a));
            TestContext.WriteLine($"hash 0x{a:X8}");
            Assert.That(a, Is.EqualTo(0x84DD466Eu));
        }

        /// <summary>途中でやめた試合の後の試合も、同じシードで始めた試合と同じに進む（操縦役と CPU の判断の状態を持ち越さない）。</summary>
        [Test]
        public void AbandonedMatchDoesNotLeakIntoTheNext()
        {
            var a = AppLab.Flow(3);
            AppLab.Start(a, HeroKind.Blade);
            var pilot = new Pilot(CpuSettings.Sharp());
            for (var i = 0; i < 900; i++)
            {
                pilot.Act(a);
                a.StepTicks(1);
            }

            foreach (var b in new[] { InputButton.Cancel, InputButton.Down, InputButton.Confirm })
            {
                a.Press(b);
                a.FlushIntents();
            }

            Assert.That(a.Screen, Is.EqualTo(FlowScreen.Title));
            AppLab.Start(a, HeroKind.Blade);
            var second = a.MatchSeed;

            var fresh = AppLab.Flow(second);
            AppLab.Start(fresh, HeroKind.Blade);
            Assert.That(fresh.MatchSeed, Is.EqualTo(second));
            var other = new Pilot(CpuSettings.Sharp());
            for (var i = 0; i < 1500; i++)
            {
                pilot.Act(a);
                other.Act(fresh);
                a.StepTicks(1);
                fresh.StepTicks(1);
            }

            Assert.That(a.Match!.Hash(), Is.EqualTo(fresh.Match!.Hash()));
        }

        [Test]
        public void CpuFarmsUsesSkillsBuysAndRetreats()
        {
            var m = new Match(GameRules.Default, 1, new MatchSetup { BlueHero = HeroKind.Blade, RedHero = HeroKind.Mage });
            var cpus = new[] { new CpuHero(Team.Blue, new CpuSettings(), 1), new CpuHero(Team.Red, new CpuSettings(), 1) };
            var casts = new int[2];
            var modes = new HashSet<CpuMode>[] { new(), new() };
            var rejected = 0;
            while (m.Status == MatchStatus.Running && m.Tick < 20 * 60 * 8)
            {
                foreach (var cpu in cpus)
                {
                    foreach (var c in cpu.Think(m))
                    {
                        var r = m.Issue(cpu.Team, c);
                        if (r != Rejection.None) { rejected++; }
                        else if (c.Kind == CommandKind.Cast) { casts[(int)cpu.Team]++; }
                    }

                    modes[(int)cpu.Team].Add(cpu.Mode);
                }

                m.Step();
            }

            foreach (Team t in new[] { Team.Blue, Team.Red })
            {
                var h = m.Hero(t)!;
                Assert.That(h.LastHits, Is.GreaterThan(10), $"{t}");
                Assert.That(casts[(int)t], Is.GreaterThan(5), $"{t}");
                Assert.That(h.Tier(UpgradeKind.Attack), Is.GreaterThan(0), $"{t}");
                Assert.That(modes[(int)t], Has.Member(CpuMode.Retreat).And.Member(CpuMode.Farm), $"{t}");
            }

            Assert.That(rejected, Is.EqualTo(0), "CPU は受け付けられる命令だけを出す");
        }
    }
}
