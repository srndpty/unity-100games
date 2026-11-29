using System.Collections.Generic;
using System.Diagnostics;
using Game.App;
using NUnit.Framework;

namespace Game.App.Tests
{
    /// <summary>調整用の集計（手で流す。結果は README の AI の統計に写す）。</summary>
    public sealed class AiStatsProbe
    {
        private const int Seeds = 20;

        /// <summary>座席ごとの合計。</summary>
        private sealed class Sum
        {
            public int Wins0;
            public int Wins1;
            public int Draws;
            public int Elim;
            public int Forced;
            public readonly int[] Cities = new int[2];
            public readonly int[] Techs = new int[2];
            public readonly int[] Explored = new int[2];
            public readonly int[] Attacks = new int[2];
            public readonly int[] Captures = new int[2];
            public readonly int[] Kills = new int[2];
            public readonly int[] Score = new int[2];
            public readonly int[] Units = new int[2];
            public readonly int[] Military = new int[2];
            public readonly List<int>[] SecondCity = { new(), new() };
            public readonly List<int> FirstCombat = new();
            public readonly List<int> FirstCapture = new();

            public void Add(AppLab.Tally t)
            {
                if (t.Winner == 0) { Wins0++; }
                else if (t.Winner == 1) { Wins1++; }
                else { Draws++; }
                if (t.ByElimination) { Elim++; }
                Forced += t.ForcedEnds;
                for (var c = 0; c < 2; c++)
                {
                    Cities[c] += t.Cities[c];
                    Techs[c] += t.Techs[c];
                    Explored[c] += t.Explored[c];
                    Attacks[c] += t.Attacks[c];
                    Captures[c] += t.Captures[c];
                    Kills[c] += t.Kills[c];
                    Score[c] += t.Score[c];
                    Units[c] += t.UnitsBuilt[c];
                    Military[c] += t.MilitarySpent[c];
                    if (t.SecondCityTurn[c] > 0) { SecondCity[c].Add(t.SecondCityTurn[c]); }
                }

                if (t.FirstCombatTurn > 0) { FirstCombat.Add(t.FirstCombatTurn); }
                if (t.FirstCaptureTurn > 0) { FirstCapture.Add(t.FirstCaptureTurn); }
            }
        }

        private static string Avg(List<int> v)
        {
            if (v.Count == 0) { return "—"; }
            var s = 0;
            foreach (var x in v) { s += x; }
            return $"{(double)s / v.Count:0.0}（{v.Count}）";
        }

        private static string Pair(int[] v, int n) => $"{(double)v[0] / n:0.0} ／ {(double)v[1] / n:0.0}";

        private static Sum Run(AiSettings? a, AiSettings? b)
        {
            var sum = new Sum();
            for (var seed = 1; seed <= Seeds; seed++) { sum.Add(AppLab.Play(seed, new[] { a, b })); }
            return sum;
        }

        [Test]
        [Explicit("調整用")]
        public void 集計()
        {
            var ai = new AiSettings();
            foreach (var (name, a, b) in new[] { ("AI 対 素朴", ai, (AiSettings?)null), ("素朴 対 AI", (AiSettings?)null, ai), ("AI 対 AI", ai, ai) })
            {
                var sw = Stopwatch.StartNew();
                var s = Run(a, b);
                TestContext.Progress.WriteLine(
                    $"{name}: 勝ち {s.Wins0}-{s.Wins1} 引き分け {s.Draws} 滅亡 {s.Elim} 打ち切り {s.Forced} 都市 {Pair(s.Cities, Seeds)} 技術 {Pair(s.Techs, Seeds)} 探索 {Pair(s.Explored, Seeds)} " +
                    $"攻撃 {Pair(s.Attacks, Seeds)} 占領 {Pair(s.Captures, Seeds)} 撃破 {Pair(s.Kills, Seeds)} スコア {Pair(s.Score, Seeds)} 部隊 {Pair(s.Units, Seeds)} 軍の費用 {Pair(s.Military, Seeds)} " +
                    $"2 都市目 {Avg(s.SecondCity[0])} ／ {Avg(s.SecondCity[1])} 最初の戦闘 {Avg(s.FirstCombat)} 最初の占領 {Avg(s.FirstCapture)} {sw.ElapsedMilliseconds} ms");
            }
        }

        /// <summary>戦略の比較：各戦略を今の AI と座席を入れ替えて 20 シードずつ戦わせる（戦略から見た勝ち・引き分け・負け）。</summary>
        [Test]
        [Explicit("調整用")]
        public void 戦略の比較()
        {
            var baseline = new AiSettings();
            var strategies = new (string Name, AiSettings S)[]
            {
                ("経済特化", new AiSettings { ArmyPerCity = 0, AttackArmy = 12, AttackTurn = 200 }),
                ("早期軍事", new AiSettings { CityTarget = 2, ArmyPerCity = 3, AttackArmy = 2, AttackTurn = 6 }),
                ("拡張特化", new AiSettings { CityTarget = 7, ArmyPerCity = 1 }),
                ("防衛特化", new AiSettings { ArmyPerCity = 4, AttackArmy = 12, AttackTurn = 200 }),
                ("今の AI", baseline),
            };
            foreach (var (name, s) in strategies)
            {
                var first = Run(s, baseline);
                var second = Run(baseline, s);
                int win = first.Wins0 + second.Wins1, loss = first.Wins1 + second.Wins0, draw = first.Draws + second.Draws;
                int Mine(int[] v0, int[] v1) => v0[0] + v1[1];
                int Theirs(int[] v0, int[] v1) => v0[1] + v1[0];
                const int n = Seeds * 2;
                var combat = new List<int>(first.FirstCombat);
                combat.AddRange(second.FirstCombat);
                var capture = new List<int>(first.FirstCapture);
                capture.AddRange(second.FirstCapture);
                var second0 = new List<int>(first.SecondCity[0]);
                second0.AddRange(second.SecondCity[1]);
                TestContext.Progress.WriteLine(
                    $"{name}: 勝ち {win} 引き分け {draw} 負け {loss} 都市 {(double)Mine(first.Cities, second.Cities) / n:0.0}／{(double)Theirs(first.Cities, second.Cities) / n:0.0} " +
                    $"スコア差 {(double)(Mine(first.Score, second.Score) - Theirs(first.Score, second.Score)) / n:+0.0;-0.0} 部隊 {(double)Mine(first.Units, second.Units) / n:0.0} 軍の費用 {(double)Mine(first.Military, second.Military) / n:0} " +
                    $"占領 {Mine(first.Captures, second.Captures)}／{Theirs(first.Captures, second.Captures)} 滅亡 {first.Elim + second.Elim} 2 都市目 {Avg(second0)} 最初の戦闘 {Avg(combat)} 最初の占領 {Avg(capture)}");
            }
        }
    }
}
