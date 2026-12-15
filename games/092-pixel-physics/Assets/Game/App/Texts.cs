using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。反応の説明は Core の反応表から作る。</summary>
    public static class Texts
    {
        public const string Title = "SANDLAB";
        public const string Subtitle = "砂と水と火の実験室";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide =
            "左ドラッグ 置く　右ドラッグ 消す　1〜5・ホイール 物質　Q/E ブラシ径　Space 時間停止　. 1コマ　C 初期化　Esc メニュー";

        public static string[] TitleItems(bool hasSave) => hasSave
            ? new[] { "つづきから", "新しい世界", "あそびかた" }
            : new[] { "新しい世界", "あそびかた" };

        public static string[] HowToItems => new[] { "戻る" };

        public static string[] PauseItems => new[] { "つづける", "保存する", "保存してタイトルへ" };

        public static string[] ResultItems => new[] { "続けて遊ぶ", "新しい世界", "タイトルへ" };

        public static string MaterialName(Material material) => material switch
        {
            Material.Sand => "砂",
            Material.Water => "水",
            Material.Fire => "火",
            Material.Wood => "木",
            Material.Stone => "石",
            _ => "消しゴム",
        };

        public static string HowToBody(SandConfig config)
        {
            var lines = new List<string>
            {
                "ブラシで物質を置いて、重力・流動・燃焼を眺める実験室です。",
                "砂は積もり、水は流れ、火は木に燃え移って寿命で消えます。",
                "",
                "反応表：",
            };
            foreach (var reaction in ReactionTable.All)
            {
                lines.Add($"・{reaction.Description}");
            }

            lines.Add("");
            lines.Add("目標（3つ達成で結果画面）：");
            foreach (var line in GoalLines(new GoalState(false, false, false), config))
            {
                lines.Add(line);
            }

            lines.Add("");
            lines.Add(PlayGuide);
            lines.Add("保存は1スロット。世界全体を保存します。");
            return string.Join("\n", lines);
        }

        public static string[] GoalLines(GoalState goal, SandConfig config) => new[]
        {
            $"{Mark(goal.WaterPooled)} 水を {config.WaterGoalCount} セルためる",
            $"{Mark(goal.WoodBurned)} 初めの木と同じ数の木を燃やす",
            $"{Mark(goal.SandPiled)} 砂山を高さ {config.SandGoalHeight} まで積む",
        };

        public static string[] ResultLines(SandRun run)
        {
            var seconds = run.GoalTick >= 0 ? run.GoalTick / 60 : run.World.Tick / 60;
            return new[]
            {
                "目標をすべて達成しました。",
                $"時間 {seconds / 60}:{seconds % 60:D2}",
                $"編集したセル {run.World.EditedCells}",
                $"シード {run.World.Seed}",
            };
        }

        private static string Mark(bool done) => done ? "✓" : "□";
    }
}
