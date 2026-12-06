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
    /// 製品の設定が遊べるかの検証（ビルド前、061）。Core の検証は負例のテストのために勝てない設定も通すので、ここで確かめる。2 層で確かめる：
    /// <list type="bullet">
    /// <item>Core に直接（<see cref="Simulate"/>）：介入なしでどのシードでも 1 日が決着まで進み、住人が止まらず（行動のない Tick が続かない）
    /// 空回りもしない（<see cref="LogStats.Churning"/>）。介入なしでは負けるシードがある（介入しなくても勝てるなら、遊ぶ理由がない）。
    /// 介入ありの <see cref="Simulate"/> は、方針の命令を 1 Tick に住人の数まで Core に出す速い近似で、多数のシードの釣り合いの測定に使う。</item>
    /// <item>Flow を通して（<see cref="PlayWithCaretaker"/>）：実際の操縦役が人と同じ入力（1 回の判断で 1 つの命令、住人の選択、画面で捨てる入力）で
    /// どのシードでも勝ち、送った命令が全て記録で照合できて（<see cref="Caretaker.Clean"/>）、空回りしない。</item>
    /// </list>
    /// </summary>
    public static class Playability
    {
        /// <summary>ビルド前の検証で回すシード（調整に使ったシードとは分ける。071）。</summary>
        public static readonly int[] CheckSeeds = { 101, 102, 103, 104, 105, 106, 107, 108 };

        /// <summary>行動のない Tick がこれを超えて続いたら止まったとみなす。</summary>
        public const int MaxIdleGap = 1;

        /// <summary>
        /// 1 日を Core に直接出して進める。careful なら毎 Tick の始めに操縦役の方針で積む（住人ごとに 1 つまで）。
        /// 止まった（行動のない Tick が続いた）か空回りした（<see cref="LogStats.Churning"/>）ら stalled を立てる。
        /// </summary>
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

            stalled |= Churning(run);
            return new DayResult(seed, careful, run.Outcome, run.Stars, run.ZeroTicksTotal, run.NeedAverage, run.AllGoalsMet, commands, rejected, run.StateHash());
        }

        /// <summary>誰かの行動根拠ログが空回りを示す。</summary>
        public static bool Churning(LifeRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            for (var r = 0; r < run.ResidentCount; r++)
            {
                if (LogStats.Of(run.ResidentAt(r).Log).Churning) { return true; }
            }

            return false;
        }

        /// <summary>
        /// Flow を通して 1 日を通す：毎 Tick 操縦役が判断してから 1 Tick 進め、結果の画面に移ったら最後の命令まで照合する（071）。
        /// 撮影・テストと同じ経路。
        /// </summary>
        public static LifeFlow PlayWithCaretaker(LifeConfig config, int seed, Caretaker care)
        {
            if (care == null) { throw new ArgumentNullException(nameof(care)); }
            var flow = new LifeFlow(config, seed);
            flow.StartNew(seed);
            while (flow.Screen == FlowScreen.Playing)
            {
                care.Act(flow);
                flow.StepTicks(1);
            }

            care.Act(flow);
            care.Finish(flow);
            return flow;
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
                var care = new Caretaker();
                var run = PlayWithCaretaker(config, seed, care).Run!;
                var summary = $"シード {seed} 操縦役：{run.Outcome} 星 {run.Stars} 欲求 0 {run.ZeroTicksTotal} Tick 目標 {(run.AllGoalsMet ? "達成" : "未達")} 受理 {care.Accepted}";
                if (!care.Clean) { e.Add($"操縦役の命令が照合できない（{summary}：{string.Join(" / ", care.Failures)}{(care.Waiting ? " 照合待ちが残る" : "")}）"); }
                if (Churning(run)) { e.Add($"操縦役の日に住人が空回りする（{summary}）"); }
                if (run.Outcome != DayOutcome.Won) { e.Add($"操縦役が勝てない（{summary}）"); }
            }

            if (lostWithout == 0) { e.Add("介入しなくても全てのシードで勝てる（介入の効き目がない）"); }
            return e;
        }
    }
}
