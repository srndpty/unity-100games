using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "ROLLBACK RALLY";
        public const string Subtitle = "ロールバック式オンライン対戦";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide = "↑↓ パドル　Esc メニュー";

        public static string[] TitleItems => new[]
        {
            "仮想相手と対戦（疑似回線）",
            "ホスト（UDP 待ち受け）",
            "参加（UDP 接続）",
            "あそびかた",
        };

        public static string[] HowToItems => new[] { "戻る" };

        public static string[] PauseItems => new[] { "つづける", "タイトルへ" };

        public static string[] ResultItems => new[] { "再戦", "タイトルへ" };

        /// <summary>つくりなおしの確認。既定は「やめる」。</summary>
        public static string[] RemakeItems => new[] { "やめる", "つくりなおす" };

        public const string RetryItem = "保存を再試行";
        public const string RereadItem = "記録を読みなおす";
        public const string RemakeItem = "読めない記録をつくりなおす";
        public const string Saved = "記録を保存しました。";
        public const string ReadBack = "元の記録を読めました。";

        /// <summary>画面に出す失敗理由の長さの上限。長いパスで項目が画面から出ないようにする。</summary>
        private const int MaxReasonLength = 120;

        /// <summary>保存の操作の項目名。選んだ操作は、名前ではなく <see cref="RecoveryAction"/> で見分ける。</summary>
        public static string SaveItem(RecoveryAction action) => action switch
        {
            RecoveryAction.Retry => RetryItem,
            RecoveryAction.Reload => RereadItem,
            RecoveryAction.Remake => RemakeItem,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        public static string HowToBody(PongConfig config) => string.Join("\n", new[]
        {
            $"2人対戦のPong。先に{config.WinScore}点で勝利です。",
            "入力は上／なし／下の3状態。相手の入力が遅れて届く間は予測で進み、",
            "本物が届いて予測と違えば、過去へ巻き戻して再シミュレーションします。",
            "仮想相手モードは遅延・ジッタ・欠損・順序入替を注入した疑似回線で対戦します。",
            "ホスト／参加はUDP（localhost／LAN）です。IPとポートは設定アセットで指定します。",
            "",
            PlayGuide,
        });

        public static string ScoreLine(PongState state) =>
            $"{state.LeftScore} - {state.RightScore}";

        public static string MetricsLine(RollbackSession session, bool hashMismatch) =>
            $"Tick {session.CurrentTick}　ロールバック {session.RollbackCount}回" +
            $"（最大{session.MaxRollbackTicks}Tick）　予測外れ {session.PredictionMisses}回" +
            (hashMismatch ? "　ハッシュ不一致！" : string.Empty);

        /// <param name="partial">元の記録を読めていないので、今回の起動ぶんだけを出す。</param>
        /// <param name="unsaved">書けたと確かめていない成績を含む。</param>
        public static string[] ResultLines(
            bool won, int wins, int losses, bool partial = false, bool unsaved = false) => new[]
        {
            won ? "勝利！" : "敗北…",
            RecordLine(wins, losses, partial, unsaved),
        };

        public static string RecordLine(int wins, int losses, bool partial = false, bool unsaved = false) =>
            (partial ? "今回の起動ぶん：" : "通算 ") + $"{wins}勝 {losses}敗" +
            (unsaved && !partial ? "（未保存分を含む）" : string.Empty);

        /// <summary>つくりなおしの確認の本文。引数は、読めない記録に含まれない今回の起動ぶん。</summary>
        public static string RemakeQuestion(int wins, int losses) => string.Join(
            "\n",
            "読めない記録の代わりに、新しい記録をつくります。",
            "失われるもの：読めない記録に入っていた成績と疑似回線の設定（設定は既定に戻ります）",
            "残るもの：" + (wins > 0 || losses > 0
                ? RecordLine(wins, losses, partial: true)
                : "なし（0勝から数えます）"),
            "元の記録を読めるようになっていたら、捨てずに残します。");

        /// <summary>同期・通信に失敗した理由。</summary>
        public static string MatchFailure(string reason) => FailureReason.OneLine(reason, MaxReasonLength);

        /// <summary>タイトルと結果画面に出す、未保存と失敗の理由。知らせることがなければ null。</summary>
        /// <param name="unsaved">書けたと確かめていない成績がある。</param>
        /// <param name="writeFailure">直近の書き込みが失敗した理由。</param>
        /// <param name="readFailure">元の記録を読めない理由。読めていれば null。</param>
        public static string? SaveNotice(bool unsaved, string? writeFailure, string? readFailure)
        {
            var lines = new List<string>();
            if (unsaved)
            {
                lines.Add("未保存の成績があります。このまま終了すると失われます。");
            }

            if (writeFailure != null)
            {
                lines.Add($"保存できませんでした：{FailureReason.OneLine(writeFailure, MaxReasonLength)}");
            }

            if (readFailure != null)
            {
                lines.Add($"成績を読み込めませんでした：{FailureReason.OneLine(readFailure, MaxReasonLength)} 元の記録を保護しています。");
            }

            return lines.Count > 0 ? string.Join("\n", lines) : null;
        }

        /// <summary>遊んでいる間や同期失敗の画面の短い案内。理由と操作はタイトルと結果画面に出す。</summary>
        public static string? ShortSaveNotice(bool unsaved, bool unreadable) =>
            unsaved ? "未保存の成績があります。"
            : unreadable ? "元の記録を読めていません。"
            : null;
    }
}
