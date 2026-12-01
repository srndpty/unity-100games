using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 製品の設定として遊べるか（ビルド前の検証、061）。Core の検証は負例のテストのために届かない設定も通すので、ここで確かめる：
    /// 素直な操縦役が人と同じドラッグの意図で全てのシードの期限内に勝ち、送った建設が全て狙いどおりに受理される
    /// （拒否・取り違え・状態の変化・届かず・行方不明・保留が 0。届かずを許すのは一時停止を混ぜるテストだけ）。
    /// 発電所を建てない・住宅だけを塗る方針では勝てない（電力と働き口が意味を持つ）。
    /// </summary>
    public static class Playability
    {
        public static readonly IReadOnlyList<int> Seeds = Array.AsReadOnly(new[] { 1, 2, 3, 4, 5 });

        public static IReadOnlyList<string> Check(CityConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = new List<string>(config.Validate());
            if (errors.Count > 0) { return errors; }
            var rules = CityRules.Create(config);
            foreach (var seed in Seeds)
            {
                var (run, mayor) = PlayFlow(config, seed, MayorStrategy.Balanced);
                if (run.Result != CityOutcome.Won) { errors.Add($"シード {seed}：素直な操縦役が勝てません（{run.Result}、{run.Month} か月、人口 {run.Population}）"); }
                if (mayor.Failures.Count > 0) { errors.Add($"シード {seed}：操縦役の建設が期待どおりになりません（{mayor.Failures[0]}）"); }
                if (mayor.Pending || mayor.Sent != mayor.Accepted)
                {
                    errors.Add($"シード {seed}：送った建設 {mayor.Sent} のうち狙いどおりに受理されたのは {mayor.Accepted}（拒否 {mayor.Rejected}・取り違え {mayor.Mismatched}・状態の変化 {mayor.Changed}・届かず {mayor.Dropped}・行方不明 {mayor.Missing}・保留 {(mayor.Pending ? 1 : 0)}）");
                }
            }

            foreach (var strategy in new[] { MayorStrategy.NoPlant, MayorStrategy.ResidentialOnly })
            {
                foreach (var seed in Seeds)
                {
                    var run = Mayor.PlayCore(rules, seed, strategy);
                    if (run.Result == CityOutcome.Won) { errors.Add($"シード {seed}：{strategy} の方針でも勝てます（{run.WinMonth} か月）"); }
                }
            }

            return errors;
        }

        /// <summary>Flow を通して操縦役に 1 試合を最後まで遊ばせる（タイトルから）。</summary>
        public static (CityRun Run, Mayor Mayor) PlayFlow(CityConfig config, int seed, MayorStrategy strategy, int maxTicks = 200_000)
        {
            var flow = new CityFlow(config, seed);
            var mayor = new Mayor(strategy);
            for (var i = 0; i < maxTicks; i++)
            {
                foreach (var intent in mayor.Next(flow)) { flow.Enqueue(intent); }
                flow.StepTicks(1);
                if (flow.Screen == FlowScreen.Result)
                {
                    mayor.Verify(flow);
                    return (flow.Run!, mayor);
                }
            }

            throw new InvalidOperationException($"シード {seed}：{maxTicks} Tick で試合が終わりません");
        }
    }
}
