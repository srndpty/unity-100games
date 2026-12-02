using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>配置を Core に直接組んで、決着まで進めた結果。</summary>
    public readonly struct PlanResult
    {
        public PlanResult(Blueprints.Plan plan, FactoryOutcome outcome, long ticks, int stars, int rejected, Stage bottleneck)
        {
            Plan = plan;
            Outcome = outcome;
            Ticks = ticks;
            Stars = stars;
            Rejected = rejected;
            Bottleneck = bottleneck;
        }

        public Blueprints.Plan Plan { get; }
        public FactoryOutcome Outcome { get; }

        /// <summary>決着した Tick。</summary>
        public long Ticks { get; }
        public int Stars { get; }

        /// <summary>拒否された建設の命令の数。</summary>
        public int Rejected { get; }

        /// <summary>決着の時点のボトルネック。</summary>
        public Stage Bottleneck { get; }

        public override string ToString() => $"{Blueprints.NameOf(Plan)}：{Outcome} {Ticks} Tick 星 {Stars} 拒否 {Rejected} ボトルネック {FactoryFlow.StageName(Bottleneck)}";
    }

    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前、061）。Core の検証は負例のテストのために勝てない設定も通すので、ここで
    /// 「比を合わせた配置が全て受理されて勝つ」「鉄の精錬が 1 台・組立機が 1 台の配置はそれより遅い（ボトルネックがその工程）」「何もしなければ負ける」を確かめる。
    /// </summary>
    public static class Playability
    {
        /// <summary>配置を時間 0 で全て組み、決着まで進める。</summary>
        public static PlanResult Simulate(FactoryRules rules, Blueprints.Plan plan)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            var run = new FactoryRun(rules);
            var rejected = 0;
            foreach (var c in Blueprints.Commands(rules.Map, plan))
            {
                if (!run.Apply(c).Accepted) { rejected++; }
            }

            Stage? stage = null;
            while (run.Step())
            {
                // ボトルネックは、目標の半分を納めた時点で読む
                if (stage == null && run.Delivered * 2 >= rules.Target) { stage = run.Report().Bottleneck; }
            }

            stage ??= run.Report().Bottleneck;
            return new PlanResult(plan, run.Result, run.Ticks, run.Stars, rejected, stage.Value);
        }

        public static IReadOnlyList<string> Check(FactoryConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var e = new List<string>(config.Validate());
            if (e.Count > 0) { return e; }
            var rules = FactoryRules.Create(config);
            var balanced = Simulate(rules, Blueprints.Plan.Balanced);
            if (balanced.Rejected > 0) { e.Add($"比を合わせた配置が置けない（{balanced.Rejected} 件。地図か台数の上限を変えた？）"); }
            if (balanced.Outcome != FactoryOutcome.Won) { e.Add($"比を合わせた配置が勝てない（{balanced}）"); }
            else if (balanced.Stars < 3) { e.Add($"比を合わせた配置で星 3 に届かない（{balanced}）"); }
            foreach (var plan in new[] { Blueprints.Plan.IronShort, Blueprints.Plan.OneAssembler })
            {
                var r = Simulate(rules, plan);
                if (r.Outcome == FactoryOutcome.Won && r.Ticks <= balanced.Ticks) { e.Add($"{Blueprints.NameOf(plan)}の配置が比を合わせた配置より速い（{r} ／ {balanced}）"); }
                if (r.Outcome == FactoryOutcome.Won && r.Stars >= 3) { e.Add($"{Blueprints.NameOf(plan)}の配置で星 3 になる（{r}）"); }
            }

            var nothing = Simulate(rules, Blueprints.Plan.Nothing);
            if (nothing.Outcome != FactoryOutcome.TimeUp) { e.Add($"何もしなくても負けない（{nothing}）"); }
            return e;
        }
    }
}
