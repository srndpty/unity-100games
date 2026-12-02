using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>計画を Core に直接出して、決着まで進めた結果。</summary>
    public readonly struct PlanResult
    {
        public PlanResult(Plans.Plan plan, int seed, ColonyOutcome outcome, long ticks, int alive, int stars, int rejected, long firstCollapse,
            long meals, long crops, int starvingInterrupts, uint hash)
        {
            Plan = plan;
            Seed = seed;
            Outcome = outcome;
            Ticks = ticks;
            Alive = alive;
            Stars = stars;
            Rejected = rejected;
            FirstCollapse = firstCollapse;
            Meals = meals;
            Crops = crops;
            StarvingInterrupts = starvingInterrupts;
            Hash = hash;
        }

        public Plans.Plan Plan { get; }
        public int Seed { get; }
        public ColonyOutcome Outcome { get; }

        /// <summary>決着した Tick。</summary>
        public long Ticks { get; }
        public int Alive { get; }

        /// <summary>勝ったときの星（負けは 0）。</summary>
        public int Stars { get; }

        /// <summary>拒否された指示の数。</summary>
        public int Rejected { get; }

        /// <summary>最初に誰かが倒れた Tick（誰も倒れなければ −1）。</summary>
        public long FirstCollapse { get; }

        /// <summary>決着の時点の食事・作物の備蓄。</summary>
        public long Meals { get; }
        public long Crops { get; }

        /// <summary>飢餓で仕事を中断した回数。</summary>
        public int StarvingInterrupts { get; }

        public uint Hash { get; }

        public override string ToString() =>
            $"{Plans.NameOf(Plan)} シード {Seed}：{Outcome} {Ticks} Tick 生存 {Alive} 星 {Stars} 拒否 {Rejected} 最初に倒れた {FirstCollapse} 食事 {Meals} 作物 {Crops} 飢餓の中断 {StarvingInterrupts}";
    }

    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前、061）。Core の検証は負例のテストのために勝てない設定も通すので、ここで
    /// 「素直な計画が全て受理されて、どのシードでも 7 日を生き延びる」「畑なしでは誰かが倒れる」「何もしなければ全員倒れる」を確かめる。
    /// 食料の連鎖（畑 → 調理）と欲求の切り替えがこの作品の中心なので、勝つことだけでなく、畑を作らなければ飢えることまで見る。
    /// </summary>
    public static class Playability
    {
        /// <summary>ビルド前の検証で回すシード。</summary>
        public static readonly int[] CheckSeeds = { 1, 2, 3, 4, 5 };

        /// <summary>計画を時刻どおりに出し、決着まで進める。</summary>
        public static PlanResult Simulate(ColonyRules rules, Plans.Plan plan, int seed)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var run = new ColonyRun(rules, seed);
            var orders = Plans.Orders(rules.Map, plan);
            var next = 0;
            var rejected = 0;
            long firstCollapse = -1;
            var starving = 0;
            while (!run.Finished)
            {
                while (next < orders.Count && orders[next].Tick <= run.Tick)
                {
                    if (!run.Apply(orders[next].Command).Accepted) { rejected++; }
                    next++;
                }

                run.Step();
                foreach (var e in run.Events)
                {
                    if (e.Kind == ColonyEventKind.Collapsed && firstCollapse < 0) { firstCollapse = run.Tick; }
                    if (e.Kind == ColonyEventKind.Interrupted && e.Value == (int)ReasonKind.StarvingInterrupt) { starving++; }
                }
            }

            var meals = run.Stock(ItemKind.Meal);
            var crops = run.Stock(ItemKind.Crop);
            var stars = run.Result == ColonyOutcome.Won ? rules.StarsFor(run.AliveCount, (int)meals, (int)crops) : 0;
            return new PlanResult(plan, seed, run.Result, run.Tick, run.AliveCount, stars, rejected, firstCollapse, meals, crops, starving, run.StateHash());
        }

        public static IReadOnlyList<string> Check(ColonyConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var e = new List<string>(config.Validate());
            if (e.Count > 0) { return e; }
            var rules = ColonyRules.Create(config);
            foreach (var seed in CheckSeeds)
            {
                var r = Simulate(rules, Plans.Plan.Straight, seed);
                if (r.Rejected > 0) { e.Add($"素直な計画が置けない（{r.Rejected} 件。地図を変えた？）"); }
                if (r.Outcome != ColonyOutcome.Won || r.Alive < ColonyConfig.ColonistCount) { e.Add($"素直な計画で全員が生き延びない（{r}）"); }
            }

            var noField = Simulate(rules, Plans.Plan.NoField, CheckSeeds[0]);
            if (noField.FirstCollapse < 0) { e.Add($"畑がなくても誰も倒れない（{noField}）"); }
            var nothing = Simulate(rules, Plans.Plan.Nothing, CheckSeeds[0]);
            if (nothing.Outcome != ColonyOutcome.Lost) { e.Add($"何もしなくても負けない（{nothing}）"); }
            return e;
        }
    }
}
