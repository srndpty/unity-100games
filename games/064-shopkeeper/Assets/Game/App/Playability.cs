using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前に使う）。Core の検証は状態の安全さだけを見るので、
    /// ここで操縦役（相場の方針）に数シードの 7 日を通させて目標に届くこと・送ったクリックが全て期待どおりに実行されることを確かめ、
    /// 強気一辺倒・投げ売りの方針では届かないこと（値付けと交渉に意味があること）も確かめる（061）。
    /// </summary>
    public static class Playability
    {
        public static IReadOnlyList<int> Seeds { get; } = Array.AsReadOnly(new[] { 1, 2, 3 });

        /// <summary>1 試合の上限の Tick（7 日 × 12 人 × 数百 Tick を大きく上回る）。</summary>
        public const int MaxTicks = 200_000;

        public static IReadOnlyList<string> Check(ShopConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            var e = new List<string>();
            var errors = config.Validate();
            if (errors.Count > 0)
            {
                e.AddRange(errors);
                return e;
            }

            foreach (var seed in Seeds)
            {
                var fair = Play(config, seed, Strategy.Fair());
                e.AddRange(Executed(fair, seed));
                if (!fair.Run.Succeeded) { e.Add($"シード {seed}：相場の操縦役が目標 {fair.Run.Rules.GoalProfit} に届かない（利益 {fair.Run.Profit}）"); }
                foreach (var other in new[] { Strategy.Greedy(), Strategy.Cheap() })
                {
                    // 比べる方針も意図どおりに実行されたことが前提（操縦の失敗で弱く見えるのを除く、P2-8）
                    var r = Play(config, seed, other);
                    e.AddRange(Executed(r, seed));
                    if (r.Run.Succeeded) { e.Add($"シード {seed}：{other.Name}の操縦役でも目標に届く（利益 {r.Run.Profit}）。値付けと交渉に意味がない"); }
                }
            }

            return e;
        }

        /// <summary>操縦役の通しが意図どおりに実行されたか（全ての方針に共通の受け入れ条件）。問題がなければ空。</summary>
        public static IReadOnlyList<string> Executed(PlayResult r, int seed)
        {
            if (r == null) { throw new ArgumentNullException(nameof(r)); }
            var e = new List<string>();
            var name = r.Merchant.Strategy.Name;
            if (r.Failures.Count > 0) { e.Add($"シード {seed}：{name}の操縦役のクリックが期待どおりにならない（{r.Failures[0]} ほか {r.Failures.Count - 1} 件）"); }
            if (r.Merchant.Pending) { e.Add($"シード {seed}：{name}の操縦役の最後のクリックが確かめられない"); }
            if (r.Merchant.Sent != r.Merchant.Verified) { e.Add($"シード {seed}：{name}の操縦役が送った {r.Merchant.Sent} 件のうち {r.Merchant.Verified} 件しか確かめられない"); }
            if (!r.Run.Finished) { e.Add($"シード {seed}：{name}の操縦役の試合が終わらない"); }
            return e;
        }

        /// <summary>操縦役で 7 日を通す（Flow を通してクリックを送る）。</summary>
        public static PlayResult Play(ShopConfig config, int seed, Strategy strategy, Action<ShopFlow>? eachTick = null)
        {
            var merchant = new Merchant(strategy);
            var flow = new ShopFlow(config, new MemorySaveStore(), seed, new FlowSettings { EnterTicks = 1, LeaveTicks = 1 });
            flow.StartNew();
            var run = flow.Run!;
            for (int t = 0; t < MaxTicks && flow.Screen != FlowScreen.Result; t++)
            {
                foreach (var intent in merchant.Next(flow)) { flow.Enqueue(intent); }
                flow.StepTicks(1);
                eachTick?.Invoke(flow);
            }

            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException($"操縦役が {MaxTicks} Tick で 7 日を終えない（{flow.Screen}・{run.Day} 日目）"); }
            merchant.Verify(flow);
            return new PlayResult(run, merchant.Failures, merchant);
        }
    }

    /// <summary>操縦役の通しの結果。</summary>
    public sealed class PlayResult
    {
        public PlayResult(ShopRun run, IReadOnlyList<string> failures, Merchant merchant)
        {
            Run = run;
            Failures = failures;
            Merchant = merchant;
        }

        public ShopRun Run { get; }

        public IReadOnlyList<string> Failures { get; }

        public Merchant Merchant { get; }
    }
}
