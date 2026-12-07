using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// 製品の固定の道路網：倉庫 2・配送先 5・交差点 14・道路 33。座標は 1600 × 900 の画面の位置（y は上向き）。
    /// 道路の長さは両端の直線距離の 1/10 を四捨五入した値（km として見せる）。山道の 2 本は 1.5 倍。
    /// </summary>
    public static class StandardMap
    {
        public static RoadMap Create()
        {
            var nodes = new List<RoadNode>
            {
                new("倉庫A", NodeKind.Depot, new Vec2i(200, 450)),
                new("倉庫B", NodeKind.Depot, new Vec2i(1400, 300)),
                new("北の町", NodeKind.Customer, new Vec2i(500, 780)),
                new("港", NodeKind.Customer, new Vec2i(1250, 780)),
                new("丘の上", NodeKind.Customer, new Vec2i(800, 120)),
                new("駅前", NodeKind.Customer, new Vec2i(850, 500)),
                new("川べり", NodeKind.Customer, new Vec2i(300, 120)),
            };

            var junctions = new[]
            {
                new Vec2i(200, 750), new Vec2i(650, 800), new Vec2i(1000, 750), new Vec2i(1450, 700),
                new Vec2i(450, 550), new Vec2i(700, 450), new Vec2i(1050, 500), new Vec2i(1250, 450),
                new Vec2i(150, 250), new Vec2i(500, 300), new Vec2i(900, 250), new Vec2i(1200, 150),
                new Vec2i(600, 120), new Vec2i(1500, 100),
            };

            for (var i = 0; i < junctions.Length; i++) { nodes.Add(new RoadNode($"交差点{i}", NodeKind.Junction, junctions[i])); }

            const int a = 0, b = 1, c1 = 2, c2 = 3, c3 = 4, c4 = 5, c5 = 6;
            const int j0 = 7, j1 = 8, j2 = 9, j3 = 10, j4 = 11, j5 = 12, j6 = 13, j7 = 14, j8 = 15, j9 = 16, j10 = 17, j11 = 18, j12 = 19, j13 = 20;
            var pairs = new (int From, int To, int Percent)[]
            {
                (a, j0, 100), (a, j4, 100), (a, j8, 100), (a, j9, 100),
                (j0, c1, 100), (c1, j1, 100), (c1, j4, 100), (j1, j2, 100), (j1, j5, 150),
                (j2, c2, 100), (j2, j6, 100), (c2, j3, 100), (j3, b, 100), (c2, j7, 100),
                (j4, j5, 100), (j5, c4, 100), (c4, j6, 100), (j6, j7, 100), (j7, b, 100),
                (j5, j9, 100), (j9, j10, 100), (j10, c4, 100), (j10, c3, 100), (c3, j12, 100),
                (j12, c5, 100), (c5, j8, 100), (j8, j9, 100), (j12, j9, 100),
                (j10, j11, 100), (j11, b, 100), (j11, j13, 100), (j13, b, 100), (j11, c3, 150),
            };

            var roads = new List<Road>(pairs.Length);
            foreach (var (from, to, percent) in pairs)
            {
                var straight = IntMath.Sqrt(Vec2i.DistanceSquared(nodes[from].Position, nodes[to].Position));
                roads.Add(new Road(from, to, IntMath.RoundDiv(straight * percent, 1000)));
            }

            return new RoadMap(nodes, roads);
        }
    }
}
