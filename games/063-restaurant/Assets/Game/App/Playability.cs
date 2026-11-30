using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前に使う）。Core の検証は状態の安全さだけを見るので、
    /// ここで操縦役に数シードの 1 日を通させ、目標に届くこと・予約が全て期待どおりに受理されること・
    /// 昼の山に行列ができること（混雑でサービス待ちが起きる）を確かめる（061）。
    /// </summary>
    public static class Playability
    {
        public static IReadOnlyList<int> Seeds { get; } = Array.AsReadOnly(new[] { 1, 2, 3 });

        public static IReadOnlyList<string> CheckByHostess(DinerConfig config)
        {
            var e = new List<string>();
            var errors = config.Validate(DinerLayout.Default());
            if (errors.Count > 0)
            {
                e.AddRange(errors);
                return e;
            }

            foreach (var seed in Seeds)
            {
                var hostess = new Hostess();
                var flow = new DinerFlow(config, seed, new FlowSettings { ClosingTicks = 1 });
                flow.StartNew();
                var day = flow.Day!;
                var maxQueue = 0;
                while (flow.Screen == FlowScreen.Service)
                {
                    foreach (var intent in hostess.Next(flow)) { flow.Enqueue(intent); }
                    flow.StepTicks(1);
                    if (day.Queue.Count > maxQueue) { maxQueue = day.Queue.Count; }
                }

                // 最後の Tick に送った予約も照合してから判定する
                hostess.Verify(flow);
                if (hostess.Pending) { e.Add($"シード {seed}：操縦役の最後の予約の結果が確かめられない"); }
                if (!day.Succeeded) { e.Add($"シード {seed}：操縦役が目標 {day.TargetSales} に届かない（{day.Sales}）"); }
                if (hostess.Failures.Count > 0) { e.Add($"シード {seed}：操縦役の予約が期待どおりにならない（{hostess.Failures[0]} ほか {hostess.Failures.Count - 1} 件）"); }
                if (maxQueue < 2) { e.Add($"シード {seed}：行列が 2 組以上にならない（最大 {maxQueue}）"); }
            }

            return e;
        }
    }
}
