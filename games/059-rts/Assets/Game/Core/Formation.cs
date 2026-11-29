using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// 複数で動くときの目標の点：クリック位置の周りに人数分の点を格子状に広げ（近い順、通れるマスの点だけ）、
    /// 目標に近いユニットから順に、残りの点のうち自分に最も近い点を取る。1 人なら目標そのもの。
    /// </summary>
    public static class Formation
    {
        public static Vec2i[] Assign(Match match, IReadOnlyList<int> unitIds, Vec2i goal)
        {
            if (match == null) { throw new ArgumentNullException(nameof(match)); }
            if (unitIds == null) { throw new ArgumentNullException(nameof(unitIds)); }
            var result = new Vec2i[unitIds.Count];
            if (unitIds.Count == 1)
            {
                result[0] = goal;
                return result;
            }

            var maxRadius = 0;
            foreach (var id in unitIds) { maxRadius = Math.Max(maxRadius, match.Rules.Radius(match.UnitById(id)!.Kind)); }
            var side = match.UnitById(unitIds[0])!.Side;
            var slots = Slots(match.Grid, goal, unitIds.Count, (maxRadius * 2) + 32, side == 1);

            var order = new List<int>();
            for (var i = 0; i < unitIds.Count; i++) { order.Add(i); }
            order.Sort((a, b) =>
            {
                var ua = match.UnitById(unitIds[a])!;
                var ub = match.UnitById(unitIds[b])!;
                var c = Vec2i.DistanceSquared(ua.Position, goal).CompareTo(Vec2i.DistanceSquared(ub.Position, goal));
                return c != 0 ? c : ua.Id.CompareTo(ub.Id);
            });

            var taken = new bool[slots.Count];
            foreach (var i in order)
            {
                var p = match.UnitById(unitIds[i])!.Position;
                var best = -1;
                var bestD = long.MaxValue;
                for (var s = 0; s < slots.Count; s++)
                {
                    if (taken[s]) { continue; }
                    var d = Vec2i.DistanceSquared(p, slots[s]);
                    if (d < bestD)
                    {
                        best = s;
                        bestD = d;
                    }
                }

                // 点が足りなければ（周りが全てふさがっている）目標そのもの。
                if (best < 0)
                {
                    result[i] = goal;
                    continue;
                }

                taken[best] = true;
                result[i] = slots[best];
            }

            return result;
        }

        /// <summary>
        /// 目標の周りの格子の点（目標に近い順、同じ距離は y → x の順。<paramref name="mirrored"/> なら 180 度回した順）のうち、地図の中の通れるマスにある点を <paramref name="count"/> 個まで。
        /// </summary>
        public static List<Vec2i> Slots(NavGrid grid, Vec2i goal, int count, int spacing, bool mirrored = false)
        {
            if (grid == null) { throw new ArgumentNullException(nameof(grid)); }
            var candidates = new List<(long D, int J, int I)>();
            var k = (int)IntMath.SqrtCeiling(count) + 2;
            for (var j = -k; j <= k; j++)
            {
                for (var i = -k; i <= k; i++) { candidates.Add(((i * i) + (j * j), mirrored ? -j : j, mirrored ? -i : i)); }
            }

            candidates.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : a.J != b.J ? a.J.CompareTo(b.J) : a.I.CompareTo(b.I));
            var slots = new List<Vec2i>();
            foreach (var (_, oj, oi) in candidates)
            {
                var j = mirrored ? -oj : oj;
                var i = mirrored ? -oi : oi;
                var p = new Vec2i(goal.X + (i * spacing), goal.Y + (j * spacing));
                if (!grid.Passable(Space.CellOf(p.X), Space.CellOf(p.Y))) { continue; }
                slots.Add(p);
                if (slots.Count == count) { break; }
            }

            return slots;
        }
    }
}
