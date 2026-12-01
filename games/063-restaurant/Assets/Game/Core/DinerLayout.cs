using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>席 1 卓。<see cref="Node"/> は給仕が立って作業する通路の節点。</summary>
    public readonly struct TableSpot
    {
        public TableSpot(Vec2i center, int seats, int node)
        {
            Center = center;
            Seats = seats;
            Node = node;
        }

        public Vec2i Center { get; }

        public int Seats { get; }

        public int Node { get; }
    }

    /// <summary>
    /// 店の配置（固定の 1 面）。座標は整数の単位で、1 マス = <see cref="Cell"/> 単位、画面は 16 × 9 マス（原点は左下、y は上向き）。
    /// 給仕は通路の節点グラフを歩く。辺は全て軸に平行で、長さは座標の差（マンハッタン距離と一致する）。
    /// 最短経路は全点対の表（Floyd–Warshall、同じ長さなら番号の小さい経由点）を作ったときに 1 度だけ求める。
    /// </summary>
    public sealed class DinerLayout
    {
        public const int Cell = 256;
        public const int Columns = 16;
        public const int Rows = 9;

        public const int HostNode = 0;
        public const int ReturnNode = 9;
        public const int PassNode = 10;

        private readonly Vec2i[] _nodes;
        private readonly int[] _dist;
        private readonly int[] _next;

        private DinerLayout(Vec2i[] nodes, (int A, int B)[] edges, TableSpot[] tables, Vec2i[] queueSlots, Vec2i[] passSlots, Vec2i returnSpot, Vec2i chefSpot, Vec2i door)
        {
            _nodes = nodes;
            var n = nodes.Length;
            foreach (var (a, b) in edges)
            {
                if (a < 0 || a >= n || b < 0 || b >= n || a == b) { throw new ArgumentException($"辺 {a}-{b} の端が不正です。"); }
                if (nodes[a].X != nodes[b].X && nodes[a].Y != nodes[b].Y) { throw new ArgumentException($"辺 {a}-{b} が軸に平行ではありません。"); }
            }

            Edges = Array.AsReadOnly(edges);
            Tables = Array.AsReadOnly(tables);
            QueueSlots = Array.AsReadOnly(queueSlots);
            PassSlots = Array.AsReadOnly(passSlots);
            ReturnSpot = returnSpot;
            ChefSpot = chefSpot;
            Door = door;
            Nodes = Array.AsReadOnly(nodes);

            const int inf = int.MaxValue / 4;
            _dist = new int[n * n];
            _next = new int[n * n];
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    _dist[(i * n) + j] = i == j ? 0 : inf;
                    _next[(i * n) + j] = i == j ? j : -1;
                }
            }

            foreach (var (a, b) in edges)
            {
                var len = Manhattan(nodes[a], nodes[b]);
                _dist[(a * n) + b] = len;
                _dist[(b * n) + a] = len;
                _next[(a * n) + b] = b;
                _next[(b * n) + a] = a;
            }

            for (var k = 0; k < n; k++)
            {
                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++)
                    {
                        var via = _dist[(i * n) + k] + _dist[(k * n) + j];
                        if (via < _dist[(i * n) + j])
                        {
                            _dist[(i * n) + j] = via;
                            _next[(i * n) + j] = _next[(i * n) + k];
                        }
                    }
                }
            }

            for (var i = 0; i < _dist.Length; i++)
            {
                if (_dist[i] >= inf) { throw new ArgumentException("通路がつながっていません。"); }
            }

            foreach (var t in tables)
            {
                if (t.Node < 0 || t.Node >= n) { throw new ArgumentException("席の節点が不正です。"); }
            }
        }

        public ReadOnlyCollection<Vec2i> Nodes { get; }

        public ReadOnlyCollection<(int A, int B)> Edges { get; }

        public ReadOnlyCollection<TableSpot> Tables { get; }

        /// <summary>行列の並ぶ位置。0 が先頭。</summary>
        public ReadOnlyCollection<Vec2i> QueueSlots { get; }

        /// <summary>料理口の皿置き。</summary>
        public ReadOnlyCollection<Vec2i> PassSlots { get; }

        public Vec2i ReturnSpot { get; }

        public Vec2i ChefSpot { get; }

        public Vec2i Door { get; }

        /// <summary>動きを決める配置（節点・通路・席・行列と料理口の枠の数）の指紋。</summary>
        public uint Fingerprint()
        {
            var h = TileMotion.StateHash.Start();
            h.Mix(Nodes.Count);
            foreach (var n in Nodes)
            {
                h.Mix(n.X);
                h.Mix(n.Y);
            }

            h.Mix(Edges.Count);
            foreach (var (a, b) in Edges)
            {
                h.Mix(a);
                h.Mix(b);
            }

            h.Mix(Tables.Count);
            foreach (var t in Tables)
            {
                h.Mix(t.Center.X);
                h.Mix(t.Center.Y);
                h.Mix(t.Seats);
                h.Mix(t.Node);
            }

            h.Mix(QueueSlots.Count);
            h.Mix(PassSlots.Count);
            return h.Value;
        }

        public int MaxSeats
        {
            get
            {
                var max = 0;
                foreach (var t in Tables) { max = Math.Max(max, t.Seats); }
                return max;
            }
        }

        /// <summary>既定の店：4 人席 3 卓（上の列）と 2 人席 3 卓（下の列）、左に行列、右上に料理口。</summary>
        public static DinerLayout Default()
        {
            static Vec2i C(int x2, int y2) => new(x2 * Cell / 2, y2 * Cell / 2);

            var nodes = new[]
            {
                C(5, 12),  // 0 案内（行列の先頭の横）
                C(5, 6),   // 1
                C(9, 6),   // 2 1 列目の席
                C(13, 6),  // 3
                C(17, 6),  // 4 2 列目の席
                C(21, 6),  // 5
                C(25, 6),  // 6 3 列目の席
                C(29, 6),  // 7
                C(13, 12), // 8
                C(21, 12), // 9 返却口
                C(29, 12), // 10 料理口
            };
            var edges = new[] { (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 6), (6, 7), (7, 10), (0, 8), (8, 9), (9, 10), (3, 8), (5, 9) };
            var tables = new[]
            {
                new TableSpot(C(9, 9), 4, 2),
                new TableSpot(C(17, 9), 4, 4),
                new TableSpot(C(25, 9), 4, 6),
                new TableSpot(C(9, 3), 2, 2),
                new TableSpot(C(17, 3), 2, 4),
                new TableSpot(C(25, 3), 2, 6),
            };
            var queue = new[] { C(2, 13), C(2, 11), C(2, 9), C(2, 7), C(2, 5) };
            var pass = new[] { C(23, 15), C(25, 15), C(27, 15), C(29, 15) };
            return new DinerLayout(nodes, edges, tables, queue, pass, C(21, 15), C(26, 17), C(2, 2));
        }

        public static int Manhattan(Vec2i a, Vec2i b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

        /// <summary>節点 a から b への最短の距離。</summary>
        public int Distance(int a, int b) => _dist[(a * _nodes.Length) + b];

        /// <summary>a から b へ向かうときに次に通る節点（a == b なら b）。</summary>
        public int NextHop(int a, int b) => _next[(a * _nodes.Length) + b];

        /// <summary>a から b までの経路（a を含まず b を含む）。</summary>
        public List<int> Route(int a, int b)
        {
            var list = new List<int>();
            var cur = a;
            while (cur != b)
            {
                cur = NextHop(cur, b);
                list.Add(cur);
            }

            return list;
        }

        /// <summary>席のクリック判定の範囲（椅子を含む）。</summary>
        public Rect TableArea(int table)
        {
            var t = Tables[table];
            var hw = Cell * 9 / 10;
            var hh = t.Seats > 2 ? Cell * 9 / 10 : Cell * 7 / 10;
            return new Rect(t.Center.X - hw, t.Center.Y - hh, t.Center.X + hw, t.Center.Y + hh);
        }

        /// <summary>行列の 1 組のクリック判定の範囲（隣の枠と重ならない）。</summary>
        public Rect QueueArea(int slot)
        {
            var c = QueueSlots[slot];
            return new Rect(c.X - (Cell * 9 / 10), c.Y - (Cell / 2) + 1, c.X + (Cell * 9 / 10), c.Y + (Cell / 2) - 1);
        }

        public Rect PassArea(int slot)
        {
            var c = PassSlots[slot];
            const int half = (Cell / 2) - 1;
            return new Rect(c.X - half, c.Y - half, c.X + half, c.Y + half);
        }
    }
}
