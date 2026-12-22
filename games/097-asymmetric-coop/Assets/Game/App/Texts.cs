using System.Collections.Generic;
using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。</summary>
    public static class Texts
    {
        public const string Title = "TWO KEYS";
        public const string Subtitle = "オンライン協力パズル";
        public const string MenuGuide = "↑↓ 選択　Enter 決定　Esc 戻る";
        public const string PlayGuide =
            "1〜4 ボタン　←→ ダイヤル選択　↑↓ ダイヤル回転　Enter 確定　Esc メニュー";

        public static readonly string[] SymbolNames = { "月", "星", "鍵", "扉" };

        public static string[] TitleItems => new[]
        {
            "仮想相手と（図書係）",
            "仮想相手と（実行係）",
            "ホスト（図書係・UDP待ち受け）",
            "参加（実行係・UDP接続）",
            "あそびかた",
        };

        public static string[] HowToItems => new[] { "戻る" };

        public static string[] PauseItems => new[] { "つづける", "タイトルへ" };

        public static string[] ResultItems => new[] { "もう一度", "タイトルへ" };
        public static string[] RemakeItems => new[] { "やめる", "つくりなおす" };

        public const string RetryItem = "保存をやり直す";
        public const string SavedItem = "保存しました";
        public const string NotSavedItem = "保存できませんでした";
        public const string RereadItem = "記録を読みなおす";
        public const string ReadItem = "記録を読めました";
        public const string NotReadItem = "記録を読めませんでした";
        public const string RemakeItem = "読めない記録をつくりなおす";
        public const string Return = "もどる";

        /// <summary>画面に出す失敗理由の長さの上限。長いパスで項目が画面から出ないようにする。</summary>
        private const int MaxReasonLength = 120;

        public static string RemakeQuestion(int unsaved) => string.Join("\n", new[]
        {
            "読めない成績の代わりに、新しい記録をつくります。",
            "失われるもの：読めない記録に入っていた通算クリア",
            $"残るもの：今回の起動でまだ保存していないクリア {unsaved}回",
            "元の記録を読めるようになっていたら、捨てずに合算して保存します。",
        });

        public static string Remade(int clears) => $"記録を保存しました。\n通算クリア {clears}回";

        public static string Reread(int clears) => $"元の記録を読めました。\n通算クリア {clears}回";

        /// <param name="unsaved">未保存のクリアがある。</param>
        /// <param name="next">前の画面にある、続きの項目。</param>
        public static string RemakeFailed(bool unsaved, string next) => string.Join("\n", new[]
        {
            "記録を保存できませんでした。",
            unsaved ? "ファイルは変えていません。未保存のクリアも残っています。" : "ファイルは変えていません。",
            $"続けるには、前の画面の「{next}」を選んでください。",
        });

        public static string ReadNotice(string reason, bool vanished) =>
            $"成績を読み込めませんでした：{Shorten(reason)}" + (vanished ? string.Empty : " 元の記録を保護しています。");

        /// <summary>未保存と失敗の理由。知らせることがなければ null。</summary>
        /// <param name="unsaved">書けたと確かめていないクリアがある。</param>
        /// <param name="unsavedClears">その回数。分からなければ null。</param>
        /// <param name="writeFailure">直近の書き込みの失敗の理由。</param>
        /// <param name="readNotice">既存の記録を読めないことの案内。</param>
        public static string? SaveNotice(bool unsaved, int? unsavedClears, string? writeFailure, string? readNotice)
        {
            var lines = new List<string>();
            if (unsaved)
            {
                var count = unsavedClears is int clears ? $"クリア {clears}回" : "クリア";
                lines.Add($"未保存の{count}があります。このまま終了すると失われます。");
            }

            if (writeFailure != null)
            {
                lines.Add($"保存できませんでした：{Shorten(writeFailure)}");
            }

            if (readNotice != null)
            {
                lines.Add(readNotice);
            }

            return lines.Count > 0 ? string.Join("\n", lines) : null;
        }

        /// <summary>改行をつぶし、長ければ中ほどを省く（OS の説明は末尾に理由がある）。</summary>
        private static string Shorten(string reason)
        {
            var line = reason.Replace("\r", string.Empty).Replace('\n', ' ');
            if (line.Length <= MaxReasonLength)
            {
                return line;
            }

            var half = MaxReasonLength / 2;
            return line.Substring(0, half) + "…" + line.Substring(line.Length - half + 1);
        }

        public static string HowToBody() => string.Join("\n", new[]
        {
            "図書係には答えの手がかり、実行係には操作盤だけが見えます。",
            "声やチャットで伝え合って、3つの扉を開けてください。",
            "問1：記号の順序　問2：ダイヤル合わせ＋同時確定　問3：同時スイッチ",
            "制限時間は10分。切断中は時間が止まり、再参加で復帰できます。",
            "",
            PlayGuide,
        });

        public static string PuzzleName(int puzzle) => puzzle switch
        {
            0 => "問1：記号の順序",
            1 => "問2：ダイヤル合わせ",
            2 => "問3：同時スイッチ",
            _ => "脱出",
        };

        public static string RoleName(Role role) =>
            role == Role.Librarian ? "図書係" : "実行係";

        public static string HintLine(RoleView view)
        {
            if (view.Role == Role.Librarian)
            {
                return view.Puzzle switch
                {
                    0 => "手がかり：" + string.Join(" → ", MapSymbols(view.SymbolOrder)),
                    1 => $"手がかり：ダイヤル目標 {string.Join("-", view.DialTarget)}",
                    2 => "自分のスイッチ順：" + string.Join(" → ", MapNumbers(view.MySwitchOrder)),
                    _ => string.Empty,
                };
            }

            return view.Puzzle switch
            {
                0 => "図書係に順序を聞こう　1：月　2：星　3：鍵　4：扉",
                1 => $"ダイヤル（左から） {string.Join("・", view.DialCurrent)}　目標に合わせて両者で確定",
                2 => "自分のスイッチ順：" + string.Join(" → ", MapNumbers(view.MySwitchOrder)),
                _ => string.Empty,
            };
        }

        public static string StatusLine(RoleView view)
        {
            var seconds = view.RemainingTicks / 60;
            var doors = string.Empty;
            foreach (var open in view.DoorsOpen)
            {
                doors += open ? "🚪" : "🔒";
            }

            return $"{PuzzleName(view.Puzzle)}　{doors}　残り {seconds / 60}:{seconds % 60:D2}" +
                (view.PartnerConnected ? string.Empty : "　相手が切断中（時間停止）");
        }

        public static string[] ResultLines(bool won, int clears) => new[]
        {
            won ? "脱出成功！" : "時間切れ…",
            $"通算クリア {clears}回",
        };

        private static string[] MapSymbols(int[] order)
        {
            var names = new string[order.Length];
            for (var i = 0; i < order.Length; i++)
            {
                names[i] = SymbolNames[order[i] & 3];
            }

            return names;
        }

        private static string[] MapNumbers(int[] order)
        {
            var names = new string[order.Length];
            for (var i = 0; i < order.Length; i++)
            {
                names[i] = (order[i] + 1).ToString(CultureInfo.InvariantCulture);
            }

            return names;
        }
    }
}
