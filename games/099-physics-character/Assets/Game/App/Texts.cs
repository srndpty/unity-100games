using System.Globalization;
using Game.Core;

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

        public static string[] ResultLines(long ticks, long bestTicks, int clears) =>
            new[]
            {
                "クリア！",
                $"タイム {(ticks / 60.0).ToString("0.0", CultureInfo.InvariantCulture)}秒",
                bestTicks > 0
                    ? $"ベスト {(bestTicks / 60.0).ToString("0.0", CultureInfo.InvariantCulture)}秒" +
                      $"／通算{clears.ToString(CultureInfo.InvariantCulture)}回"
                    : $"通算{clears.ToString(CultureInfo.InvariantCulture)}回",
            };
    }
}
