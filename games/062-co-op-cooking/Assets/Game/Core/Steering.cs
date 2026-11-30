using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 人物を台の前まで歩かせて台へ向ける入力を作る（操縦役とテストが使う）。
    /// 床のマスを 4 方向の幅優先で探し、次のマスの中心へ向かう。台の隣のマスに着いたら台の方向へ押して向きを合わせる。
    /// 相手の人物のいるマスは、ほかに道があれば避ける。
    /// </summary>
    public static class Steering
    {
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
        /// </summary>
        public static ChefInput Toward(Shift shift, int chef, int station, out bool facing)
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

            var next = NextCell(shift, chef, station);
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

        /// <summary>台の前のマスまでの道で、今のマスの次のマス（着いている・道がなければ null）。</summary>
        public static Vec? NextCell(Shift shift, int chef, int station)
        {
            var layout = shift.Layout;
            var goals = ApproachCells(layout, station);
            var start = shift.CellOf(chef);
            var other = shift.CellOf(1 - chef);
            return Search(layout, start, goals, other) ?? Search(layout, start, goals, null);
        }

        /// <summary>床のマスの間の歩く距離（マス）。届かなければ int.MaxValue。</summary>
        public static int Distance(KitchenLayout layout, Vec from, int station)
        {
            var goals = ApproachCells(layout, station);
            var dist = Flood(layout, from, null);
            var best = int.MaxValue;
            foreach (var g in goals)
            {
                var d = dist[(g.Y * layout.Width) + g.X];
                if (d >= 0 && d < best) { best = d; }
            }

            return best;
        }

        private static Vec? Search(KitchenLayout layout, Vec start, IReadOnlyList<Vec> goals, Vec? blocked)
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
                if (blocked != null && g == blocked.Value) { continue; }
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
                    if (blocked != null && n == blocked.Value && n != start) { continue; }
                    dist[(n.Y * w) + n.X] = d + 1;
                    queue.Enqueue(n);
                }
            }

            Vec? best = null;
            var bestD = int.MaxValue;
            foreach (var (dx, dy) in KitchenLayout.Neighbors)
            {
                var n = new Vec(start.X + dx, start.Y + dy);
                if (!layout.IsFloor(n.X, n.Y)) { continue; }
                var d = dist[(n.Y * w) + n.X];
                if (d >= 0 && d < bestD)
                {
                    bestD = d;
                    best = n;
                }
            }

            return best;
        }

        private static int[] Flood(KitchenLayout layout, Vec from, Vec? blocked)
        {
            var w = layout.Width;
            var dist = new int[w * layout.Height];
            for (var i = 0; i < dist.Length; i++) { dist[i] = -1; }
            if (!layout.IsFloor(from.X, from.Y)) { return dist; }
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
                    if (blocked != null && n == blocked.Value) { continue; }
                    dist[(n.Y * w) + n.X] = dist[(v.Y * w) + v.X] + 1;
                    queue.Enqueue(n);
                }
            }

            return dist;
        }
    }
}
