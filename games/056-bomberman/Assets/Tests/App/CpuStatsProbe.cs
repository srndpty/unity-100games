using System;
using System.Globalization;
using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>調整用の集計（手で流す。結果は README の CPU の統計に写す）。</summary>
    public sealed class CpuStatsProbe
    {
        private const int Seeds = 20;

        private static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        [Test]
        [Explicit("調整用")]
        public void 同じ段階どうしの指標()
        {
            var config = new CpuConfig();
            TestContext.Progress.WriteLine("| 段階 | 自爆/爆弾100 | 自爆率（参加者あたり） | うち自分だけ・他人と重なった | 平均生存（秒） | 平均撃破 | 撃破/爆弾100 | 平均破壊壁 | 時間切れ |");
            foreach (var (name, profile) in new[] { ("弱い", config.Weak), ("普通", config.Normal), ("強い", config.Strong), ("素朴", (CpuProfile?)null) })
            {
                double placed = 0, self = 0, own = 0, mixed = 0, survived = 0, kills = 0, walls = 0;
                var timeouts = 0;
                for (var seed = 1; seed <= Seeds; seed++)
                {
                    var t = AppLab.Play(seed, new[] { profile, profile, profile, profile });
                    for (var s = 0; s < 4; s++)
                    {
                        placed += t.Placed[s];
                        self += t.SelfKills[s];
                        own += t.OwnOnly[s];
                        mixed += t.Mixed[s];
                        survived += t.Survived[s];
                        kills += t.Kills[s];
                        walls += t.Walls[s];
                    }

                    if (t.TimedOut) { timeouts++; }
                }

                var n = Seeds * 4.0;
                TestContext.Progress.WriteLine(
                    $"| {name} | {F(self * 100 / Math.Max(1, placed))} | {F(self * 100 / n)} % | {own} ・ {mixed} | {F(survived / n / 60)} | {F(kills / n)} | {F(kills * 100 / Math.Max(1, placed))} | {F(walls / n)} | {timeouts}/{Seeds} |");
            }
        }

        [Test]
        [Explicit("調整用")]
        public void 段階どうしの対戦()
        {
            var c = new CpuConfig();
            var noChain = c.Strong.Copy();
            noChain.ChainAware = false;
            var noCorner = c.Strong.Copy();
            noCorner.Cornering = false;
            var slow = c.Strong.Copy();
            slow.ThinkInterval = 20;
            foreach (var (name, a, b) in new[]
            {
                ("弱い 対 普通", c.Weak, c.Normal),
                ("普通 対 強い", c.Normal, c.Strong),
                ("強い 対 弱い", c.Strong, c.Weak),
                ("強い（連鎖を見ない） 対 強い", noChain, c.Strong),
                ("強い（十字の隣を狙わない） 対 強い", noCorner, c.Strong),
                ("強い（考え直す間隔 20） 対 強い", slow, c.Strong),
            })
            {
                int aWins = 0, bWins = 0, draws = 0;
                for (var seed = 1; seed <= Seeds; seed++)
                {
                    // 同じシードで座席を入れ替えた 2 試合（盤と座席の偏りを打ち消す）
                    foreach (var flip in new[] { false, true })
                    {
                        var p = flip ? new[] { b, a, b, a } : new[] { a, b, a, b };
                        var t = AppLab.Play(seed, p);
                        if (t.Winner < 0) { draws++; }
                        else if ((t.Winner % 2 == 0) != flip) { aWins++; }
                        else { bWins++; }
                    }
                }

                TestContext.Progress.WriteLine($"| {name} | {aWins} | {bWins} | {draws} |");
            }
        }
    }
}
