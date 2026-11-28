using System.Diagnostics;
using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>調整用の集計（手で流す。結果は README の CPU の統計に写す）。</summary>
    public sealed class CpuStatsProbe
    {
        [Test]
        [Explicit("調整用")]
        public void 集計()
        {
            var cpu = new CpuSettings();
            foreach (var (name, a, b) in new[] { ("CPU 対 素朴", cpu, (CpuSettings?)null), ("素朴 対 CPU", (CpuSettings?)null, cpu), ("CPU 対 CPU", cpu, cpu) })
            {
                int w0 = 0, w1 = 0, draws = 0, undecided = 0, limit = 0, turns = 0, dealt0 = 0, dealt1 = 0, self0 = 0, self1 = 0, shots0 = 0, shots1 = 0;
                var sw = Stopwatch.StartNew();
                const int seeds = 10;
                for (var seed = 1; seed <= seeds; seed++)
                {
                    var t = AppLab.Play(seed, new[] { a, b });
                    if (!t.Decided) { undecided++; }
                    else if (t.Winner == 0) { w0++; }
                    else if (t.Winner == 1) { w1++; }
                    else { draws++; }
                    if (t.ByTurnLimit) { limit++; }
                    turns += t.Turns;
                    dealt0 += t.DamageDealt[0];
                    dealt1 += t.DamageDealt[1];
                    self0 += t.SelfDamage[0];
                    self1 += t.SelfDamage[1];
                    shots0 += t.Shots[0];
                    shots1 += t.Shots[1];
                }

                TestContext.Progress.WriteLine($"{name}: 勝ち {w0}-{w1} 引き分け {draws} 未決着 {undecided} 上限 {limit} 平均ターン {turns / seeds} 与ダメ/撃 {(double)dealt0 / System.Math.Max(1, shots0):0.0} / {(double)dealt1 / System.Math.Max(1, shots1):0.0} 自傷/撃 {(double)self0 / System.Math.Max(1, shots0):0.0} / {(double)self1 / System.Math.Max(1, shots1):0.0} {sw.ElapsedMilliseconds} ms");
            }
        }
    }
}
