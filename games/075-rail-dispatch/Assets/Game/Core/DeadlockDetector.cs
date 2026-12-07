using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 立ち往生（デッドロック）の検出。
    /// 「待っている列車」＝ 進路が増えなければ動けず、道筋の終わりの信号（境界でない）で次の進路を待つ列車：先頭が道筋の終わりにちょうど着いたか、
    /// 停車していて先のセクションがなく発てない（折り返した直後は先頭が番線の途中で止まる）。
    /// 立ち往生の集合 S は次を満たす最大の集合：S の各列車は待っていて、その信号から出る全ての進路が
    /// 「S の列車が持つセクションを通る」か「通る単線区間に S の列車が反対向きで持つセクションがある」。
    /// S の列車は動けないので持つセクションは解放されず、S の進路は永久に設定できない（検出は健全）。
    /// 待っている全ての列車から始め、塞がれていない進路が 1 つでもある列車を外すことを、外す列車がなくなるまで繰り返す。
    /// 予約を持つ列車・入線前の列車・退場する列車は動けるので S に入れない。
    /// </summary>
    public static class DeadlockDetector
    {
        /// <param name="layout">路線。</param>
        /// <param name="owners">セクションごとの持ち主の列車（空きは -1）。</param>
        /// <param name="headings">列車ごとの向き。</param>
        /// <param name="waitingAt">列車ごとの待っている信号（待っていなければ -1）。</param>
        /// <returns>立ち往生の列車（番号の順）。なければ空。</returns>
        public static IReadOnlyList<int> Find(TrackLayout layout, IReadOnlyList<int> owners, IReadOnlyList<Heading> headings, IReadOnlyList<int> waitingAt)
        {
            var inSet = new bool[waitingAt.Count];
            for (var t = 0; t < inSet.Length; t++) { inSet[t] = waitingAt[t] >= 0; }

            var changed = true;
            while (changed)
            {
                changed = false;
                for (var t = 0; t < inSet.Length; t++)
                {
                    if (!inSet[t]) { continue; }
                    foreach (var route in layout.RoutesFrom(waitingAt[t]))
                    {
                        if (Blocked(layout, layout.RouteAt(route), owners, headings, inSet)) { continue; }
                        inSet[t] = false;
                        changed = true;
                        break;
                    }
                }
            }

            var stuck = new List<int>();
            for (var t = 0; t < inSet.Length; t++)
            {
                if (inSet[t]) { stuck.Add(t); }
            }

            return stuck.AsReadOnly();
        }

        /// <summary>進路が S の列車に永久に塞がれているか。</summary>
        public static bool Blocked(TrackLayout layout, Route route, IReadOnlyList<int> owners, IReadOnlyList<Heading> headings, IReadOnlyList<bool> inSet)
        {
            foreach (var section in route.Sections)
            {
                var owner = owners[section];
                if (owner >= 0 && inSet[owner]) { return true; }
                var group = layout.SectionAt(section).Group;
                if (group < 0) { continue; }
                for (var s = 0; s < layout.SectionCount; s++)
                {
                    var other = owners[s];
                    if (other >= 0 && inSet[other] && layout.SectionAt(s).Group == group && headings[other] != route.Heading) { return true; }
                }
            }

            return false;
        }
    }
}
