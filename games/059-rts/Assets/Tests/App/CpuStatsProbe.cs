using System.Linq;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>調整用の集計（明示的に実行する）。CPU どうし・操縦役 対 CPU の勝敗と決着までの時間。</summary>
    public sealed class CpuStatsProbe
    {
        [Test]
        [Explicit("調整用の集計")]
        public void CpuVersusCpu()
        {
            var wins = new int[3];
            for (var seed = 1; seed <= 20; seed++)
            {
                var (m, a, b, rejected) = AppLab.CpuDuel(seed, 72000);
                wins[m.IsOver ? (m.Winner < 0 ? 2 : m.Winner) : 2]++;
                TestContext.WriteLine($"シード {seed}：{(m.IsOver ? (m.Winner < 0 ? "引き分け" : $"陣営 {m.Winner} の勝ち") : "未決着")}・{Messages.Clock(m.Tick)}・攻撃 {a.Waves}/{b.Waves}・拒否 {rejected}・ユニット {m.Units.Count(u => u.Side == 0)}/{m.Units.Count(u => u.Side == 1)}・鉱 {m.TreasuryOf(0).IncomeOre}/{m.TreasuryOf(1).IncomeOre}・木 {m.TreasuryOf(0).IncomeWood}/{m.TreasuryOf(1).IncomeWood}");
            }

            TestContext.WriteLine($"陣営 0：{wins[0]}・陣営 1：{wins[1]}・引き分けか未決着：{wins[2]}");
        }

        [Test]
        [Explicit("調整用の集計")]
        public void PilotVersusCpu()
        {
            foreach (var (name, brain) in new[] { ("現行の頭", new CpuSettings()), ("早期攻撃の頭", CpuSettings.EarlyAttack()) })
            {
                for (var seed = 1; seed <= 10; seed++)
                {
                    var (flow, pilot) = AppLab.PilotGame(seed, 72000, brain);
                    var m = flow.Match!;
                    TestContext.WriteLine($"{name} シード {seed}：{flow.Screen}・{flow.Outcome}・{Messages.Clock(m.Tick)}・指示 {pilot.Done} 食い違い {pilot.Mismatched} 失効 {pilot.Expired}・CPU の攻撃 {flow.Cpu!.Waves}・作った {flow.Stats[0].Trained}/{flow.Stats[1].Trained}");
                }
            }
        }
    }
}
