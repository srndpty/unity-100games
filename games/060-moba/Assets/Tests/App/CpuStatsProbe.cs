using System.Text;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>CPU どうし・操縦役と CPU の統計（調整用。普段は流さない）。</summary>
    public sealed class CpuStatsProbe
    {
        [Test]
        [Explicit("調整用の統計")]
        public void CpuVersusCpu()
        {
            var sb = new StringBuilder();
            var wins = new int[3];
            foreach (var blue in new[] { HeroKind.Blade, HeroKind.Mage })
            {
                foreach (var red in new[] { HeroKind.Blade, HeroKind.Mage })
                {
                    for (var seed = 1; seed <= 10; seed++)
                    {
                        var m = AppLab.CpuMatch(GameRules.Default, new CpuSettings(), new CpuSettings(), seed, blue, red);
                        var w = m.Winner == null ? 2 : (int)m.Winner.Value;
                        wins[w]++;
                        var b = m.Hero(Team.Blue)!;
                        var r = m.Hero(Team.Red)!;
                        sb.AppendLine($"{blue}-{red} seed {seed}: {m.Winner?.ToString() ?? "draw"} {m.EndReason} {m.Tick / 20}s K/D {b.Kills}/{b.Deaths} vs {r.Kills}/{r.Deaths} Lv {b.Level}/{r.Level} LH {b.LastHits}/{r.LastHits} G {b.GoldEarned}/{r.GoldEarned}");
                    }
                }
            }

            sb.AppendLine($"Blue {wins[0]} Red {wins[1]} Draw {wins[2]}");
            TestContext.WriteLine(sb.ToString());
        }

        [Test]
        [Explicit("調整用の統計")]
        public void StrongVersusDefaultAndDefaultVersusIdle()
        {
            var sb = new StringBuilder();
            var strong = new CpuSettings { ThinkInterval = 2, ThinkJitter = 0, AimError = 0, SkillChance = 100, EngageMargin = -10, RetreatHpPercent = 25, ReturnHpPercent = 80, RecallGold = 500 };
            var idle = new CpuSettings { ThinkInterval = 60, ThinkJitter = 0, RecallGold = 100000, SkillChance = 0, EngageRange = 0, FarmDistance = 8 * Lane.Cell };
            var weak = new CpuSettings { ThinkInterval = 10, AimError = 640, SkillChance = 50, EngageMargin = 20 };
            foreach (var (name, b, r) in new[] { ("default-weak", new CpuSettings(), weak), ("weak-default", weak, new CpuSettings()) })
            {
                foreach (var blue in new[] { HeroKind.Blade, HeroKind.Mage })
                {
                    for (var seed = 1; seed <= 5; seed++)
                    {
                        var m = AppLab.CpuMatch(GameRules.Default, b, r, seed, blue, MobaFlow.Opponent(blue));
                        var bh = m.Hero(Team.Blue)!;
                        var rh = m.Hero(Team.Red)!;
                        sb.AppendLine($"{name} {blue} seed {seed}: {m.Winner?.ToString() ?? "draw"} {m.EndReason} {m.Tick / 20}s K/D {bh.Kills}/{bh.Deaths} vs {rh.Kills}/{rh.Deaths}");
                    }
                }
            }

            TestContext.WriteLine(sb.ToString());
        }

        [Test]
        [Explicit("調整用の統計")]
        public void Timeline()
        {
            var sb = new StringBuilder();
            var seed = 2;
            var m = new Match(GameRules.Default, seed, new MatchSetup { BlueHero = HeroKind.Blade, RedHero = HeroKind.Mage });
            var b = new CpuHero(Team.Blue, new CpuSettings(), seed);
            var r = new CpuHero(Team.Red, new CpuSettings(), seed);
            while (m.Status == MatchStatus.Running)
            {
                foreach (var c in b.Think(m)) { m.Issue(Team.Blue, c); }
                foreach (var c in r.Think(m)) { m.Issue(Team.Red, c); }
                m.Step();
                if (m.Tick % 600 != 0) { continue; }
                int nb = 0, nr = 0, fb = 0, fr = int.MaxValue;
                foreach (var a in m.Actors)
                {
                    if (!a.IsMinion) { continue; }
                    if (a.Team == Team.Blue) { nb++; fb = System.Math.Max(fb, a.Position.X / 1024); }
                    else { nr++; fr = System.Math.Min(fr, a.Position.X / 1024); }
                }

                var bh = m.Hero(Team.Blue)!;
                var rh = m.Hero(Team.Red)!;
                sb.AppendLine($"{m.Tick / 20}s towers B {m.Structure(Team.Blue, ActorKind.OuterTower).Hp}/{m.Structure(Team.Blue, ActorKind.InnerTower).Hp}/{m.Base(Team.Blue).Hp} R {m.Structure(Team.Red, ActorKind.OuterTower).Hp}/{m.Structure(Team.Red, ActorKind.InnerTower).Hp}/{m.Base(Team.Red).Hp} minions {nb}@{fb} {nr}@{fr} heroes {bh.Position.X / 1024} {b.Mode} {bh.Hp}/{bh.MaxHp} L{bh.Level} G{bh.Gold} | {rh.Position.X / 1024} {r.Mode} {rh.Hp}/{rh.MaxHp} L{rh.Level} G{rh.Gold}");
            }

            sb.AppendLine($"{m.Winner} {m.EndReason} {m.Tick / 20}");
            TestContext.WriteLine(sb.ToString());
        }
    }
}
