using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前に使う）。Core の検証は状態の安全さだけを見るので、
    /// ここで予定表を共有する操縦役 2 体を数シード走らせ、3 レシピとも出せて目標に届くこと・押下が全て期待どおりなこと・
    /// 予定表が壊れないことを確かめる（061）。これは「設定で目標に届く」ことの保証で、予定表を共有しない相方（人）との協調は
    /// App のテスト（CoopTests）が確かめる。
    /// </summary>
    public static class Playability
    {
        public static readonly int[] Seeds = { 1, 2, 3 };

        public static IReadOnlyList<string> CheckByBots(ShiftConfig config)
        {
            var e = new List<string>();
            var errors = config.Validate();
            if (errors.Count > 0)
            {
                e.AddRange(errors);
                return e;
            }

            foreach (var seed in Seeds)
            {
                var s = Shift.Create(config, seed);
                var brigade = new Brigade();
                var a = new ChefBot(0, brigade);
                var b = new ChefBot(1, brigade);
                var served = new int[s.Book.RecipeCount];
                while (!s.IsOver)
                {
                    var x = a.Next(s);
                    var y = b.Next(s);

                    // 2 体が判断した後の予定表（出した注文は次の判断で消える）
                    var violation = brigade.Violation(s);
                    if (violation != null) { e.Add($"シード {seed}：Tick {s.Tick} の予定表が壊れている（{violation}）"); }
                    s.Step(x, y);
                    foreach (var ev in s.Events)
                    {
                        if (ev.Kind == ShiftEventKind.Served) { served[s.History[ev.Order].Recipe]++; }
                    }
                }

                if (!s.Succeeded) { e.Add($"シード {seed}：操縦役 2 体が目標 {s.TargetScore} に届かない（{s.Score}）"); }
                foreach (var bot in new[] { a, b })
                {
                    bot.Next(s);
                    if (bot.Failures.Count > 0) { e.Add($"シード {seed}：操縦役 {bot.Chef + 1}P の押下が期待どおりにならない（{bot.Failures[0]} ほか {bot.Failures.Count - 1} 件）"); }
                }

                for (var r = 0; r < served.Length; r++)
                {
                    if (served[r] == 0) { e.Add($"シード {seed}：操縦役 2 体が {s.Book.RecipeName(r)} を出せない"); }
                }
            }

            return e;
        }
    }
}
