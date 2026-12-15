using System.Collections.Generic;
using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>画面に出す文。</summary>
    public static class Texts
    {
        public const string Title = "TILTROOM";
        public const string Subtitle = "重力の向きを選べば、壁も天井も床になる";
        public const string KeyGuide = "←→・AD 移動　Space・Z ジャンプ　W・↑ 重力を上へ　Q・E 重力を左・右へ　R やり直し　Esc 一時停止";
        public const string MenuGuide = "矢印で選ぶ　Enter・Space・クリックで決定　Esc 戻る";
        public const string Fallen = "倒れた！　部屋のはじめに戻る";
        public const string Cleared = "クリア！";

        private static readonly string[] _titleItems = { "部屋をえらぶ", "遊び方" };
        private static readonly string[] _howToItems = { "タイトルへ戻る" };
        private static readonly string[] _pauseItems = { "続ける", "はじめからやり直す", "部屋の一覧へ" };
        private static readonly string[] _resultItems = { "次の部屋へ", "もう一度", "部屋の一覧へ" };

        private static readonly string[] _howTo =
        {
            "W・↑ で重力が画面の上へ、Q・E で画面の左・右へ向きます。画面が回って、新しい重力がいつも画面の下になります。",
            "←→ はいつも画面の左右、ジャンプはいつも画面の上へ。天井に立っても壁に立っても、操作は同じです。",
            "重力を切り替えられるのは、足が面に着いている間だけです。切り替えた瞬間に勢いは 0 になります。",
            "灰色の面に立っている間は切り替えられません。狭くて体が回らない場所でも切り替えられません。",
            "トゲに触れたり、部屋の外へ出たりすると倒れて、部屋のはじめに戻ります。光るゴールに入ればクリアです。",
        };

        public static IReadOnlyList<string> TitleItems => _titleItems;
        public static IReadOnlyList<string> HowToItems => _howToItems;
        public static IReadOnlyList<string> PauseItems => _pauseItems;
        public static IReadOnlyList<string> ResultItems => _resultItems;
        public static IReadOnlyList<string> HowTo => _howTo;

        /// <summary>Tick を「12.3 秒」の形にする。</summary>
        public static string Seconds(long ticks) =>
            (ticks / (double)FlowSettings.TickRate).ToString("0.0", CultureInfo.InvariantCulture) + " 秒";

        /// <summary>部屋の見出し（例：「1. 天井を歩く」）。</summary>
        public static string Heading(Room room) => $"{room.Index + 1}. {room.Name}";

        /// <summary>結果の画面の数値の行。</summary>
        public static IReadOnlyList<string> ResultLines(GravityRun run, long best)
        {
            return new[]
            {
                $"かかった時間　{Seconds(run.Ticks)}",
                $"重力の切り替え　{run.Turns.ToString(CultureInfo.InvariantCulture)} 回",
                $"倒れた回数　{run.Falls.ToString(CultureInfo.InvariantCulture)} 回",
                best > 0 ? $"この起動の最短　{Seconds(best)}" : string.Empty,
            };
        }

        /// <summary>切り替えを断った理由（断っていなければ空）。</summary>
        public static string Refusal(TurnOutcome outcome) => outcome switch
        {
            TurnOutcome.Airborne => "宙にいる間は切り替えられない",
            TurnOutcome.Locked => "灰色の面の上では切り替えられない",
            TurnOutcome.Cramped => "狭くて体が回らない",
            TurnOutcome.Turning => "回り終えるまで切り替えられない",
            _ => string.Empty,
        };

        /// <summary>重力の向きの名前（画面ではなく部屋から見た向き）。</summary>
        public static string GravityName(Gravity gravity) => gravity switch
        {
            Gravity.Down => "下",
            Gravity.Right => "右",
            Gravity.Up => "上",
            _ => "左",
        };
    }
}
