using System;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 撮影の台本とそのテストが使う場面の探し方。台本は人と同じクリック（列車 → 行き先の印）で場面を作り、テストは同じ探し方で場面が作れることを Flow で確かめる。
    /// </summary>
    public static class Showcase
    {
        /// <summary>予約の場面を探す列車（列車 1。B 駅を発つ頃、C 駅の先の単線を対向の列車 2 が使っている間）。</summary>
        public const int ConflictTrain = 0;

        /// <summary>予約の場面を探し始める Tick。</summary>
        public const int ConflictFrom = 300;

        /// <summary>発たせ忘れる駅（D 駅。終端で折り返す列車 1 と、入線した列車 2 が残る）。</summary>
        public const int ForgetStation = 3;

        /// <summary>単線へ急ぎで送る列車（列車 3。C 駅から D 駅へ向かう）。</summary>
        public const int CarelessTrain = 2;

        /// <summary>
        /// 指示待ちの列車の行き先のうち、他の列車のせいで今は開けない（予約になる）もの。なければ -1。
        /// </summary>
        public static int BlockedItinerary(RailRun run, int train)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            if (!Orders.NeedsOrder(run, train)) { return -1; }
            foreach (var itinerary in Orders.Destinations(run, train))
            {
                if (run.CheckItinerary(train, itinerary).IsConflict) { return itinerary; }
            }

            return -1;
        }

        /// <summary>
        /// 列車 3 が C 駅で発の予定を過ぎて止まっていれば、D 駅の埋まった番線への行程のうち、最初の進路（単線の中間の信号まで）は空いているもの
        /// （Shift の急ぎで単線へ入る）。なければ -1。
        /// </summary>
        public static int CarelessItinerary(RailRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            var view = run.TrainAt(CarelessTrain);
            var schedule = run.Schedule(CarelessTrain);
            if (!view.AtStop || view.NextStop >= schedule.Stops.Length || schedule.Stops[view.NextStop].Station != ForgetStation - 1) { return -1; }
            if (run.Tick < schedule.Stops[view.NextStop].Depart || !Orders.NeedsOrder(run, CarelessTrain)) { return -1; }
            foreach (var itinerary in Orders.Destinations(run, CarelessTrain))
            {
                var routes = run.Layout.ItineraryAt(itinerary).Routes;
                if (run.CheckItinerary(CarelessTrain, itinerary).IsConflict && routes.Count > 1 && run.ConflictFor(routes[0], CarelessTrain).Result == RouteResult.Set) { return itinerary; }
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
