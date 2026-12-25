using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using SaveText;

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

        public const string Continue = "つづきから";
        public const string NewWorld = "新しい世界";
        public const string HowTo = "あそびかた";
        public const string Reread = "セーブを読み直す";
        public const string Resume = "つづける";
        public const string Save = "保存する";
        public const string SaveAndTitle = "保存してタイトルへ";
        public const string KeepPlaying = "続けて遊ぶ";
        public const string ToTitle = "タイトルへ";
        public const string RetrySave = "保存をやり直す";
        public const string LeaveWithoutSaving = "保存せずにタイトルへ";
        public const string Cancel = "やめる";

        /// <summary>失敗の理由は OS の文なので長さが分からない。項目を画面の外へ押し出さないように切る。</summary>
        public const int MaxReason = 80;

        /// <summary>読めないセーブがある間は「つづきから」を出さず、同じ場所で読み直せるようにする。</summary>
        public static string[] TitleItems(ExistingSave existing) => existing switch
        {
            ExistingSave.Valid => new[] { Continue, NewWorld, HowTo },
            ExistingSave.Missing => new[] { NewWorld, HowTo },
            _ => new[] { Reread, NewWorld, HowTo },
        };

        public static string[] HowToItems => new[] { "戻る" };

        /// <summary>保存できていない間だけ、保存せずに離れる項目を下に足す（ほかの項目の並びは変えない）。</summary>
        public static string[] PauseItems(bool saveFailed) => saveFailed
            ? new[] { Resume, Save, SaveAndTitle, LeaveWithoutSaving }
            : new[] { Resume, Save, SaveAndTitle };

        public static string[] ResultItems(bool saveFailed) => saveFailed
            ? new[] { KeepPlaying, NewWorld, ToTitle, RetrySave, LeaveWithoutSaving }
            : new[] { KeepPlaying, NewWorld, ToTitle };

        /// <summary>確認の項目。最初に選ばれているのは「やめる」。</summary>
        public static string[] ConfirmItems(string yes) => new[] { Cancel, yes };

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

        // ---- 保存 ----

        public const string Saved = "保存しました。";
        public const string GoalAchieved = "目標をすべて達成しました。";
        public const string NoSave = "セーブデータがありません。";

        public static string ConfirmTitle(ConfirmKind kind) => kind switch
        {
            ConfirmKind.NewWorld => "新しい世界を始めますか？",
            ConfirmKind.Overwrite => "セーブを置き換えますか？",
            _ => "保存せずに戻りますか？",
        };

        /// <summary>タイトル：読めないセーブがある。</summary>
        public static string CannotRead(ExistingSave existing, string reason) => existing switch
        {
            ExistingSave.Unreadable => $"セーブを読めません：{Short(reason)}\nファイルは残っています。「{Reread}」でもう一度試せます。",
            ExistingSave.Rejected => $"セーブが壊れています：{Short(reason)}\n確かめるまで上書きしません。",
            _ => $"{Short(reason)}。\n確かめるまで新しいセーブを作りません。",
        };

        /// <summary>タイトル：無い・読めないと見ていたセーブが読めた。</summary>
        public static string FoundOnTitle(SandRun saved) => $"セーブが見つかりました（{Describe(saved)}）。\n「{Continue}」で再開できます。";

        /// <summary>タイトル：読み直したが、まだ読めない。</summary>
        public const string StillUnreadable = "読み直しましたが、まだ使えません。";

        /// <summary>「新しい世界」で確かめたセーブか、入れ替わっていた別のセーブを、まだ置き換えていない。</summary>
        public const string HeldForExistingSave = "保存を保留しています。既存のセーブを残しています。\nメニューで保存を選ぶと、確かめてから置き換えます。";

        /// <summary>既存のセーブを守るために書いていない。</summary>
        public static string Held(ExistingSave existing, string reason) => existing switch
        {
            ExistingSave.Unreadable => $"保存を保留しています。既存のセーブを読めません：{Short(reason)}",
            ExistingSave.Rejected => $"保存を保留しています。既存のセーブが壊れています：{Short(reason)}",
            ExistingSave.Vanished => $"保存を保留しています。{Short(reason)}",
            _ => "保存を保留しています。別のセーブが見つかりました",
        } + "\nメニューで保存を選ぶと、読み直して保存できます。";

        public static string SaveFailed(string reason) => $"保存できませんでした：{Short(reason)}";

        /// <summary>確かめている間に、置き換える相手が変わった。</summary>
        public const string SaveChanged = "保存していません。確かめている間に、既存のセーブが変わりました。\nもう一度保存を選ぶと、改めて確かめます。";

        /// <summary>新規開始の確認の前後に読み直したら、あるはずのセーブが変わっていた。</summary>
        public static string NewWorldStopped(ExistingSave existing, string reason) => existing == ExistingSave.Unreadable
            ? $"始めていません。既存のセーブを読めなくなりました：{Short(reason)}"
            : "始めていません。既存のセーブが変わりました。";

        /// <summary>保存領域を呼ぶ前に出しておく。例外で結果が分からないまま抜けたときにだけ残る。</summary>
        public const string SaveUnfinished = "保存を終えられませんでした。";

        /// <summary>同じく、読み込みの前に出しておく。</summary>
        public const string ReadUnfinished = "セーブを確かめられませんでした。";

        /// <summary>達成した Tick のうちに初期化した盤面を、保存できなかった。盤面はもうないので、後の保存では戻らない。</summary>
        public const string AchievementLost = "初期化する前に達成した盤面は、保存できずに失われました。";

        public const string LeftWithoutSaving = "保存せずに戻りました。";

        /// <summary>新規開始の確認：失うセーブ。</summary>
        public static string NewWorldQuestion(SandRun saved) =>
            $"セーブは 1 つだけです。新しい世界を保存すると、今のセーブは戻せません。\n失うセーブ：{Describe(saved)}\n新しい世界を保存するまでは、今のセーブが残ります。";

        /// <summary>上書きの確認：失う物と保存する物。</summary>
        public static string OverwriteQuestion(ExistingSave existing, string reason, SandRun? saved, SandRun current) => existing switch
        {
            ExistingSave.Rejected => $"既存のセーブは壊れています：{Short(reason)}\n置き換えると、元のファイルは戻せません。",
            ExistingSave.Vanished => $"{Short(reason)}。\n今の世界で新しく作ります。",
            _ => $"今の世界とは別のセーブがあります。置き換えると戻せません。\n失うセーブ：{Describe(saved!)}",
        } + $"\n保存する世界：{Describe(current)}";

        /// <summary>破棄の確認：最後に残っている所から後の、失う物。目標は、その後に達成したものだけを名前で示す。</summary>
        public static string LeaveQuestion(long ticks, long edited, GoalState goals) =>
            $"保存していない分は戻せません。\n失う分：{Seconds(ticks)}、編集 {Num(edited)} セル\n{LostGoals(goals)}今あるセーブファイルは変えません。";

        private static string LostGoals(GoalState goals)
        {
            var names = new List<string>();
            if (goals.WaterPooled) { names.Add("水をためる"); }
            if (goals.WoodBurned) { names.Add("木を燃やす"); }
            if (goals.SandPiled) { names.Add("砂山を積む"); }
            return names.Count == 0 ? string.Empty : $"失う目標の達成：{string.Join("・", names)}\n";
        }

        private static string Describe(SandRun run) =>
            $"{Seconds(run.World.Tick)}、編集 {Num(run.World.EditedCells)} セル、{(run.GoalTick >= 0 ? "目標達成" : "目標は途中")}";

        private static string Seconds(long ticks) => (ticks / 60.0).ToString("0.0", CultureInfo.InvariantCulture) + " 秒";

        private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Short(string reason)
        {
            var line = reason.Replace('\r', ' ').Replace('\n', ' ').TrimEnd('。');
            return line.Length <= MaxReason ? line : line.Substring(0, MaxReason) + "…";
        }

        private static string Mark(bool done) => done ? "✓" : "□";
    }
}
