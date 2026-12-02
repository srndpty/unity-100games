using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 製品の設定として遊べるか（ビルド前の検証、061）。Core の検証は負例のテストのために遊びにくい設定も通すので、ここで確かめる：
    /// 3 本の操縦役が人と同じクリックとドラッグの意図で全てのシードを通し、送った編集が全て狙いどおりに受理される（拒否・取り違え・届かず・行方不明・保留が 0）。
    /// 3 本は最低の日数を生き延び、1 本よりも多く運んで長く生き延びる（路線の改善が効く）。何もしなければすぐ終わる。
    /// </summary>
    public static class Playability
    {
        public static readonly IReadOnlyList<int> Seeds = Array.AsReadOnly(new[] { 1, 2, 3, 4, 5 });

        /// <summary>3 本の操縦役が生き延びるべき日数（1 日目を 0 と数えた日。この日に入れば足りる）。</summary>
        public const int MinNetworkDays = 16;

        public static IReadOnlyList<string> Check(MetroConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var errors = new List<string>(config.Validate());
            if (errors.Count > 0) { return errors; }
            var rules = MetroRules.Create(config);
            foreach (var seed in Seeds)
            {
                var (run, pilot) = PlayFlow(config, seed, DispatchStrategy.Network);
                if (run.Day < MinNetworkDays) { errors.Add($"シード {seed}：3 本の操縦役が {MinNetworkDays + 1} 日目まで続きません（{run.Day + 1} 日目、{run.Delivered} 人）"); }
                if (pilot.Failures.Count > 0) { errors.Add($"シード {seed}：操縦役の編集が期待どおりになりません（{pilot.Failures[0]}）"); }
                if (pilot.Pending || pilot.Sent != pilot.Accepted || !pilot.Done)
                {
                    errors.Add($"シード {seed}：送った編集 {pilot.Sent} のうち狙いどおりに受理されたのは {pilot.Accepted}（拒否 {pilot.Rejected}・取り違え {pilot.Mismatched}・届かず {pilot.Dropped}・行方不明 {pilot.Missing}・保留 {(pilot.Pending ? 1 : 0)}・計画の残り {(pilot.Done ? 0 : 1)}）");
                }

                var single = Dispatcher.PlayCore(rules, seed, DispatchStrategy.OneLine);
                if (single.Delivered >= run.Delivered || single.Ticks >= run.Ticks)
                {
                    errors.Add($"シード {seed}：1 本（{single.Delivered} 人・{single.Ticks} Tick）が 3 本（{run.Delivered} 人・{run.Ticks} Tick）に及びます");
                }

                var idle = Dispatcher.PlayCore(rules, seed, DispatchStrategy.Idle);
                if (idle.Ticks >= single.Ticks) { errors.Add($"シード {seed}：何もしなくても 1 本と同じだけ続きます（{idle.Ticks} Tick）"); }
            }

            return errors;
        }

        /// <summary>Flow を通して操縦役に 1 試合を最後まで遊ばせる（タイトルから）。</summary>
        public static (MetroRun Run, Dispatcher Pilot) PlayFlow(MetroConfig config, int seed, DispatchStrategy strategy, int maxTicks = 1_000_000)
        {
            var flow = new MetroFlow(config, seed);
            var pilot = new Dispatcher(flow.Rules, strategy);
            for (var i = 0; i < maxTicks; i++)
            {
                foreach (var intent in pilot.Next(flow)) { flow.Enqueue(intent); }
                flow.StepTicks(1);
                if (flow.Screen == FlowScreen.Result)
                {
                    pilot.Verify(flow);
                    return (flow.Run!, pilot);
                }
            }

            throw new InvalidOperationException($"シード {seed}：{maxTicks} Tick で試合が終わりません");
        }
    }
}
