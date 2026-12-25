using System.Globalization;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "ECHOWALK";
        public const string Subtitle = "音を頼りに進む迷路";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide =
            "WASD 移動　マウス 視点　Shift ゆっくり　Space 反響ピン　H 補助表示　F1 音響表示　Esc メニュー";

        public const string Continue = "つづきから";
        public const string NewRun = "最初から";
        public const string HowTo = "あそびかた";
        public const string Reread = "セーブを読み直す";
        public const string Resume = "つづける";
        public const string Save = "保存する";
        public const string SaveAndTitle = "保存してタイトルへ";
        public const string NextStage = "次の問へ";
        public const string PlayAgain = "もう一度";
        public const string ToTitle = "タイトルへ";
        public const string RetrySave = "保存をやり直す";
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

        // 保存できていない間だけ、やり直す・離れる項目を下に足す（ほかの項目の並びは変えない）。
        public static string[] PauseItems(bool saveFailed) => saveFailed
            ? new[] { Resume, Save, SaveAndTitle, LeaveWithoutSaving }
            : new[] { Resume, Save, SaveAndTitle };

        public static string[] StageClearItems(bool saveFailed) => saveFailed
            ? new[] { NextStage, RetrySave }
            : new[] { NextStage };

        public static string[] ResultItems(bool saveFailed) => saveFailed
            ? new[] { PlayAgain, ToTitle, RetrySave }
            : new[] { PlayAgain, ToTitle };

        /// <summary>確認の項目。最初に選ばれているのは「やめる」。</summary>
        public static string[] ConfirmItems(string yes) => new[] { Cancel, yes };

        public static string HowToBody(EchoConfig config) => string.Join("\n", new[]
        {
            "暗い迷路で、ゴールの鐘の音を頼りに進みます。",
            "鐘は近いほど大きく、右にあるほど右から聞こえます。",
            "壁に遮られると小さくこもります。開けた方向ほど澄んで聞こえます。",
            "水音と風音は目印です。Space の反響ピンは壁までの距離を返りの音で知らせます。",
            $"全 {config.StageCount} 問。問が進むほど迷路は広くなります。",
            "",
            PlayGuide,
            "音が出せないときは H で補助表示（方向と距離）が出ます。",
            "保存は1スロット。",
        });

        public static string StageLine(EchoRun run) =>
            $"第 {run.Stage + 1} 問 / {run.Config.StageCount}　衝突 {run.Collisions}";

        public static string[] ResultLines(EchoRun run)
        {
            var seconds = run.TotalTicks / 60;
            return new[]
            {
                "すべての問を解きました。",
                $"時間 {seconds / 60}:{seconds % 60:D2}",
                $"壁への衝突 {run.TotalCollisions} 回",
                $"シード {run.Seed}",
            };
        }

        public static string CueLine(string name, SoundCue cue) =>
            $"{name}: パン {cue.PanPermille}　音量 {cue.GainPermille}　帯域 {cue.CutoffHz}Hz　遮蔽 {cue.Occlusions} 枚";

        // ---- 保存 ----

        public const string Saved = "保存しました。";
        public const string Recovered = "保存できました。保存できていなかった分も残りました。";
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
        public static string FoundOnTitle(EchoRun saved) => $"セーブが見つかりました（{Describe(saved)}）。\n「{Continue}」で再開できます。";

        /// <summary>既存のセーブを守るために書いていない。</summary>
        public static string Held(ExistingSave existing, string reason) => existing switch
        {
            ExistingSave.Unreadable => $"保存を保留しています。既存のセーブを読めません：{Short(reason)}",
            ExistingSave.Rejected => $"保存を保留しています。既存のセーブが壊れています：{Short(reason)}",
            ExistingSave.Vanished => $"保存を保留しています。{Short(reason)}",
            _ => "保存を保留しています。別のセーブが見つかりました",
        } + "\nメニューで保存を選ぶと、読み直して保存できます。";

        public static string SaveFailed(string reason) => $"保存できませんでした：{Short(reason)}";

        /// <summary>保存できない理由に続けて、残っていないクリアを名前で示す。</summary>
        public static string WithClears(string message, string clears) =>
            clears.Length == 0 ? message : $"{message}\n未保存のクリア：{clears}";

        /// <summary>新規開始の確認の間に、あるはずのセーブが変わっていた。</summary>
        public static string NewRunStopped(ExistingSave existing, string reason) => existing == ExistingSave.Unreadable
            ? $"始めていません。既存のセーブを読めなくなりました：{Short(reason)}"
            : "始めていません。既存のセーブが変わりました。";

        /// <summary>新規開始の確認：失うセーブ。</summary>
        public static string NewRunQuestion(EchoRun saved) =>
            $"セーブは 1 つだけです。問を解くと自動で保存し、今のセーブは戻せません。\n失うセーブ：{Describe(saved)}\n次に保存するまでは、今のセーブが残ります。";

        /// <summary>上書きの確認：失う物と保存する物。</summary>
        public static string OverwriteQuestion(ExistingSave existing, string reason, EchoRun? saved, EchoRun current) => existing switch
        {
            ExistingSave.Rejected => $"既存のセーブは壊れています：{Short(reason)}\n置き換えると、元のファイルは戻せません。",
            ExistingSave.Vanished => $"{Short(reason)}。\n今の探索で新しく作ります。",
            _ => $"今の探索とは別のセーブがあります。置き換えると戻せません。\n失うセーブ：{Describe(saved!)}",
        } + $"\n保存する探索：{Describe(current)}";

        /// <summary>破棄の確認：最後に残っている所から後の、失う物。クリアした問は番号で示す。</summary>
        public static string DiscardQuestion(string clears, long ticks) =>
            $"保存していない分は戻せません。\n{(clears.Length == 0 ? string.Empty : $"失うクリア：{clears}\n")}失う時間：{Seconds(ticks)}\n次に保存するまで、今あるセーブファイルは変えません。";

        /// <summary><paramref name="from"/> 問を解いた所から <paramref name="to"/> 問を解いた所までに解いた問。</summary>
        public static string Clears(int from, int to) =>
            to <= from ? string.Empty : to == from + 1 ? $"第 {to} 問" : $"第 {from + 1}〜{to} 問";

        /// <summary>セーブの中身。続きから始めると、ここに書いた問に戻る。</summary>
        private static string Describe(EchoRun run) =>
            (run.Finished ? $"全 {run.Config.StageCount} 問クリア" : $"第 {run.Stage + 1} 問の{(run.StageTick == 0 ? "始め" : "途中")}") +
            $"、{Seconds(run.TotalTicks)}、衝突 {run.TotalCollisions} 回";

        private static string Seconds(long ticks) => (ticks / 60.0).ToString("0.0", CultureInfo.InvariantCulture) + " 秒";

        private static string Short(string reason)
        {
            var line = reason.Replace('\r', ' ').Replace('\n', ' ').TrimEnd('。');
            return line.Length <= MaxReason ? line : line.Substring(0, MaxReason) + "…";
        }
    }
}
