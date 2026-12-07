using System;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。名前・時刻・閾値は路線・時刻表・設定から読み、文に数を書き込まない。</summary>
    public static class Texts
    {
        public const string SelectStartFirst = "先に始点の信号をクリックしてください。";

        public static string Station(TrackLayout layout, int station) => layout.StationName(station) + " 駅";

        public static string Train(RailRun run, int train) => "列車" + run.Schedule(train).Name;

        public static string Section(TrackLayout layout, int section) => layout.SectionAt(section).Name;

        public static string Signal(TrackLayout layout, int signal) => "信号 " + layout.SignalAt(signal).Name;

        public static string Route(TrackLayout layout, int route) => "進路 " + layout.RouteAt(route).Name;

        /// <summary>ゲームの秒を「12:05」のように分と秒で。</summary>
        public static string Clock(long ticks) => $"{ticks / 60}:{ticks % 60:00}";

        /// <summary>遅れ：「+1:20」（0 なら「定時」）。</summary>
        public static string Delay(long ticks) => ticks <= 0 ? "定時" : "+" + Clock(ticks);

        public static string NotAStart(TrackLayout layout, int signal) => $"{Signal(layout, signal)} は出口の信号なので始点にできません。";

        public static string NoRouteTo(TrackLayout layout, int start, int section) =>
            $"{Signal(layout, start)} から {Section(layout, section)} への進路はありません。";

        /// <summary>進路の設定の答え。</summary>
        public static string RouteAnswer(RailRun run, int route, RouteAnswer answer)
        {
            var layout = run.Layout;
            var name = Route(layout, route);
            var where = answer.Section >= 0 ? Section(layout, answer.Section) : "";
            var who = answer.Train >= 0 ? Train(run, answer.Train) : "";
            return answer.Result switch
            {
                RouteResult.Set => $"{name} を開通しました。",
                RouteResult.Queued => $"{name} を待ちに積みました。空いたら開通します。",
                RouteResult.NotRunning => "運行は終わっています。",
                RouteResult.UnknownRoute => "その進路はありません。",
                RouteResult.NoTrainApproaching => $"{Signal(layout, layout.RouteAt(route).From)} に向かっている列車がいません。",
                RouteResult.AlreadySet => $"{Signal(layout, layout.RouteAt(route).From)} からは進路が開通しています。",
                RouteResult.AlreadyQueued => $"{Signal(layout, layout.RouteAt(route).From)} には待ちの進路があります。右クリックで取り消せます。",
                RouteResult.Occupied => $"{where} に {who} がいます（Shift＋クリックで待ちに積めます）。",
                RouteResult.Reserved => $"{where} は {who} が予約しています（Shift＋クリックで待ちに積めます）。",
                RouteResult.OpposingDirection => $"{where} の単線は {who} が反対向きに使っています（Shift＋クリックで待ちに積めます）。",
                _ => throw new ArgumentOutOfRangeException(nameof(answer)),
            };
        }

        public static string QueuedRouteSet(RailRun run, int route) => $"待っていた {Route(run.Layout, route)} が開通しました。";

        public static string CancelAnswer(TrackLayout layout, int signal, CancelResult result) => result switch
        {
            CancelResult.Queue => $"{Signal(layout, signal)} の待ちの進路を取り消しました。",
            CancelResult.Route => $"{Signal(layout, signal)} からの進路を取り消しました。",
            CancelResult.NotRunning => "運行は終わっています。",
            CancelResult.UnknownSignal => "その信号はありません。",
            CancelResult.Nothing => $"{Signal(layout, signal)} に取り消せる進路はありません（列車が入った進路は取り消せません）。",
            CancelResult.NotLast => $"{Signal(layout, signal)} の進路の先にも進路があります。先の進路から取り消してください。",
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        };

        /// <summary>試合の終わり方。</summary>
        public static string Outcome(RailRun run) => run.Status switch
        {
            RunStatus.Won => "全ての列車が走り終えました。",
            RunStatus.Deadlock => $"立ち往生：{StuckList(run)} がどれも先へ進めなくなりました。",
            RunStatus.Timeout => $"打ち切り：{Clock(run.Deadline)} までに走り終えませんでした。",
            RunStatus.Running => "",
            _ => throw new ArgumentOutOfRangeException(nameof(run)),
        };

        private static string StuckList(RailRun run)
        {
            var names = new string[run.StuckTrains.Count];
            for (var i = 0; i < names.Length; i++) { names[i] = Train(run, run.StuckTrains[i]); }
            return string.Join("・", names);
        }

        /// <summary>採点の見出し：「★★☆」か「敗北」。</summary>
        public static string Grade(Grade grade) => grade.Won ? new string('★', grade.Stars) + new string('☆', 3 - grade.Stars) : "敗北";

        /// <summary>星の目安：「★★★ 遅れ 1:00 まで / ★★ 4:00 まで / ★ 10:00 まで」。</summary>
        public static string StarGuide(RailConfig config) =>
            $"★★★ 遅れ {Clock(config.StarThreeDelay)} まで / ★★ {Clock(config.StarTwoDelay)} まで / ★ {Clock(config.StarOneDelay)} まで";

        public static string Speed(int multiplier) => $"×{multiplier}";

        public static string Title(int item) => item switch
        {
            DispatchFlow.TitleStart => "はじめる",
            DispatchFlow.TitleQuit => "終わる",
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };

        public static string Pause(int item) => item switch
        {
            DispatchFlow.PauseResume => "続ける",
            DispatchFlow.PauseRetry => "同じ運行でやり直す",
            DispatchFlow.PauseTitle => "タイトルへ",
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };

        public static string Result(int item) => item switch
        {
            DispatchFlow.ResultNext => "新しい運行（乱れが変わる）",
            DispatchFlow.ResultRetry => "同じ運行でやり直す",
            DispatchFlow.ResultTitle => "タイトルへ",
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };
    }
}
