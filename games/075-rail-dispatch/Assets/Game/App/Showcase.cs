using System;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 撮影の台本とそのテストが使う場面の探し方。台本は人と同じクリックで場面を作り、テストは同じ探し方で場面が作れることを Flow で確かめる。
    /// </summary>
    public static class Showcase
    {
        /// <summary>競合の場面を探す列車（列車 1。B 駅を発った後、C 駅の先の単線を対向の列車 2 が使っている間）。</summary>
        public const int ConflictTrain = 0;

        /// <summary>競合の場面を探し始める Tick。</summary>
        public const int ConflictFrom = 300;

        /// <summary>発たせ忘れる駅（D 駅。終端で折り返す列車 1 と、入線した列車 2 が残る）。</summary>
        public const int ForgetStation = 3;

        /// <summary>単線へうっかり送る列車（列車 3。C 駅から D 駅へ向かう）。</summary>
        public const int CarelessTrain = 2;

        /// <summary>
        /// 列車の前の信号から出る進路のうち、競合（占有・予約・反対向きの単線）で今は開けないもの（なければ -1）。
        /// 信号に既に進路・待ちがあれば -1。
        /// </summary>
        public static int BlockedRoute(RailRun run, int train)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var signal = run.SignalAhead(train);
            if (signal < 0 || run.RouteSetAt(signal) >= 0 || run.PendingAt(signal) >= 0) { return -1; }
            foreach (var route in run.Layout.RoutesFrom(signal))
            {
                var result = run.CheckRoute(route).Result;
                if (result is RouteResult.Occupied or RouteResult.Reserved or RouteResult.OpposingDirection) { return route; }
            }

            return -1;
        }

        /// <summary>
        /// 列車 3 が C 駅で発の予定を過ぎて止まっていれば、その出発の信号から単線の中間の信号までの進路（行き先の D 駅が埋まっていても開ける）。なければ -1。
        /// </summary>
        public static int CarelessRoute(RailRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var view = run.TrainAt(CarelessTrain);
            var schedule = run.Schedule(CarelessTrain);
            if (!view.AtStop || view.NextStop >= schedule.Stops.Length || schedule.Stops[view.NextStop].Station != ForgetStation - 1) { return -1; }
            if (run.Tick < schedule.Stops[view.NextStop].Depart) { return -1; }
            var signal = run.SignalAhead(CarelessTrain);
            if (signal < 0 || run.RouteSetAt(signal) >= 0) { return -1; }
            foreach (var route in run.Layout.RoutesFrom(signal))
            {
                var to = run.Layout.SignalAt(run.Layout.RouteAt(route).To);
                if (!to.IsBoundary && run.Layout.SectionAt(to.Section).Kind != SectionKind.Platform && run.CheckRoute(route).Result == RouteResult.Set) { return route; }
            }

            return -1;
        }

        /// <summary>この駅の番線に頭がある列車は発たせない（発たせ忘れる人。負けの場面を作る）。</summary>
        public static Func<RailRun, int, bool> Forget(int station) => (run, train) =>
        {
            var head = run.TrainAt(train).HeadSection;
            if (head < 0) { return true; }
            var section = run.Layout.SectionAt(head);
            return !(section.Kind == SectionKind.Platform && section.Station == station);
        };
    }
}
