using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役の運転の方針（画面の入力に直す前の、どの進路をいつ設定するか）。
    /// <list type="bullet">
    /// <item>駅の番線にいる列車は、その駅に止まるなら発の予定の 1 Tick 前まで待つ（早く単線を予約して対向列車を待たせない）。</item>
    /// <item>番線を発つときは「番線 → 単線の中間の信号 → 次の駅の番線」を一度に予約する。最後の停車駅へ入るなら境界の出口まで予約する。
    /// 全部を今設定できるときだけ設定するので、単線の中や終端の駅で立ち往生しない。</item>
    /// <item>境界から入る列車・単線の中間で待つ列車は、空いている番線への進路を設定する（行き先が最後の停車駅なら出口も同じ扱い）。</item>
    /// <item>列車は次の予定の早い順に見る（遅れている列車から）。番線は番号の若い空きから。</item>
    /// </list>
    /// </summary>
    public static class DispatchPolicy
    {
        /// <summary>今設定する進路の列（設定する順。後の進路は前の進路の終わりから始まる）。</summary>
        public static IReadOnlyList<int> Decide(RailRun run) => Decide(run, null);

        /// <summary>
        /// <paramref name="allow"/> が true を返す列車だけを見て決める（null なら全ての列車）。
        /// 撮影の負けの場面とテストで「ある列車を発たせ忘れる」人を作る。
        /// </summary>
        public static IReadOnlyList<int> Decide(RailRun run, Func<RailRun, int, bool>? allow)
        {
            var decided = new List<int>();
            if (run.Status != RunStatus.Running) { return decided; }
            foreach (var train in ByUrgency(run))
            {
                if (allow != null && !allow(run, train)) { continue; }
                var chain = ChainFor(run, train);
                if (chain == null) { continue; }
                decided.AddRange(chain);

                // 同じ時点の後の列車の判断は、この列車の予約を見てから行う（設定は呼び出し側）。1 時点に 1 本ずつ決める。
                break;
            }

            return decided.AsReadOnly();
        }

        /// <summary>方針を Core に直接当てて 1 Tick 進める（測定とテスト）。</summary>
        public static void StepWith(RailRun run, Func<RailRun, IReadOnlyList<int>> decide)
        {
            for (var guard = 0; guard < run.TrainCount; guard++)
            {
                var routes = decide(run);
                if (routes.Count == 0) { break; }
                foreach (var route in routes)
                {
                    if (run.SetRoute(route).Result != RouteResult.Set) { throw new InvalidOperationException($"方針の進路 {run.Layout.RouteAt(route).Name} が拒否された"); }
                }
            }

            run.Step();
        }

        /// <summary>列車を次の予定の早い順（同じなら番号順）に並べる。</summary>
        public static IReadOnlyList<int> ByUrgency(RailRun run)
        {
            var trains = new List<int>();
            for (var t = 0; t < run.TrainCount; t++) { trains.Add(t); }
            trains.Sort((a, b) =>
            {
                var order = NextDue(run, a).CompareTo(NextDue(run, b));
                return order != 0 ? order : a.CompareTo(b);
            });
            return trains;
        }

        private static int NextDue(RailRun run, int train)
        {
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            if (view.NextStop >= schedule.Stops.Length) { return schedule.ExitTime; }
            var stop = schedule.Stops[view.NextStop];
            return view.AtStop ? stop.Depart : stop.Arrive;
        }

        /// <summary>この列車に今設定する進路の列。設定しないなら null。</summary>
        private static List<int>? ChainFor(RailRun run, int train)
        {
            var signal = run.SignalAhead(train);
            if (signal < 0) { return null; }
            var layout = run.Layout;
            var at = layout.SignalAt(signal);
            if (at.IsBoundary || run.RouteSetAt(signal) >= 0) { return null; }
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            var section = layout.SectionAt(at.Section);

            if (section.Kind == SectionKind.Platform)
            {
                // 予約しただけの番線の先はつながない（着いてから決める。先の単線を早く取って対向列車を待たせない）。
                if (view.HeadSection != at.Section) { return null; }
                var stopsHere = view.NextStop < schedule.Stops.Length && schedule.Stops[view.NextStop].Station == section.Station;
                if (stopsHere)
                {
                    // 止まる駅：着いて、発の予定の 1 Tick 前になってから。
                    if (!view.AtStop || run.Tick + 1 < schedule.Stops[view.NextStop].Depart) { return null; }
                }
            }

            var chain = new List<int>();
            return Extend(run, train, signal, LastStopAhead(run, train), false, chain) ? chain : null;
        }

        /// <summary>
        /// 信号から次の番線（か境界）まで、空いている進路をつないで chain に足す。全部つなげたら true。
        /// 単線の中間の信号で終わる進路の先もつなぐ。最後の停車駅（<paramref name="lastStation"/>）の番線に着くなら、その先の境界の出口までつなぐ（<paramref name="mustExit"/>）。
        /// </summary>
        private static bool Extend(RailRun run, int train, int signal, int lastStation, bool mustExit, List<int> chain)
        {
            var layout = run.Layout;
            foreach (var route in layout.RoutesFrom(signal))
            {
                if (run.ConflictFor(route, train).Result != RouteResult.Set || Overlaps(layout, route, chain)) { continue; }
                chain.Add(route);
                var end = layout.SignalAt(layout.RouteAt(route).To);
                var endSection = layout.SectionAt(end.Section);
                bool reached;
                if (end.IsBoundary) { reached = true; }
                else if (endSection.Kind == SectionKind.Platform && !mustExit && endSection.Station != lastStation) { reached = true; }
                else { reached = Extend(run, train, end.Id, lastStation, mustExit || (endSection.Kind == SectionKind.Platform && endSection.Station == lastStation), chain); }

                if (reached) { return true; }
                chain.RemoveAt(chain.Count - 1);
            }

            return false;
        }

        /// <summary>次の停車駅が最後の停車駅で、折り返さない（その先は退場だけ）なら、その駅。そうでなければ -1。</summary>
        private static int LastStopAhead(RailRun run, int train)
        {
            var view = run.TrainAt(train);
            var schedule = run.Schedule(train);
            var next = view.AtStop ? view.NextStop + 1 : view.NextStop;
            if (next != schedule.Stops.Length - 1 || schedule.Stops[next].Reverse) { return -1; }
            return schedule.Stops[next].Station;
        }

        private static bool Overlaps(TrackLayout layout, int route, List<int> chain)
        {
            foreach (var other in chain)
            {
                foreach (var section in layout.RouteAt(other).Sections)
                {
                    if (layout.RouteAt(route).Sections.Contains(section)) { return true; }
                }
            }

            return false;
        }
    }
}
