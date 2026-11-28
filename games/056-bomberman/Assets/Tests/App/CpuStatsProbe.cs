using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>調整用の集計（手で流す）。</summary>
    public sealed class CpuStatsProbe
    {
        [Test]
        [Explicit("調整用")]
        public void 集計()
        {
            var config = new CpuConfig();
            foreach (var (name, profile) in new[] { ("弱い", config.Weak), ("普通", config.Normal), ("強い", config.Strong), ("素朴", (CpuProfile?)null) })
            {
                int placed = 0, self = 0, ticks = 0, timeouts = 0, draws = 0;
                for (var seed = 1; seed <= 20; seed++)
                {
                    var t = AppLab.Play(seed, new[] { profile, profile, profile, profile });
                    for (var s = 0; s < 4; s++)
                    {
                        placed += t.Placed[s];
                        self += t.SelfKills[s];
                    }

                    ticks += t.Ticks;
                    if (t.Ticks >= 10800) { timeouts++; }
                    if (t.Winner < 0) { draws++; }
                }

                TestContext.Progress.WriteLine($"{name}: 置いた {placed} 自爆 {self} 平均 Tick {ticks / 20} 時間切れ {timeouts} 引き分け {draws}");
            }

            // 強い 2 人 対 弱い 2 人（座席を入れ替える）
            int strongWins = 0, weakWins = 0;
            for (var seed = 1; seed <= 20; seed++)
            {
                var flip = seed % 2 == 0;
                var p = flip ? new[] { config.Strong, config.Weak, config.Strong, config.Weak } : new[] { config.Weak, config.Strong, config.Weak, config.Strong };
                var t = AppLab.Play(seed, p);
                if (t.Winner < 0) { continue; }
                var strong = (t.Winner % 2 == 0) == flip;
                if (strong) { strongWins++; }
                else { weakWins++; }
            }

            TestContext.Progress.WriteLine($"強い 対 弱い: {strongWins} - {weakWins}");
        }
    }
}
