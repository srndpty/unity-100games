using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "ORBITAL";
        public const string Subtitle = "軌道投入ミッション";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string ConfirmGuide = "←→ 選択　Enter 決定　Esc やめる";
        public const string FlightGuide =
            "←→ 姿勢　Shift/Ctrl スロットル　Space 推力　1/2/3 時間加速　P 予測線　R リトライ　Esc メニュー";

        /// <summary>失敗の理由は OS の文なので長さが分からない。項目を画面の外へ押し出さないように切る。</summary>
        public const int MaxReason = 160;

        /// <summary>読めないセーブがある間は「つづきから」を出さず、同じ場所で読み直せるようにする。</summary>
        public static string[] TitleItems(ExistingSave existing) => existing switch
        {
            ExistingSave.Valid => new[] { Continue, NewGame, HowTo },
            ExistingSave.Missing => new[] { NewGame, HowTo },
            _ => new[] { Reread, NewGame, HowTo },
        };

        public const string Continue = "つづきから";
        public const string NewGame = "最初から";
        public const string HowTo = "あそびかた";
        public const string Reread = "セーブを読み直す";

        /// <summary>読み直しに成功した後。続けて押しても「つづきから」が動かないよう、同じ場所に何もしない行を残す。</summary>
        public static string[] RereadItems => new[] { "読み直しました", Continue, NewGame, HowTo };

        public static string[] HowToItems => new[] { "戻る" };

        public static string[] PauseItems => new[] { "つづける", "保存する", "保存してタイトルへ", "保存せずにタイトルへ" };

        public static string[] UnsavedItems => new[] { "保存を再試行", "未保存の記録を破棄してタイトルへ" };

        public static string[] ResultItems => new[] { "もう一度", "タイトルへ" };

        /// <summary>再試行に成功した後。続けて押しても「もう一度」が動かないよう、同じ場所に何もしない行を残す。</summary>
        public static string[] ResavedItems => new[] { "保存しました", "もう一度", "タイトルへ" };

        /// <summary>確認の項目。最初に選ばれているのは「やめる」。</summary>
        public static string[] ConfirmItems(string yes) => new[] { "やめる", yes };

        // ---- 保存の案内 ----

        /// <summary>タイトル：読めないセーブがある。</summary>
        public static string CannotRead(ExistingSave existing, string reason) => existing switch
        {
            ExistingSave.Unreadable => $"セーブデータを読めません：{Short(reason)}\nファイルは残っています。「{Reread}」でもう一度試せます。",
            ExistingSave.Rejected => $"セーブデータを読めません：{Short(reason)}\n確かめるまで上書きしません。",
            _ => $"{Short(reason)}。\n確かめるまで新しいセーブを作りません。",
        };

        /// <summary>タイトル：無い・読めないと見ていたセーブが読めた。</summary>
        internal static string FoundOnTitle(SavedWorld saved) =>
            $"セーブデータが見つかりました（{Describe(saved)}）。「{Continue}」で再開できます。";

        /// <summary>発射台：守っているセーブがあるまま始めた。</summary>
        public const string HoldingFromStart = "既存のセーブを守るため、自動保存を保留します。Esc のメニューから保存できます。";

        /// <summary>達成したが、既存のセーブを守るために自動保存をしなかった。</summary>
        public static string AutosaveHeld(ExistingSave existing, string reason) => "自動保存を保留しました。" + existing switch
        {
            ExistingSave.Unreadable => $"既存のセーブを読めません：{Short(reason)}",
            ExistingSave.Rejected => $"既存のセーブが壊れています：{Short(reason)}",
            ExistingSave.Vanished => $"{Short(reason)}。",
            _ => "別のセーブが見つかりました。",
        };

        /// <summary>自動保存の保留：確かめて始めたセーブが、まだ残っている。</summary>
        public const string HeldByTheOldSave = "自動保存を保留しました。前のセーブが残っています。Esc のメニューから保存できます。";

        /// <summary>保存領域が想定外の例外を投げた。書けたかどうかは分からない。</summary>
        public const string SaveUnfinished = "保存を終えられませんでした。もう一度保存してください。";

        public static string SaveFailed(string reason) => $"保存できませんでした：{Short(reason)}";

        /// <summary>手動の保存：読めないセーブには、確かめても書かない（読めるようになるかもしれない）。</summary>
        public static string SaveBlocked(string reason) =>
            $"保存していません。既存のセーブを読めません：{Short(reason)}\nもう一度保存を選ぶと、読み直します。";

        /// <summary>確かめている間に、上書きする相手が変わった。</summary>
        public const string SaveChanged = "保存していません。確かめている間に、既存のセーブが変わりました。\nもう一度保存を選ぶと、改めて確かめます。";

        /// <summary>上書きの確認：失う物と保存する物。</summary>
        internal static string OverwriteQuestion(ExistingSave existing, string reason, SavedWorld? saved, SavedWorld current) =>
            existing switch
            {
                ExistingSave.Rejected => $"既存のセーブは壊れています：{Short(reason)}\n上書きすると、元のファイルは戻せません。",
                ExistingSave.Vanished => $"{Short(reason)}。\n今の進行で新しく作ります。",
                _ => $"今の進行とは別のセーブがあります。上書きすると戻せません。\n失うセーブ：{Describe(saved!)}",
            } + $"\n保存する進行：{Describe(current)}";

        /// <summary>「最初から」の確認：失う物と、失う時点。</summary>
        internal static string NewGameQuestion(SavedWorld saved) =>
            $"今あるセーブ：{Describe(saved)}\n最初から始めると、次の達成か保存で置き換わります。\n置き換えた後は戻せません。";

        /// <summary>「最初から」を確かめている間に、既存のセーブが変わった。</summary>
        public static string NewGameStopped(ExistingSave existing, string reason) => "始めていません。" + existing switch
        {
            ExistingSave.Unreadable => $"既存のセーブを読めません：{Short(reason)}",
            ExistingSave.Rejected => $"既存のセーブが壊れています：{Short(reason)}",
            ExistingSave.Missing => "確かめたセーブが見つからなくなりました。",
            _ => "確かめている間に、既存のセーブが変わりました。",
        } + "\nもう一度選ぶと、今のセーブを確かめます。";

        /// <summary>破棄の確認：失う物。</summary>
        internal static string DiscardQuestion(int unsavedRecords, SavedWorld current) =>
            "保存していない進行を捨てて、タイトルへ戻りますか？\n" +
            (unsavedRecords > 0 ? $"未保存の達成：{unsavedRecords} 件\n" : "") +
            $"今の進行：{Describe(current)}\n今あるセーブファイルは変えません。";

        public static string UnsavedRecords(int count) => $"未保存の達成が {count} 件あります。「保存する」で保存できます。";

        private static string Describe(SavedWorld world)
        {
            var cleared = 0;
            foreach (var record in world.Records)
            {
                cleared += record == null ? 0 : 1;
            }

            var progress = cleared == world.Records.Length ? "全ミッション達成"
                : $"達成 {cleared}/{world.Records.Length}、ミッション {world.Mission + 1} {(world.Ship.Tick == 0 ? "発射前" : "飛行中")}";
            return $"{progress}、合計飛行時間 {FlightTime(world.FlightTicks)}";
        }

        private static string Short(string reason)
        {
            var line = reason.Replace('\r', ' ').Replace('\n', ' ').TrimEnd('。');
            return line.Length <= MaxReason ? line : line.Substring(0, MaxReason) + "…";
        }

        public static string HowToBody(OrbitConfig config)
        {
            var lines = new System.Collections.Generic.List<string>
            {
                "Space で発進し、指定の軌道に入れてください。大気はありません。",
                "真上へ進むだけでは落ちます。高度を稼いだら横へ倒して速度を稼ぐのが鍵です。",
                "条件を満たした数値は緑色の「OK」に変わります。予測線を見ながら噴射を調整してください。",
                "",
            };
            for (var i = 0; i < config.MissionCount; i++)
            {
                lines.Add($"ミッション {i + 1}: {Missions.Name(i)}（{Missions.Condition(i)}）");
            }

            lines.Add("");
            lines.Add(FlightGuide);
            lines.Add("条件を満たした状態を5 秒間維持すると達成です。自動で 1 周したら Enter で進みます。");
            return string.Join("\n", lines);
        }

        public static string MissionLine(int mission) =>
            $"ミッション {mission + 1}  {Missions.Name(mission)}　{Missions.Condition(mission)}";

        public static string FlightTime(long ticks)
        {
            var seconds = ticks / 60;
            return $"{seconds / 60}:{seconds % 60:D2}";
        }
    }
}
