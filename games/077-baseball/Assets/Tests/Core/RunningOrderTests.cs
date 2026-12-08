using System.Collections.Generic;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>
    /// 走塁の途中の順序：最後の塁だけでなく、打球の全ての Tick で後ろの走者は前の走者より手前にいる（追い越さない・並ばない）。
    /// 両方が生還するなら後ろの走者が後に着く。走力の差を大きくした設定と既定の設定で、乱数の打球・塁の状態・走力を通す。
    /// </summary>
    public sealed class RunningOrderTests
    {
        private static IEnumerable<BallConfig> Configs()
        {
            yield return new BallConfig();

            // 走力 1 は 100 mm/Tick、走力 10 は 460 mm/Tick（既定は 155〜200）
            yield return new BallConfig { RunSpeedBase = 60, RunSpeedPerSpeed = 40 };
        }

        [Test]
        public void TrailingRunnersStayBehindOnEveryTick([ValueSource(nameof(Configs))] BallConfig config)
        {
            var random = new RandomSeries(7790);
            var checkedPairs = 0;
            for (var n = 0; n < 4000; n++)
            {
                var ball = BattedBall.Fly(config, random.Range(150, 700), random.Range(-20, 40), random.Range(-45, 45));
                var bases = Bases.Empty;
                for (var bag = 1; bag <= 3; bag++)
                {
                    if (random.Chance(60)) { bases.TryPlace(bag, new Runner(10 + bag, random.Range(1, 10), 0), out bases); }
                }

                var play = PlayOutcome.Resolve(config, ball, bases, new Runner(99, random.Range(1, 10), 0));
                checkedPairs += Check(play, n);
            }

            Assert.That(checkedPairs, Is.GreaterThan(1000), "前後の走者が両方走る組を十分に確かめた");
        }

        /// <summary>
        /// 修正前に追い越した組：一塁に走力 10、二塁に走力 1 の走者がいて、両方が本塁を狙う外野の安打。
        /// 返球を遅くして両方が生還するようにする。自分の走力だけで走ると、一塁の走者が途中で二塁の走者を追い越す。
        /// </summary>
        [Test]
        public void FastRunnerBehindASlowOneDoesNotPassHim()
        {
            var config = new BallConfig { RunSpeedBase = 60, RunSpeedPerSpeed = 40, ThrowSpeed = 150 };
            var bases = Bases.Empty;
            bases.TryPlace(1, new Runner(11, 10, 0), out bases);
            bases.TryPlace(2, new Runner(12, 1, 0), out bases);
            var passed = 0;
            for (var spray = -40; spray <= 40; spray += 2)
            {
                for (var speed = 300; speed <= 700; speed += 25)
                {
                    var play = PlayOutcome.Resolve(config, BattedBall.Fly(config, speed, 10, spray), bases, new Runner(99, 5, 0));
                    if (play.Kind != PlayKind.Hit || play.Advance!.Value.Finals[1] != 4) { continue; }
                    passed++;
                    Check(play, speed);
                }
            }

            Assert.That(passed, Is.GreaterThan(0), "一塁の走者が生還する安打がある");
        }

        /// <summary>前後の走者の全ての Tick を確かめ、確かめた組の数を返す。</summary>
        private static int Check(PlayOutcome play, int n)
        {
            var moves = play.Runners;
            var pairs = 0;
            for (var i = 0; i < moves.Count; i++)
            {
                for (var j = 0; j < moves.Count; j++)
                {
                    var lead = moves[i];
                    var trail = moves[j];
                    if (trail.From >= lead.From) { continue; }
                    pairs++;
                    if (lead.To >= 4 && trail.To >= 4)
                    {
                        Assert.That(trail.Arrive, Is.GreaterThan(lead.Arrive), $"{n}: 後ろの走者（{trail.From} 塁から）が先に生還した");
                    }

                    for (var tick = 0; tick <= play.EndTick; tick++)
                    {
                        if (Gone(lead, tick) || Gone(trail, tick)) { continue; }

                        // 進み具合 ＝ From ＋ 走った Tick ÷ 1 塁の Tick。分数のまま比べる。
                        var (pl, ql) = Progress(lead, tick);
                        var (pt, qt) = Progress(trail, tick);
                        Assert.That(pt * ql, Is.LessThan(pl * qt), $"{n}: Tick {tick} に {trail.From} 塁からの走者が {lead.From} 塁からの走者に並ぶか追い越した");
                    }
                }
            }

            return pairs;
        }

        private static bool Gone(RunnerMove m, int tick) => (m.OutTick >= 0 && tick >= m.OutTick) || (m.To >= 4 && tick >= m.Arrive);

        private static (long Numerator, long Denominator) Progress(RunnerMove m, int tick)
        {
            if (m.To <= m.From) { return (m.From, 1); }
            var run = System.Math.Max(0, System.Math.Min((long)(m.To - m.From) * m.TicksPerBase, tick - (long)m.Start));
            return (((long)m.From * m.TicksPerBase) + run, m.TicksPerBase);
        }
    }
}
