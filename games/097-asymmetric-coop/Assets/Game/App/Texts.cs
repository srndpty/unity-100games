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
        public static string[] UnsavedResultItems => new[] { "もう一度", "タイトルへ", "保存をやり直す" };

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
