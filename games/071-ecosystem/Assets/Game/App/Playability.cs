using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 製品の設定で遊べるかの検証（ビルド前とテストで使う、061）。Core の検証は境界のテストのために遊べない設定も通すので、ここで別に確かめる。
    /// 1. 介入なしで、草食と肉食の増減の波（増えて半分以下に減る）が見え、絶滅して負けるシードもある（周期・絶滅が観察できる）。
    /// 2. 操縦役が、人と同じ入力で介入して大半のシードで期限まで共存させ、全ての介入が狙いどおりに受理される（勝てる）。
    /// </summary>
    public static class Playability
    {
        public const int Seeds = 8;

        /// <summary>操縦役が勝つべきシードの数。</summary>
        public const int RangerWins = 6;

        public static IReadOnlyList<string> Check(EcoConfig config)
        {
            var e = new List<string>();
            e.AddRange(config.Validate());
            if (e.Count > 0) { return e; }

            var swings = 0;
            var losses = 0;
            var wins = 0;
            for (var seed = 1; seed <= Seeds; seed++)
            {
                var passive = new EcoFlow(config, 0);
                passive.StartNew(EcoSetup.Default(config, seed));
                RunToEnd(passive, new Ranger { Passive = true });
                var eco = passive.Eco!;
                if (Swings(eco, Species.Herbivore) && Swings(eco, Species.Carnivore)) { swings++; }
                if (eco.Outcome == Outcome.Lost) { losses++; }

                var flow = new EcoFlow(config, 0);
                flow.StartNew(EcoSetup.Default(config, seed));
                var ranger = new Ranger();
                RunToEnd(flow, ranger);
                if (!ranger.Clean) { e.Add($"シード {seed}：操縦役の介入が狙いどおりに受理されなかった（{string.Join(" / ", ranger.Failures)}）"); }
                if (flow.Eco!.Outcome == Outcome.Won) { wins++; }
            }

            if (swings < Seeds / 2) { e.Add($"介入なしで草食と肉食の増減の波が見えるシードが少ない（{swings}/{Seeds}）"); }
            if (losses == 0) { e.Add($"介入なしで絶滅するシードがない（{Seeds} シードとも共存）"); }
            if (wins < RangerWins) { e.Add($"操縦役の勝ちが少ない（{wins}/{Seeds}、{RangerWins} 以上が要る）"); }
            return e;
        }

        /// <summary>今の試合を操縦役で終わりまで進める（1 Tick ごとに判断し、最後の Tick に送った介入も照合する、069）。</summary>
        public static void RunToEnd(EcoFlow flow, Ranger ranger)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (ranger == null) { throw new ArgumentNullException(nameof(ranger)); }
            var serial = flow.Serial;
            while (flow.Screen == FlowScreen.Playing && flow.Serial == serial)
            {
                ranger.Act(flow);
                flow.FlushIntents();
                flow.StepTicks(1);
            }

            ranger.Act(flow);
        }

        /// <summary>
        /// 増減の波が見えたか：系列の最大が開始の 1.5 倍以上で、最大の後に最大の半分以下まで減った。
        /// </summary>
        public static bool Swings(Ecosystem eco, Species species)
        {
            if (eco == null) { throw new ArgumentNullException(nameof(eco)); }
            var samples = eco.Log.Samples;
            var start = samples[0].CountOf(species);
            var max = 0;
            var maxAt = 0;
            for (var i = 0; i < samples.Count; i++)
            {
                var v = samples[i].CountOf(species);
                if (v > max)
                {
                    max = v;
                    maxAt = i;
                }
            }

            if (max * 2 < start * 3) { return false; }
            for (var i = maxAt; i < samples.Count; i++)
            {
                if (samples[i].CountOf(species) * 2 <= max) { return true; }
            }

            return false;
        }
    }
}
