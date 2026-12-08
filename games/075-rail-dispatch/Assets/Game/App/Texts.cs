using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>画面の文言。名前・時刻・閾値は路線・時刻表・設定から読み、文に数を書き込まない。</summary>
    public static class Texts
    {
        public const string SelectTrainFirst = "先に列車をクリックして選んでください。";

        public static string Station(TrackLayout layout, int station) => layout.StationName(station) + " 駅";

        public static string Train(RailRun run, int train) => "列車" + run.Schedule(train).Name;

        public static string Section(TrackLayout layout, int section) => layout.SectionAt(section).Name;

        /// <summary>番線の短い名前：「1番線」。</summary>
        public static string Track(TrackLayout layout, int section)
        {
            var at = layout.SectionAt(section);
            return at.Name.Substring(layout.StationName(at.Station).Length) + "番線";
        }

        /// <summary>本線（まっすぐ通る番線）か副線（行き違いのために膨らんだ番線）か。</summary>
        public static bool IsMainTrack(TrackLayout layout, int section)
        {
            foreach (var point in layout.SectionAt(section).Points)
            {
                if (point.Y != 0) { return false; }
            }

            return true;
        }

        /// <summary>行き先の名前：「B 駅 2番線（副線）」「東の出口」。</summary>
        public static string Destination(TrackLayout layout, int itinerary)
        {
            var at = layout.ItineraryAt(itinerary);
            if (at.IsExit) { return $"{SideName(at.Heading == Heading.East ? Side.East : Side.West)}の出口"; }
            return $"{Station(layout, at.Station)} {Track(layout, at.End)}（{(IsMainTrack(layout, at.End) ? "本線" : "副線")}）";
        }

        /// <summary>行き先の印の短い札：「2番線」「出口」。</summary>
        public static string DestinationTag(TrackLayout layout, int itinerary)
        {
            var at = layout.ItineraryAt(itinerary);
            return at.IsExit ? "出口" : Track(layout, at.End);
        }

        /// <summary>ゲームの秒を「12:05」のように分と秒で。</summary>
        public static string Clock(long ticks) => $"{ticks / 60}:{ticks % 60:00}";

        /// <summary>遅れ：「+1:20」（0 なら「定時」）。</summary>
        public static string Delay(long ticks) => ticks <= 0 ? "定時" : "+" + Clock(ticks);

        /// <summary>
        /// 運行中の遅れ：確定した合計（発った・出た分）に、まだ発っていない・出ていない列車が予定を過ぎた分を足した見込み（最後の遅れの下限）。
        /// 見込みがあれば確定の分も添える。
        /// </summary>
        public static string RunningDelay(RailRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var total = run.TotalDelay();
            var pending = run.PendingDelay();
            return pending > 0 ? $"遅れの見込み {Delay(total + pending)}（確定 {Delay(total)}）" : $"遅れの合計 {Delay(total)}";
        }

        /// <summary>列車を選んだときの案内。</summary>
        public static string Selected(RailRun run, int train)
        {
            var name = Train(run, train);
            var view = run.TrainAt(train);
            if (view.Phase == TrainPhase.Waiting) { return $"{name} はまだ入線していません（{TrainState(run, train)}）。"; }
            if (view.Phase == TrainPhase.Exited) { return $"{name} は走り終えました。"; }
            var booking = run.BookingOf(train);
            if (booking >= 0) { return $"{name} は {Destination(run.Layout, booking)} を予約しています。右クリックで取り消せます。"; }
            if (Orders.Destinations(run, train).Count == 0) { return $"{name} は今は指示できません（折り返す駅に着いてから指示します）。"; }
            return $"{name}：行き先の◆をクリック（他の列車がいれば予約になり、空いたら自動で開通）。";
        }

        /// <summary>行き先の指示の答え。</summary>
        public static string DispatchAnswer(RailRun run, int train, int itinerary, RouteAnswer answer)
        {
            var layout = run.Layout;
            var name = Train(run, train);
            var where = answer.Section >= 0 ? Section(layout, answer.Section) : "";
            var who = answer.Train >= 0 ? Train(run, answer.Train) : "";
            var to = itinerary >= 0 && itinerary < layout.ItineraryCount ? Destination(layout, itinerary) : "";
            return answer.Result switch
            {
                RouteResult.Set => $"{name} → {to} を開通しました。",
                RouteResult.Booked => $"{where} を {who} が使っているので、{name} → {to} を予約しました。空いたら一度に開通します。",
                RouteResult.Advanced => $"急ぎ：{name} を空いている所まで進め、残りを予約しました（{where} を {who} が使用中）。単線の途中で待つと立ち往生の元になります。",
                RouteResult.NotRunning => "運行は終わっています。",
                RouteResult.UnknownItinerary => "その行き先はありません。",
                RouteResult.NotAhead => $"{name} はその行き先へ向かう位置にいません。",
                _ => throw new ArgumentOutOfRangeException(nameof(answer), answer.Result, "行程の指示では返らない答えです。"),
            };
        }

        /// <summary>予約していた行程が開通した知らせ。</summary>
        public static string BookingOpened(RailRun run, int train, int itinerary) => $"予約していた {Train(run, train)} → {Destination(run.Layout, itinerary)} が開通しました。";

        public static string CancelAnswer(RailRun run, int train, CancelResult result) => result switch
        {
            CancelResult.Booking => $"{Train(run, train)} の予約を取り消しました。",
            CancelResult.Route => $"{Train(run, train)} のまだ入っていない進路を取り消しました。",
            CancelResult.NotRunning => "運行は終わっています。",
            CancelResult.UnknownTrain => "その列車はありません。",
            CancelResult.Nothing => $"{Train(run, train)} に取り消せる予約・進路はありません（列車が入った進路は取り消せません）。",
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        };

        /// <summary>
        /// 時刻表の行き違い：向きの違う 2 列車が同じ駅に同時に止まる予定（着〜発が重なる）。「C 駅 6:00 列車1 × 列車2」。
        /// </summary>
        public static IReadOnlyList<string> Crossings(RailConfig config, TrackLayout layout)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (layout == null) { throw new ArgumentNullException(nameof(layout)); }
            var found = new List<(int Time, string Text)>();
            var schedules = config.Schedules;
            for (var a = 0; a < schedules.Length; a++)
            {
                for (var b = a + 1; b < schedules.Length; b++)
                {
                    foreach (var sa in schedules[a].Stops)
                    {
                        foreach (var sb in schedules[b].Stops)
                        {
                            if (sa.Station != sb.Station || sa.Reverse || sb.Reverse) { continue; }
                            var from = Math.Max(sa.Arrive, sb.Arrive);
                            var to = Math.Min(sa.Depart, sb.Depart);
                            if (from > to) { continue; }
                            found.Add((from, $"{Station(layout, sa.Station)} {Clock(from)} 列車{schedules[a].Name} × 列車{schedules[b].Name}"));
                        }
                    }
                }
            }

            found.Sort((x, y) => x.Time.CompareTo(y.Time));
            var texts = new string[found.Count];
            for (var i = 0; i < texts.Length; i++) { texts[i] = found[i].Text; }
            return Array.AsReadOnly(texts);
        }

        /// <summary>遊び方の本文。</summary>
        public static string HowTo(RailConfig config, ClockConfig clock, TrackLayout layout)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (clock == null) { throw new ArgumentNullException(nameof(clock)); }
            var speeds = new string[clock.Speeds.Length];
            for (var i = 0; i < speeds.Length; i++) { speeds[i] = $"{i + 1} {Speed(clock.Speeds[i])}"; }
            var lines = new[]
            {
                "・単線の上に駅が 4 つ。駅間の単線は同時に片方向にしか使えません。向かい合う列車は、駅の 2 本の番線（本線と副線）で行き違います",
                "・列車は時刻表どおりに各駅に止まり、発車時刻を過ぎると自分で発ちます。あなたは列車ごとに「次の行き先」を指示します",
                "・列車をクリック（線路の上か下の表）→ 次の駅の番線か出口に出る◆をクリック。そこまでの線路と信号を一度に開きます",
                "・他の列車がいて開けないときは「予約」になり（橙）、全てが空いた瞬間に開通します。列車が単線の途中で止まることはありません",
                "・Shift＋◆は「急ぎ」：空いている所まで先に進め、残りを予約します。行き先の駅が埋まったまま単線に入れると、列車どうしが動けなくなる「立ち往生」（敗北）になりえます",
                $"・行き違いの予定：{string.Join(" / ", Crossings(config, layout))}。対向の列車を待つ駅では、片方を副線に入れましょう",
                "・右クリック（列車か表の行）で予約・まだ入っていない進路を取り消し。線路の色：赤＝列車、緑＝開通、橙＝予約、灰＝空き",
                $"・全ての列車が出口へ抜けたら完走。遅れの合計で星：{StarGuide(config)}。打ち切り {Clock(config.Deadline)} を過ぎると敗北",
                $"・速さ {string.Join(" / ", speeds)}、Space で時計を止める（止めている間も指示できる）、Esc で一時停止",
            };
            return string.Join("\n", lines);
        }

        /// <summary>運行中の下の帯の案内（何をすればよいか）。</summary>
        public static string Hint(DispatchFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var run = flow.Run;
            if (run == null) { return ""; }
            if (flow.SelectedTrain >= 0)
            {
                return Orders.Destinations(run, flow.SelectedTrain).Count > 0
                    ? $"{Train(run, flow.SelectedTrain)} を選択中：行き先の◆をクリック（Shift＋クリックで急ぎ）／ 列車をもう一度クリックか Esc で選択を外す"
                    : $"{Train(run, flow.SelectedTrain)} を選択中：今は指示できる行き先がありません ／ 右クリックで予約を取り消し";
            }

            var (first, second) = Orders.MutualWait(run);
            if (first >= 0)
            {
                return $"{Train(run, first)} と {Train(run, second)} が互いの番線を予約して待っています ― どちらかを右クリックで取り消し、空いている番線（緑の◆）へ";
            }

            var waiting = new List<string>();
            for (var t = 0; t < run.TrainCount; t++)
            {
                if (Orders.NeedsOrder(run, t)) { waiting.Add(Train(run, t)); }
            }

            return waiting.Count > 0
                ? $"指示待ち：{string.Join("・", waiting)} ― 列車をクリックして行き先を選ぶ ／ Space 時計を止める ／ 1〜3 速さ ／ Esc 一時停止"
                : "列車をクリックして行き先を選ぶ ／ 右クリックで予約・進路の取り消し ／ Space 時計を止める ／ 1〜3 速さ ／ Esc 一時停止";
        }

        /// <summary>列車の表の「指示」の欄：「指示待ち ― …」「予約：C 駅 1番線（列車2 待ち）」、何もなければ空。</summary>
        public static string OrderState(RailRun run, int train)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            if (run.Status != RunStatus.Running) { return ""; }
            var booking = run.BookingOf(train);
            if (booking >= 0)
            {
                var by = Orders.BlockedBy(run, train);
                var at = run.Layout.ItineraryAt(booking);
                var to = at.IsExit ? Destination(run.Layout, booking) : $"{Station(run.Layout, at.Station)} {Track(run.Layout, at.End)}";
                return $"予約：{to}" + (by >= 0 ? $"（{Train(run, by)} 待ち）" : "");
            }

            return Orders.NeedsOrder(run, train) ? "指示待ち ― クリックして行き先を選ぶ" : "";
        }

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

        public static string SideName(Side side) => side == Side.West ? "西" : "東";

        /// <summary>列車の今の状態：「A 駅 停車中（発 1:00）」「→ B 駅」「入線前（西 6:00）」「退場（27:00）」。</summary>
        public static string TrainState(RailRun run, int train)
        {
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            switch (view.Phase)
            {
                case TrainPhase.Waiting:
                    return $"入線前（{SideName(schedule.Entry)} {Clock(schedule.EntryTime)}）";
                case TrainPhase.Exited:
                    return $"退場（{Clock(view.ExitTick)}）";
                default:
                    if (view.AtStop && view.NextStop < schedule.Stops.Length)
                    {
                        var stop = schedule.Stops[view.NextStop];
                        return $"{Station(run.Layout, stop.Station)} 停車中（発 {Clock(stop.Depart)}）";
                    }

                    return view.NextStop < schedule.Stops.Length
                        ? $"→ {Station(run.Layout, schedule.Stops[view.NextStop].Station)}"
                        : $"→ {SideName(schedule.Exit)}の出口";
            }
        }

        /// <summary>
        /// 停車の列：「A 1:00 定時 ▶B 5:00 C 9:00 … 出口 27:00」。発った停車は予定の発と遅れ、次の停車に ▶、折り返しに「折」。
        /// </summary>
        public static string Stops(RailRun run, int train)
        {
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            var parts = new string[schedule.Stops.Length + 1];
            for (var i = 0; i < schedule.Stops.Length; i++)
            {
                var stop = schedule.Stops[i];
                var mark = view.Phase != TrainPhase.Exited && i == view.NextStop ? "▶" : "";
                var actual = view.DepartTicks[i] >= 0 ? " " + Delay(view.DepartTicks[i] - stop.Depart) : "";
                parts[i] = $"{mark}{run.Layout.StationName(stop.Station)}{(stop.Reverse ? "折" : "")} {Clock(stop.Depart)}{actual}";
            }

            var exitMark = view.Phase == TrainPhase.Running && view.NextStop >= schedule.Stops.Length ? "▶" : "";
            var exitActual = view.ExitTick >= 0 ? " " + Delay(view.ExitTick - schedule.ExitTime) : "";
            parts[parts.Length - 1] = $"{exitMark}出口 {Clock(schedule.ExitTime)}{exitActual}";
            return string.Join("　", parts);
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
