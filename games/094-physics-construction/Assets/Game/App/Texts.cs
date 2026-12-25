using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "CONTRAPTION";
        public const string Subtitle = "部品を組んで課題を解く";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string EditGuide =
            "クリック 置く　右クリック 消す　1〜8・ホイール・下の札 部品選択　R 実行　Tab 課題切替　Esc メニュー";
        public const string RunGuide = "←→ 車輪　↑ プロペラ　R 編集に戻る　Esc メニュー";

        public const string Continue = "つづきから";
        public const string NewRun = "最初から";
        public const string HowTo = "あそびかた";
        public const string Reread = "セーブを読み直す";
        public const string Resume = "つづける";
        public const string Save = "保存する";
        public const string SaveAndTitle = "保存してタイトルへ";
        public const string PlayAgain = "もう一度";
        public const string ToTitle = "タイトルへ";
        public const string RetrySave = "保存し直す";
        public const string LeaveWithoutSaving = "保存せずにタイトルへ";
        public const string Cancel = "やめる";

        /// <summary>失敗の理由は OS の文なので長さが分からない。項目を画面の外へ押し出さないように切る。</summary>
        public const int MaxReason = 80;

        /// <summary>読めないセーブがある間は「つづきから」を出さず、同じ場所で読み直せるようにする。</summary>
        public static string[] TitleItems(ExistingSave existing) => existing switch
        {
            ExistingSave.Valid => new[] { Continue, NewRun, HowTo },
            ExistingSave.Missing => new[] { NewRun, HowTo },
            _ => new[] { Reread, NewRun, HowTo },
        };

        public static string[] HowToItems => new[] { "戻る" };

        /// <summary>保存できていない間だけ、保存せずに離れる項目を下に足す（ほかの項目の並びは変えない）。</summary>
        public static string[] PauseItems(bool saveFailed) => saveFailed
            ? new[] { Resume, Save, SaveAndTitle, LeaveWithoutSaving }
            : new[] { Resume, Save, SaveAndTitle };

        /// <summary>結果の画面の項目。保存できていなければ先頭に保存し直す項目を出す。</summary>
        public static string[] ResultItems(bool saveFailed) => saveFailed
            ? new[] { RetrySave, PlayAgain, ToTitle }
            : new[] { PlayAgain, ToTitle };

        /// <summary>確認の項目。最初に選ばれているのは「やめる」。</summary>
        public static string[] ConfirmItems(string yes) => new[] { Cancel, yes };

        public static string HowToBody(ContraptionConfig config)
        {
            var lines = new List<string>
            {
                "部品をグリッドに置いて機械を組み、実行して課題を解きます。",
                "隣り合う部品は自動で接続されます。コアに繋がっていない部品は落ちます。",
                "",
            };
            for (var i = 1; i <= Parts.KindCount; i++)
            {
                var part = (Part)i;
                lines.Add($"{i}. {Parts.Name(part)}（コスト {Parts.Cost(part)}）");
            }

            lines.Add("");
            lines.Add($"課題は {config.ChallengeCount} つ。コアがゴール旗に届けば達成です。");
            lines.Add(EditGuide);
            lines.Add(RunGuide);
            lines.Add("構造は課題ごとに保存されます（1スロット）。");
            return string.Join("\n", lines);
        }

        public static string ChallengeLine(int challenge, Machine machine, bool cleared) =>
            $"課題 {challenge + 1}: {Challenges.Name(challenge)}　" +
            $"コスト {machine.TotalCost()} / {Challenges.Budget(challenge)}" +
            (cleared ? "　達成済み" : string.Empty);

        /// <summary>
        /// 実行中のコアからゴール旗までの残り（m、切り上げ、0 未満にしない）。
        /// カメラがコアを追うので、画面だけでは進んでいるかが分かりにくい。
        /// </summary>
        public static int RemainingMeters(Simulation simulation)
        {
            var core = simulation.CoreParticle();
            if (core == null)
            {
                return 0;
            }

            var remaining = Challenges.GoalX(simulation.Challenge) - core.X;
            return remaining <= 0 ? 0 : (remaining + 4095) / 4096;
        }

        public static string RunLine(Simulation simulation) =>
            $"ゴールまで {RemainingMeters(simulation)}m";

        public static string[] ResultLines(long totalTicks)
        {
            var seconds = totalTicks / 60;
            return new[]
            {
                "すべての課題を達成しました。",
                $"実行時間の合計 {seconds / 60}:{seconds % 60:D2}",
            };
        }

        // ---- 保存 ----

        public const string Saved = "保存しました。";
        public const string NoSave = "セーブデータがありません。";
        public const string LeftWithoutSaving = "保存せずに戻りました。";

        /// <summary>保存領域を呼ぶ前に出しておく。例外で結果が分からないまま抜けたときにだけ残る。</summary>
        public const string SaveUnfinished = "保存を終えられませんでした。";

        /// <summary>同じく、読み込みの前に出しておく。</summary>
        public const string ReadUnfinished = "セーブを確かめられませんでした。";

        /// <summary>タイトル：読み直したが、まだ読めない。</summary>
        public const string StillUnreadable = "読み直しましたが、まだ読めません。";

        /// <summary>「最初から」で確かめたセーブか、その後に入れ替わったセーブを、まだ置き換えていない。</summary>
        public const string HeldByTheOldSave = "保存を保留しています。前のセーブを残しています。\nメニューで保存を選ぶと、確かめてから置き換えます。";

        /// <summary>確かめている間に、置き換える相手が変わった。</summary>
        public const string SaveChanged = "保存していません。確かめている間に、既存のセーブが変わりました。\nもう一度保存を選ぶと、改めて確かめます。";

        public static string ConfirmTitle(ConfirmKind kind) => kind switch
        {
            ConfirmKind.NewRun => "最初から始めますか？",
            ConfirmKind.Overwrite => "セーブを置き換えますか？",
            ConfirmKind.Restart => "保存せずに始めますか？",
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
        public static string FoundOnTitle(Progress saved) => $"セーブが見つかりました（{Describe(saved)}）。\n「{Continue}」で再開できます。";

        /// <summary>既存のセーブを守るために書いていない。</summary>
        public static string Held(ExistingSave existing, string reason) => existing switch
        {
            ExistingSave.Unreadable => $"保存を保留しています。既存のセーブを読めません：{Short(reason)}",
            ExistingSave.Rejected => $"保存を保留しています。既存のセーブが壊れています：{Short(reason)}",
            ExistingSave.Vanished => $"保存を保留しています。{Short(reason)}",
            _ => "保存を保留しています。別のセーブが見つかりました",
        } + "\nメニューで保存を選ぶと、読み直して保存できます。";

        public static string SaveFailed(string reason) =>
            $"保存できていません：{Short(reason)}\n保存し直さずにタイトルへ戻ると失われます。";

        /// <summary>保存できない理由に続けて、残っていない達成を課題の番号で示す。</summary>
        public static string WithClears(string message, string clears) =>
            message.Length == 0 || clears.Length == 0 ? message : $"{message}\n未保存の達成：{clears}";

        /// <summary>新規開始の確認の間に、あるはずのセーブが変わっていた。</summary>
        public static string NewRunStopped(ExistingSave existing, string reason) => existing == ExistingSave.Unreadable
            ? $"始めていません。既存のセーブを読めなくなりました：{Short(reason)}"
            : "始めていません。既存のセーブが変わりました。";

        /// <summary>新規開始の確認：失うセーブ。</summary>
        public static string NewRunQuestion(Progress saved) =>
            $"セーブは 1 つだけです。課題を達成すると自動で保存し、今のセーブは戻せません。\n失うセーブ：{Describe(saved)}\n次に保存するまでは、今のセーブが残ります。";

        /// <summary>上書きの確認：失う物と保存する物。</summary>
        public static string OverwriteQuestion(ExistingSave existing, string reason, Progress? saved, Progress current) => existing switch
        {
            ExistingSave.Rejected => $"既存のセーブは壊れています：{Short(reason)}\n置き換えると、元のファイルは戻せません。",
            ExistingSave.Vanished => $"{Short(reason)}。\n今の機械で新しく作ります。",
            _ => $"今の機械とは別のセーブがあります。置き換えると戻せません。\n失うセーブ：{Describe(saved!)}",
        } + $"\n保存する内容：{Describe(current)}";

        /// <summary>破棄の確認：最後に残っている所から後の、失う物。未保存の判定に使う値を全て示す。</summary>
        public static string DiscardQuestion(Progress kept, Progress current)
        {
            var lines = new List<string> { "保存していない分は戻せません。" };
            var machines = new List<int>();
            for (var i = 0; i < current.ChallengeCount; i++)
            {
                if (!current.SameMachine(kept, i)) { machines.Add(i); }
            }

            if (machines.Count > 0) { lines.Add($"失う機械の編集：{ChallengeNumbers(machines)}"); }
            var clears = NewClears(kept, current.CopyCleared());
            if (clears.Length > 0) { lines.Add($"失う達成：{clears}"); }
            if (current.RunTicks != kept.RunTicks) { lines.Add($"失う実行時間：{Seconds(current.RunTicks - kept.RunTicks)}"); }
            if (current.Challenge != kept.Challenge) { lines.Add($"再開する課題：課題 {kept.Challenge + 1} に戻ります"); }
            lines.Add("次に保存するまで、今あるセーブファイルは変えません。");
            return string.Join("\n", lines);
        }

        /// <summary><paramref name="kept"/> にない達成（例：課題 1・3）。なければ空で、何も割り当てない（HUD が毎フレーム読む）。</summary>
        public static string NewClears(Progress kept, bool[] cleared)
        {
            List<int>? clears = null;
            for (var i = 0; i < kept.ChallengeCount; i++)
            {
                if (cleared[i] && !kept.IsCleared(i)) { (clears ??= new List<int>()).Add(i); }
            }

            return clears == null ? string.Empty : ChallengeNumbers(clears);
        }

        private static string ChallengeNumbers(List<int> challenges) =>
            "課題 " + string.Join("・", challenges.ConvertAll(challenge => Num(challenge + 1)));

        /// <summary>セーブの中身。続きから始めると、ここに書いた課題の編集に戻る。</summary>
        private static string Describe(Progress progress)
        {
            var parts = new List<string>();
            for (var i = 0; i < progress.ChallengeCount; i++) { parts.Add(Num(progress.PartCount(i))); }
            return $"達成 {progress.ClearedCount} / {progress.ChallengeCount}、課題 {progress.Challenge + 1} から、" +
                $"部品 {string.Join("・", parts)} 個、実行 {Seconds(progress.RunTicks)}";
        }

        private static string Seconds(long ticks) => (ticks / 60.0).ToString("0.0", CultureInfo.InvariantCulture) + " 秒";

        private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Short(string reason)
        {
            var line = reason.Replace('\r', ' ').Replace('\n', ' ').TrimEnd('。');
            return line.Length <= MaxReason ? line : line.Substring(0, MaxReason) + "…";
        }
    }
}
