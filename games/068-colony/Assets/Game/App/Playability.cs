using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>計画を Core に直接出して、決着まで進めた結果。</summary>
    public readonly struct PlanResult
    {
        public PlanResult(Plans.Plan plan, int seed, ColonyOutcome outcome, long ticks, int alive, int stars, int rejected, long firstCollapse,
            long meals, long crops, int starvingInterrupts, int harvests, int cooked, int mealsEaten, uint hash)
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
            Harvests = harvests;
            Cooked = cooked;
            MealsEaten = mealsEaten;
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

        /// <summary>収穫・調理・食事を食べた回数（食料の連鎖が働いたか）。</summary>
        public int Harvests { get; }
        public int Cooked { get; }
        public int MealsEaten { get; }

        public uint Hash { get; }

        public override string ToString() =>
            $"{Plans.NameOf(Plan)} シード {Seed}：{Outcome} {Ticks} Tick 生存 {Alive} 星 {Stars} 拒否 {Rejected} 最初に倒れた {FirstCollapse} 食事 {Meals} 作物 {Crops} 飢餓の中断 {StarvingInterrupts} 収穫 {Harvests} 調理 {Cooked} 食事 {MealsEaten}";
    }

    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前、061）。Core の検証は負例のテストのために勝てない設定も通すので、ここで確かめる。
    /// <list type="bullet">
    /// <item>素直な計画：全て受理され、どのシードでも全員が 7 日を生き延びて星 3。収穫・調理・食事が実際に起きる。</item>
    /// <item>畑なし：全て受理され（畑を省いた以外の指示は通る）、誰かが倒れる。</item>
    /// <item>調理台なし：全て受理され、調理は 0 回。生の作物は飢餓のときだけ食べるので、素直な計画より飢餓で仕事を中断する回数が多い。</item>
    /// <item>何もしない：負ける。</item>
    /// </list>
    /// 負例が狙いどおりの理由（その設備がないこと）で失敗したと言えるよう、指示が全て受理されたことも確かめる（067）。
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
            var l = run.Ledger;
            return new PlanResult(plan, seed, run.Result, run.Tick, run.AliveCount, stars, rejected, firstCollapse, meals, crops, starving,
                l.Harvests, l.MealsCooked, l.MealsEaten, run.StateHash());
        }

        public static IReadOnlyList<string> Check(ColonyConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var e = new List<string>(config.Validate());
            if (e.Count > 0) { return e; }
            var rules = ColonyRules.Create(config);
            PlanResult first = default;
            foreach (var seed in CheckSeeds)
            {
                var r = Simulate(rules, Plans.Plan.Straight, seed);
                if (seed == CheckSeeds[0]) { first = r; }
                if (r.Rejected > 0) { e.Add($"素直な計画が置けない（{r.Rejected} 件。地図を変えた？）"); }
                if (r.Outcome != ColonyOutcome.Won || r.Alive < ColonyConfig.ColonistCount) { e.Add($"素直な計画で全員が生き延びない（{r}）"); }
                else if (r.Stars < 3) { e.Add($"素直な計画で星 3 に届かない（{r}）"); }
                if (r.Harvests == 0 || r.Cooked == 0 || r.MealsEaten == 0) { e.Add($"素直な計画で食料の連鎖（収穫 → 調理 → 食事）が働かない（{r}）"); }
            }

            var noField = Simulate(rules, Plans.Plan.NoField, CheckSeeds[0]);
            if (noField.Rejected > 0) { e.Add($"畑なしの計画が置けない（{noField.Rejected} 件）"); }
            if (noField.FirstCollapse < 0) { e.Add($"畑がなくても誰も倒れない（{noField}）"); }
            var noStove = Simulate(rules, Plans.Plan.NoStove, CheckSeeds[0]);
            if (noStove.Rejected > 0) { e.Add($"調理台なしの計画が置けない（{noStove.Rejected} 件）"); }
            if (noStove.Cooked != 0) { e.Add($"調理台がないのに調理した（{noStove}）"); }
            if (noStove.StarvingInterrupts <= first.StarvingInterrupts)
            {
                e.Add($"調理台があっても飢餓で中断する回数が減らない（調理台なし {noStove.StarvingInterrupts}・素直 {first.StarvingInterrupts}）");
            }

            var nothing = Simulate(rules, Plans.Plan.Nothing, CheckSeeds[0]);
            if (nothing.Outcome != ColonyOutcome.Lost) { e.Add($"何もしなくても負けない（{nothing}）"); }
            return e;
        }
    }
}
