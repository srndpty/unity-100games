using System.Diagnostics;
using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>調整用の集計（手で流す。結果は README の AI の統計に写す）。</summary>
    public sealed class AiStatsProbe
    {
        [Test]
        [Explicit("調整用")]
        public void 集計()
        {
            var ai = new AiSettings();
            foreach (var (name, a, b) in new[] { ("AI 対 素朴", ai, (AiSettings?)null), ("素朴 対 AI", (AiSettings?)null, ai), ("AI 対 AI", ai, ai) })
            {
                int w0 = 0, w1 = 0, draws = 0, elim = 0, turns = 0;
                var cities = new int[2];
                var techs = new int[2];
                var explored = new int[2];
                var attacks = new int[2];
                var captures = new int[2];
                var kills = new int[2];
                var score = new int[2];
                var sw = Stopwatch.StartNew();
                const int seeds = 20;
                for (var seed = 1; seed <= seeds; seed++)
                {
                    var t = AppLab.Play(seed, new[] { a, b });
                    if (t.Winner == 0) { w0++; }
                    else if (t.Winner == 1) { w1++; }
                    else { draws++; }
                    if (t.ByElimination) { elim++; }
                    turns += t.Turns;
                    for (var c = 0; c < 2; c++)
                    {
                        cities[c] += t.Cities[c];
                        techs[c] += t.Techs[c];
                        explored[c] += t.Explored[c];
                        attacks[c] += t.Attacks[c];
                        captures[c] += t.Captures[c];
                        kills[c] += t.Kills[c];
                        score[c] += t.Score[c];
                    }
                }

                string Pair(int[] v) => $"{(double)v[0] / seeds:0.0} ／ {(double)v[1] / seeds:0.0}";
                TestContext.Progress.WriteLine($"{name}: 勝ち {w0}-{w1} 引き分け {draws} 滅亡 {elim} 平均ターン {(double)turns / seeds:0.0} 都市 {Pair(cities)} 技術 {Pair(techs)} 探索 {Pair(explored)} 攻撃 {Pair(attacks)} 占領 {Pair(captures)} 撃破 {Pair(kills)} スコア {Pair(score)} {sw.ElapsedMilliseconds} ms");
            }
        }
    }
}
