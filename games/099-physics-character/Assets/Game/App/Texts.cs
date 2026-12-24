using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>画面の文字列。</summary>
    public static class Texts
    {
        public const string Title = "GRIP CLIMBER";
        public const string Subtitle = "物理演算アクションパズル";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide =
            "WASD 移動　マウス 視点　左/右長押し 左手/右手で掴む　Space ジャンプ　R 復帰　Esc メニュー";

        public static string[] TitleItems => new[] { "スタート", "あそびかた" };

        public static string[] ResultItems => new[] { "もう一度", "タイトルへ" };

        /// <summary>つくりなおしの確認。既定は「やめる」。</summary>
        public static string[] RemakeItems => new[] { "やめる", "つくりなおす" };

        public const string RetryItem = "保存を再試行";
        public const string RereadItem = "記録を読みなおす";
        public const string RemakeItem = "読めない記録をつくりなおす";
        public const string Saved = "記録を保存しました。";
        public const string ReadBack = "元の記録を読めました。";

        /// <summary>保存の操作の項目名。選んだ操作は、名前ではなく <see cref="RecoveryAction"/> で見分ける。</summary>
        public static string SaveItem(RecoveryAction action) => action switch
        {
            RecoveryAction.Retry => RetryItem,
            RecoveryAction.Reload => RereadItem,
            RecoveryAction.Remake => RemakeItem,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        /// <summary>画面に出す失敗理由の長さの上限。長いパスで項目が画面から出ないようにする。</summary>
        private const int MaxReasonLength = 120;

        public static string HowToBody() => string.Join(
            "\n",
            "両手で掴んで運び、登る物理パズル。",
            "①箱を圧力スイッチに運んで扉を開ける",
            "②上の取っ手に視点を向け、片手ずつ掴み直して登る",
            "③ゴール台に立つ",
            "落下したらチェックポイントへ戻る。");

        public static string SectionName(int section) => section switch
        {
            0 => "①運搬：箱をスイッチへ",
            1 => "②登攀：壁を登れ",
            2 => "③ゴール台へ",
            _ => "クリア",
        };

        public static string StatusLine(GripSession session)
        {
            var seconds = session.ElapsedTicks / 60.0;
            return $"{SectionName(session.Section)}　" +
                $"{seconds.ToString("0.0", CultureInfo.InvariantCulture)}秒" +
                (session.DoorOpen ? "　扉が開いた" : string.Empty) +
                $"　左手{GripLabel(session, Hand.Left)}　右手{GripLabel(session, Hand.Right)}";
        }

        private static string GripLabel(GripSession session, Hand hand) =>
            session.StateOf(hand) == GripState.Gripping ? "：掴み中" : "：自由";

        /// <param name="partial">元の記録を読めていないので、今回の起動ぶんだけを出す。</param>
        /// <param name="unsaved">書けたと確かめていないクリアがある。</param>
        public static string[] ResultLines(
            long ticks, long bestTicks, int clears, bool partial = false, bool unsaved = false) =>
            new[]
            {
                "クリア！",
                $"タイム {Seconds(ticks)}秒",
                RecordLine(bestTicks, clears, partial) + (unsaved && !partial ? "（未保存分を含む）" : string.Empty),
            };

        public static string RecordLine(long bestTicks, int clears, bool partial) =>
            (partial ? "今回の起動ぶん：" : string.Empty) +
            (bestTicks > 0 ? $"ベスト {Seconds(bestTicks)}秒／" : string.Empty) +
            $"{(partial ? "クリア" : "通算")}{clears.ToString(CultureInfo.InvariantCulture)}回";

        /// <summary>つくりなおしの確認の本文。引数は、読めない記録に含まれない今回の起動ぶん。</summary>
        public static string RemakeQuestion(long bestTicks, int clears) => string.Join(
            "\n",
            "読めない記録の代わりに、新しい記録をつくります。",
            "失われるもの：読めない記録に入っていたベストタイムとクリア回数",
            "残るもの：" + (clears > 0 ? RecordLine(bestTicks, clears, true) : "なし（0回から数えます）"),
            "元の記録を読めるようになっていたら、捨てずに残します。");

        /// <summary>タイトルと結果画面に出す、未保存と失敗の理由。知らせることがなければ null。</summary>
        /// <param name="unsaved">書けたと確かめていないクリアがある。</param>
        /// <param name="writeFailure">直近の書き込みが失敗した理由。</param>
        /// <param name="readFailure">元の記録を読めない理由。読めていれば null。</param>
        public static string? SaveNotice(bool unsaved, string? writeFailure, string? readFailure)
        {
            var lines = new List<string>();
            if (unsaved)
            {
                lines.Add("未保存のクリアとタイムがあります。このまま終了すると失われます。");
            }

            if (writeFailure != null)
            {
                lines.Add($"保存できませんでした：{FailureReason.OneLine(writeFailure, MaxReasonLength)}");
            }

            if (readFailure != null)
            {
                lines.Add($"記録を読み込めませんでした：{FailureReason.OneLine(readFailure, MaxReasonLength)} 元の記録を保護しています。");
            }

            return lines.Count > 0 ? string.Join("\n", lines) : null;
        }

        /// <summary>遊んでいる間などの短い案内。理由と操作はタイトルと結果画面に出す。</summary>
        public static string? ShortSaveNotice(bool unsaved, bool unreadable) =>
            unsaved ? "未保存のクリアがあります。"
            : unreadable ? "元の記録を読めていません。"
            : null;

        private static string Seconds(long ticks) =>
            (ticks / 60.0).ToString("0.0", CultureInfo.InvariantCulture);
    }
}
