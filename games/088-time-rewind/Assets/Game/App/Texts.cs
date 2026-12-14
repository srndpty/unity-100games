using System.Collections.Generic;
using System.Globalization;
using Game.Core;

namespace Game.App
{
    /// <summary>画面に出す文。</summary>
    public static class Texts
    {
        public const string Title = "BACKTICK";
        public const string Subtitle = "時間を巻き戻しても、緑の物だけは戻らない";
        public const string KeyGuide = "←→・AD 移動　Space・↑・W ジャンプ　Shift 巻き戻し（押している間）　R やり直し　Esc 一時停止";
        public const string MenuGuide = "矢印で選ぶ　Enter・Space・クリックで決定　Esc 戻る";
        public const string Fallen = "倒れた！　Shift で巻き戻すか、R でやり直す";
        public const string Rewinding = "巻き戻し中";
        public const string HistoryEnd = "これ以上は戻れない";
        public const string Cleared = "クリア！";
        public const string GoalClosed = "扉は閉じている";
        public const string GoalOpen = "扉が開いた";

        private static readonly string[] _titleItems = { "問題をえらぶ", "遊び方" };
        private static readonly string[] _howToItems = { "タイトルへ戻る" };
        private static readonly string[] _pauseItems = { "続ける", "はじめからやり直す", "問題の一覧へ" };
        private static readonly string[] _resultItems = { "次の問題へ", "もう一度", "問題の一覧へ" };

        private static readonly string[] _howTo =
        {
            "Shift を押している間、時間が巻き戻ります。自分も、崩れる床も、扉も、敵も、少し前の姿に戻ります。",
            "緑の物は時間の外にいます。緑のスイッチは巻き戻しても押されたまま、緑の足場は巻き戻している間も動き続けます。",
            "全ての緑のスイッチを押すと、ゴールの扉が開きます。開いた扉に入ればクリアです。",
            "崩れる床は乗ると少しして消えます。時限スイッチは扉をしばらく開けます。トゲと敵に触れたり、下へ落ちたりすると倒れます。",
            "倒れると時間が止まります。巻き戻して倒れる前からやり直すか、R で問題をはじめからやり直してください。",
            "戻れるのは、記録が残っている最古の時点まで（既定で 60 秒）。画面の上のゲージが記録の量です。",
        };

        public static IReadOnlyList<string> TitleItems => _titleItems;
        public static IReadOnlyList<string> HowToItems => _howToItems;
        public static IReadOnlyList<string> PauseItems => _pauseItems;
        public static IReadOnlyList<string> ResultItems => _resultItems;
        public static IReadOnlyList<string> HowTo => _howTo;

        /// <summary>Tick を「12.3 秒」の形にする。</summary>
        public static string Seconds(long ticks) =>
            (ticks / (double)FlowSettings.TickRate).ToString("0.0", CultureInfo.InvariantCulture) + " 秒";

        /// <summary>問題の見出し（例：「1. 緑のスイッチ」）。</summary>
        public static string Heading(Level level) => $"{level.Index + 1}. {level.Name}";

        /// <summary>結果の画面の数値の行。</summary>
        public static IReadOnlyList<string> ResultLines(RewindRun run, long best)
        {
            return new[]
            {
                $"かかった時間　{Seconds(run.WorldTick)}",
                $"巻き戻した時間　{Seconds(run.RewindTicks)}",
                $"やり直し　{run.Restarts.ToString(CultureInfo.InvariantCulture)} 回",
                best > 0 ? $"この起動の最短　{Seconds(best)}" : string.Empty,
            };
        }

        /// <summary>緑のスイッチの数（例：「緑のスイッチ 1/2」）。</summary>
        public static string Switches(RewindRun run)
        {
            var pressed = 0;
            foreach (var p in run.Immune.Pressed) { if (p) { pressed++; } }
            return $"緑のスイッチ {pressed.ToString(CultureInfo.InvariantCulture)}/{run.Immune.GreenCount.ToString(CultureInfo.InvariantCulture)}";
        }
    }
}
