using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 製品の設定が遊べるかの検証（ビルド前に使う）。Core の検証は状態の安全さだけを見るので、
    /// ここで操縦役 2 体を数シード走らせ、3 レシピとも出せて目標に届くことを確かめる（061）。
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
                    s.Step(a.Next(s), b.Next(s));
                    foreach (var ev in s.Events)
                    {
                        if (ev.Kind == ShiftEventKind.Served) { served[s.History[ev.Order].Recipe]++; }
                    }
                }

                if (!s.Succeeded) { e.Add($"シード {seed}：操縦役 2 体が目標 {s.TargetScore} に届かない（{s.Score}）"); }
                for (var r = 0; r < served.Length; r++)
                {
                    if (served[r] == 0) { e.Add($"シード {seed}：操縦役 2 体が {s.Book.RecipeName(r)} を出せない"); }
                }
            }

            return e;
        }
    }
}
