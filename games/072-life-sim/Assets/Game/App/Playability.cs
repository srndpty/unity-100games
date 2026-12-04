using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>1 日を Core に直接出して進めた結果。</summary>
    public readonly struct DayResult
    {
        public DayResult(int seed, bool careful, DayOutcome outcome, int stars, int zeroTicks, int needAverage, bool goalsMet, int commands, int rejected, uint hash)
        {
            Seed = seed;
            Careful = careful;
            Outcome = outcome;
            Stars = stars;
            ZeroTicks = zeroTicks;
            NeedAverage = needAverage;
            GoalsMet = goalsMet;
            Commands = commands;
            Rejected = rejected;
            Hash = hash;
        }

        public int Seed { get; }

        /// <summary>操縦役の方針で介入したか。</summary>
        public bool Careful { get; }
        public DayOutcome Outcome { get; }
        public int Stars { get; }
        public int ZeroTicks { get; }
        public int NeedAverage { get; }
        public bool GoalsMet { get; }

        /// <summary>出した命令の数と、そのうち拒否された数。</summary>
        public int Commands { get; }
        public int Rejected { get; }
        public uint Hash { get; }

        public override string ToString() =>
            $"シード {Seed}{(Careful ? " 介入" : " 介入なし")}：{Outcome} 星 {Stars} 欲求 0 {ZeroTicks} Tick 平均 {NeedAverage} 目標 {(GoalsMet ? "達成" : "未達")} 命令 {Commands}（拒否 {Rejected}）";
    }

    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前、061）。Core の検証は負例のテストのために勝てない設定も通すので、ここで確かめる。
    /// <list type="bullet">
    /// <item>介入なし：どのシードでも 1 日が決着まで進み、住人が止まらない（行動のない Tick が続かない）。</item>
    /// <item>操縦役の方針で介入：命令が全て受理され、どのシードでも勝つ。</item>
    /// <item>介入の効き目：介入なしでは負けるシードがある（介入しなくても勝てるなら、遊ぶ理由がない）。</item>
    /// </list>
    /// </summary>
    public static class Playability
    {
        /// <summary>ビルド前の検証で回すシード（調整に使ったシードとは分ける。071）。</summary>
        public static readonly int[] CheckSeeds = { 101, 102, 103, 104, 105, 106, 107, 108 };

        /// <summary>行動のない Tick がこれを超えて続いたら止まったとみなす。</summary>
        public const int MaxIdleGap = 1;

        /// <summary>1 日を進める。careful なら毎 Tick の始めに操縦役の方針で積む。止まった（行動のない Tick が続いた）ら stalled を立てる。</summary>
        public static DayResult Simulate(LifeRules rules, int seed, bool careful, out bool stalled)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var run = new LifeRun(rules, seed);
            var commands = 0;
            var rejected = 0;
            var gaps = new int[run.ResidentCount];
            stalled = false;
            while (!run.Finished)
            {
                if (careful)
                {
                    for (var r = 0; r < run.ResidentCount; r++)
                    {
                        if (CarePlan.Next(run, r) is not { } command) { continue; }
                        commands++;
                        if (run.Apply(command) != Refusal.None) { rejected++; }
                    }
                }

                run.Step();
                for (var r = 0; r < run.ResidentCount; r++)
                {
                    gaps[r] = run.ResidentAt(r).HasActivity ? 0 : gaps[r] + 1;
                    stalled |= gaps[r] > MaxIdleGap;
                }
            }

            return new DayResult(seed, careful, run.Outcome, run.Stars, run.ZeroTicksTotal, run.NeedAverage, run.AllGoalsMet, commands, rejected, run.StateHash());
        }

        public static IReadOnlyList<string> Check(LifeConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var e = new List<string>(config.Validate());
            if (e.Count > 0) { return e; }
            var rules = LifeRules.Create(config);
            var lostWithout = 0;
            foreach (var seed in CheckSeeds)
            {
                var plain = Simulate(rules, seed, careful: false, out var stalled);
                if (stalled) { e.Add($"介入なしで住人が止まる（{plain}）"); }
                if (plain.Outcome != DayOutcome.Won) { lostWithout++; }
                var care = Simulate(rules, seed, careful: true, out var careStalled);
                if (careStalled) { e.Add($"介入ありで住人が止まる（{care}）"); }
                if (care.Rejected > 0) { e.Add($"操縦役の命令が拒否される（{care}）"); }
                if (care.Outcome != DayOutcome.Won) { e.Add($"操縦役が勝てない（{care}）"); }
            }

            if (lostWithout == 0) { e.Add("介入しなくても全てのシードで勝てる（介入の効き目がない）"); }
            return e;
        }
    }
}
