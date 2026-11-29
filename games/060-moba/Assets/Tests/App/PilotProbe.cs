using System.Text;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class PilotProbe
    {
        [Test]
        [Explicit("調整用の統計")]
        public void PilotVersusCpu()
        {
            var sb = new StringBuilder();
            foreach (var hero in new[] { HeroKind.Blade, HeroKind.Mage })
            {
                for (var seed = 1; seed <= 10; seed++)
                {
                    var f = AppLab.Flow(seed);
                    AppLab.Start(f, hero);
                    var m = f.Match!;
                    var p = AppLab.PlayOut(f, CpuSettings.Sharp());
                    var me = m.Hero(Team.Blue)!;
                    sb.AppendLine($"{hero} seed {seed}: {m.Winner?.ToString() ?? "draw"} {m.EndReason} {m.Tick / 20}s deaths {me.Deaths} tiers {me.Tier(UpgradeKind.Attack) + me.Tier(UpgradeKind.Health) + me.Tier(UpgradeKind.Speed)} planned {p.Planned} accepted {p.Accepted} rejected {p.Rejected} mismatch {p.Mismatched} lost {p.Lost}");
                }
            }

            TestContext.WriteLine(sb.ToString());
        }
    }
}
