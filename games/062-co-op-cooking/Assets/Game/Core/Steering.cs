using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 人物を台の前まで歩かせて台へ向ける入力を作る（操縦役とテストが使う）。
    /// 床のマスを 4 方向の幅優先で探し、次のマスの中心へ向かう。台の隣のマスに着いたら台の方向へ押して向きを合わせる。
    /// 相手の人物のいるマス（と、譲る側なら相手が次に入るマス）は、ほかに道があれば避ける。
    /// 地形だけの距離場は地図が変わらないので、始点のマスごとに 1 度だけ求めて使い回す。
    /// </summary>
    public static class Steering
    {
        private static readonly ConditionalWeakTable<KitchenLayout, int[]?[]> _staticFields = new();

        /// <summary>台の前に立つマス（台に 4 方向で隣り合う床）。</summary>
        public static IReadOnlyList<Vec> ApproachCells(KitchenLayout layout, int station)
        {
            var spot = layout.Stations[station];
            var list = new List<Vec>();
            foreach (var (dx, dy) in KitchenLayout.Neighbors)
            {
                if (layout.IsFloor(spot.Column + dx, spot.Row + dy)) { list.Add(new Vec(spot.Column + dx, spot.Row + dy)); }
            }

            return list;
        }

        /// <summary>
        /// 台 <paramref name="station"/> へ向かう 1 Tick の移動。もう向いていれば <paramref name="facing"/> が true で移動なし。
        /// <paramref name="yieldTo"/> は相手が次に入る予定のマス（譲る側だけが渡す）。
        /// </summary>
        public static ChefInput Toward(Shift shift, int chef, int station, out bool facing, Vec? yieldTo = null)
        {
            facing = shift.TargetStation(chef) == station;
            if (facing) { return ChefInput.None; }
            var layout = shift.Layout;
            var spot = layout.Stations[station];
            var cell = shift.CellOf(chef);
            if (Math.Abs(cell.X - spot.Column) + Math.Abs(cell.Y - spot.Row) == 1)
            {
                return new ChefInput(spot.Column - cell.X, spot.Row - cell.Y, false, false);
            }

            var next = NextCell(shift, chef, station, yieldTo);
            if (next == null) { return ChefInput.None; }
            return TowardCell(shift.Chefs[chef].Body, next.Value, shift.ChefSpeed);
        }

        /// <summary>マス <paramref name="target"/> の中心へ向かう入力（着いていれば移動なし）。</summary>
        public static ChefInput TowardCell(Box body, Vec target, int speed)
        {
            var cx = body.X + (body.Width / 2);
            var cy = body.Y + (body.Height / 2);
            var tx = (target.X * Units.Tile) + (Units.Tile / 2);
            var ty = (target.Y * Units.Tile) + (Units.Tile / 2);
            var slack = Math.Max(1, speed / 2);
            var dx = Math.Abs(tx - cx) <= slack ? 0 : Math.Sign(tx - cx);
            var dy = Math.Abs(ty - cy) <= slack ? 0 : Math.Sign(ty - cy);
            return new ChefInput(dx, dy, false, false);
        }

        /// <summary>
        /// 台の前のマスまでの道で、今のマスの次のマス（着いている・道がなければ null）。
        /// 相手のマスと <paramref name="yieldTo"/> を避ける道、相手のマスだけを避ける道、避けない道の順に探す。
        /// </summary>
        public static Vec? NextCell(Shift shift, int chef, int station, Vec? yieldTo = null)
        {
            var layout = shift.Layout;
            var goals = ApproachCells(layout, station);
            var start = shift.CellOf(chef);
            var other = shift.CellOf(1 - chef);
            if (yieldTo != null)
            {
                var both = Search(layout, start, goals, other, yieldTo);
                if (both != null) { return both; }
            }

            return Search(layout, start, goals, other, null) ?? Search(layout, start, goals, null, null);
        }

        /// <summary>床のマス <paramref name="goal"/> までの道で、今のマスの次のマス（着いている・道がなければ null）。相手のマスは、ほかに道があれば避ける。</summary>
        public static Vec? NextCellTo(Shift shift, int chef, Vec goal)
        {
            var goals = new[] { goal };
            var start = shift.CellOf(chef);
            return Search(shift.Layout, start, goals, shift.CellOf(1 - chef), null) ?? Search(shift.Layout, start, goals, null, null);
        }

        /// <summary>床のマスの間の歩く距離（マス）。届かなければ int.MaxValue。地形だけの距離場を使い回す。</summary>
        public static int Distance(KitchenLayout layout, Vec from, int station)
        {
            if (!layout.IsFloor(from.X, from.Y)) { return int.MaxValue; }
            var dist = StaticField(layout, from);
            var best = int.MaxValue;
            var spot = layout.Stations[station];
            foreach (var (dx, dy) in KitchenLayout.Neighbors)
            {
                var x = spot.Column + dx;
                var y = spot.Row + dy;
                if (!layout.IsFloor(x, y)) { continue; }
                var d = dist[(y * layout.Width) + x];
                if (d >= 0 && d < best) { best = d; }
            }

            return best;
        }

        private static int[] StaticField(KitchenLayout layout, Vec from)
        {
            var fields = _staticFields.GetValue(layout, l => new int[]?[l.Width * l.Height]);
            var i = (from.Y * layout.Width) + from.X;
            return fields[i] ??= Flood(layout, from);
        }

        private static bool Blocked(Vec n, Vec? a, Vec? b) => (a != null && n == a.Value) || (b != null && n == b.Value);

        private static Vec? Search(KitchenLayout layout, Vec start, IReadOnlyList<Vec> goals, Vec? blockA, Vec? blockB)
        {
            if (!layout.IsFloor(start.X, start.Y)) { return null; }
            foreach (var g in goals)
            {
                if (g == start) { return null; }
            }

            // ゴールから幅優先で距離を求め、今のマスの隣で距離の小さいマスへ（同点は Neighbors の順）
            var w = layout.Width;
            var dist = new int[w * layout.Height];
            for (var i = 0; i < dist.Length; i++) { dist[i] = -1; }
            var queue = new Queue<Vec>();
            foreach (var g in goals)
            {
                if (Blocked(g, blockA, blockB)) { continue; }
                dist[(g.Y * w) + g.X] = 0;
                queue.Enqueue(g);
            }

            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                var d = dist[(v.Y * w) + v.X];
                foreach (var (dx, dy) in KitchenLayout.Neighbors)
                {
                    var n = new Vec(v.X + dx, v.Y + dy);
                    if (!layout.IsFloor(n.X, n.Y) || dist[(n.Y * w) + n.X] >= 0) { continue; }
                    if (n != start && Blocked(n, blockA, blockB)) { continue; }
                    dist[(n.Y * w) + n.X] = d + 1;
                    queue.Enqueue(n);
                }
            }

            Vec? best = null;
            var bestD = int.MaxValue;
            foreach (var (dx, dy) in KitchenLayout.Neighbors)
            {
                var n = new Vec(start.X + dx, start.Y + dy);
                if (!layout.IsFloor(n.X, n.Y) || Blocked(n, blockA, blockB)) { continue; }
                var d = dist[(n.Y * w) + n.X];
                if (d >= 0 && d < bestD)
                {
                    bestD = d;
                    best = n;
                }
            }

            return best;
        }

        private static int[] Flood(KitchenLayout layout, Vec from)
        {
            var w = layout.Width;
            var dist = new int[w * layout.Height];
            for (var i = 0; i < dist.Length; i++) { dist[i] = -1; }
            dist[(from.Y * w) + from.X] = 0;
            var queue = new Queue<Vec>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                foreach (var (dx, dy) in KitchenLayout.Neighbors)
                {
                    var n = new Vec(v.X + dx, v.Y + dy);
                    if (!layout.IsFloor(n.X, n.Y) || dist[(n.Y * w) + n.X] >= 0) { continue; }
                    dist[(n.Y * w) + n.X] = dist[(v.Y * w) + v.X] + 1;
                    queue.Enqueue(n);
                }
            }

            return dist;
        }
    }
}
