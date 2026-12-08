using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 列車に出せる指示（行き先の印）。画面の印・操縦役・テストが同じ関数を使う。
    /// </summary>
    public static class Orders
    {
        private static readonly IReadOnlyList<int> _none = Array.AsReadOnly(Array.Empty<int>());

        /// <summary>
        /// 列車の行き先の行程（道筋の終わりの信号から、次の駅の番線か出口まで）。線路の上にいない列車・予約のある列車・
        /// 折り返す駅へ向かっていてまだ着いていない列車（着いて向きを変えてから指示する）は空。
        /// </summary>
        public static IReadOnlyList<int> Destinations(RailRun run, int train)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            if (run.Status != RunStatus.Running || train < 0 || train >= run.TrainCount || run.BookingOf(train) >= 0) { return _none; }
            var signal = run.SignalAhead(train);
            if (signal < 0) { return _none; }
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            if (!view.AtStop && view.NextStop < schedule.Stops.Length && schedule.Stops[view.NextStop].Reverse)
            {
                var section = run.Layout.SectionAt(run.Layout.SignalAt(signal).Section);
                if (section.Kind == SectionKind.Platform && section.Station == schedule.Stops[view.NextStop].Station) { return _none; }
            }

            return run.Layout.ItinerariesFrom(signal);
        }

        /// <summary>
        /// 指示待ち：行き先を指示でき、列車の先頭が道筋の最後のセクションにいる（この先の進路がなく、このままでは止まる）。
        /// </summary>
        public static bool NeedsOrder(RailRun run, int train)
        {
            if (Destinations(run, train).Count == 0) { return false; }
            var signal = run.SignalAhead(train);
            return run.TrainAt(train).HeadSection == run.Layout.SignalAt(signal).Section;
        }

        /// <summary>予約している列車が今待っている相手の列車（予約がない・相手がいなければ -1）。</summary>
        public static int BlockedBy(RailRun run, int train)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            if (train < 0 || train >= run.TrainCount || run.BookingOf(train) < 0) { return -1; }
            var answer = run.CheckItinerary(train, run.BookingOf(train));
            return answer.IsConflict ? answer.Train : -1;
        }

        /// <summary>
        /// 予約どうしで互いを待っている 2 列車（番号の小さい方が先。なければ (-1, -1)）。どちらの予約も、相手が動かない限り開かない。
        /// 立ち往生ではない（片方の予約を取り消して別の番線へ向ければ動ける）が、放っておくと打ち切りまで動かない。
        /// 案内の範囲は 2 本の待ち合いだけ：予約ごとに最初の競合の相手（<see cref="BlockedBy"/>）だけを見るので、3 本以上の循環や、
        /// 1 つの予約を複数の列車が塞ぐ形は案内しない（製品の路線と時刻表でそれらに届くかは確かめていない）。
        /// </summary>
        public static (int First, int Second) MutualWait(RailRun run)
        {
            if (run == null) { throw new ArgumentNullException(nameof(run)); }
            for (var a = 0; a < run.TrainCount; a++)
            {
                var b = BlockedBy(run, a);
                if (b > a && BlockedBy(run, b) == a) { return (a, b); }
            }

            return (-1, -1);
        }
    }
}
