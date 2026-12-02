using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>配置を Core に直接組んで、決着まで進めた結果。</summary>
    public readonly struct PlanResult
    {
        public PlanResult(Blueprints.Plan plan, FactoryOutcome outcome, long ticks, int stars, int rejected, Stage? bottleneck, BottleneckReason reason)
        {
            Reason = reason;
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

        /// <summary>目標の半分を納めた時点（届かなければ決着の時点）のボトルネック（名指ししないときは null）。</summary>
        public Stage? Bottleneck { get; }

        /// <summary><see cref="Bottleneck"/> と同じ時点の判定の理由。</summary>
        public BottleneckReason Reason { get; }

        public override string ToString() => $"{Blueprints.NameOf(Plan)}：{Outcome} {Ticks} Tick 星 {Stars} 拒否 {Rejected} ボトルネック "
            + (Bottleneck is { } b ? FactoryFlow.StageName(b) : "なし") + $"（{Reason}）";
    }

    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前、061）。Core の検証は負例のテストのために勝てない設定も通すので、ここで
    /// 「比を合わせた配置が全て受理されて星 3 で勝つ」「鉄の精錬が 1 台・組立機が 1 台の配置も全て受理され、ボトルネックが能力の足りない
    /// その工程（<see cref="BottleneckReason.CapacityLimited"/>）になり、勝っても比を合わせた配置より遅く星 3 に届かない」「何もしなければ負ける」を確かめる。
    /// ボトルネックを見つけて台数を合わせるのがこの作品の中心なので、勝敗と時間だけでなく、比較の配置で狙った工程が律速になることまで見る。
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

            FactoryReport? report = null;
            while (run.Step())
            {
                // ボトルネックは、目標の半分を納めた時点で読む
                if (report == null && run.Delivered * 2 >= rules.Target) { report = run.Report(); }
            }

            report ??= run.Report();
            return new PlanResult(plan, run.Result, run.Ticks, run.Stars, rejected, report.Bottleneck, report.Reason);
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
            foreach (var (plan, stage) in new[] { (Blueprints.Plan.IronShort, Stage.SmeltIron), (Blueprints.Plan.OneAssembler, Stage.Assemble) })
            {
                var r = Simulate(rules, plan);
                if (r.Rejected > 0) { e.Add($"{Blueprints.NameOf(plan)}の配置が置けない（{r.Rejected} 件）"); }
                if (r.Reason != BottleneckReason.CapacityLimited || r.Bottleneck != stage)
                {
                    e.Add($"{Blueprints.NameOf(plan)}の配置のボトルネックが{FactoryFlow.StageName(stage)}にならない（{r}）");
                }

                if (r.Outcome == FactoryOutcome.Won && r.Ticks <= balanced.Ticks) { e.Add($"{Blueprints.NameOf(plan)}の配置が比を合わせた配置より速い（{r} ／ {balanced}）"); }
                if (r.Outcome == FactoryOutcome.Won && r.Stars >= 3) { e.Add($"{Blueprints.NameOf(plan)}の配置で星 3 になる（{r}）"); }
            }

            var nothing = Simulate(rules, Blueprints.Plan.Nothing);
            if (nothing.Outcome != FactoryOutcome.TimeUp) { e.Add($"何もしなくても負けない（{nothing}）"); }
            return e;
        }
    }
}
