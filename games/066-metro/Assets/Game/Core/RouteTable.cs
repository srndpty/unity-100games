using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 経路表：形ごとに、その形の全駅を始点とする多始点 BFS で求めた「各駅から形までの停車数」（届かなければ <see cref="Unreachable"/>）。
    /// 辺は有効な（廃止予定でない）路線の隣り合う駅、重みは 1。路線が変わるたびに作り直す（6 駅 × 3 形なので全体を作り直せば足りる）。
    /// 作り直しは試合だけが行う（065：外から別の路線で作り直せると、乗客の判断と表が食い違う）。
    /// </summary>
    public sealed class RouteTable
    {
        public const int Unreachable = int.MaxValue;

        private readonly int _stations;
        private readonly int[] _dist;
        private readonly List<int>[] _neighbors;
        private readonly Queue<int> _queue = new();

        internal RouteTable(MetroRules rules)
        {
            Rules = rules;
            _stations = rules.StationCount;
            _dist = new int[MetroConfig.Shapes * _stations];
            _neighbors = new List<int>[_stations];
            for (var i = 0; i < _stations; i++) { _neighbors[i] = new List<int>(); }
            Array.Fill(_dist, Unreachable);
            for (var s = 0; s < _stations; s++) { _dist[Index(rules.ShapeOf(s), s)] = 0; }
        }

        public MetroRules Rules { get; }

        /// <summary>駅 <paramref name="station"/> から形 <paramref name="shape"/> の駅までの最小の停車数。</summary>
        public int Distance(StationShape shape, int station) => _dist[Index(shape, station)];

        public bool Reaches(StationShape shape, int station) => Distance(shape, station) != Unreachable;

        /// <summary><paramref name="from"/> から <paramref name="to"/> へ 1 駅進むと形までの停車数が真に減るか（乗る・乗り続けるの条件）。</summary>
        public bool Improves(StationShape shape, int from, int to)
        {
            var a = Distance(shape, from);
            var b = Distance(shape, to);
            return b != Unreachable && b < a;
        }

        internal void CopyTo(RouteTable other) => Array.Copy(_dist, other._dist, _dist.Length);

        /// <summary>有効な路線の駅の列から作り直す。</summary>
        internal void Compute(IReadOnlyList<MetroLine> lines)
        {
            for (var i = 0; i < _stations; i++) { _neighbors[i].Clear(); }
            foreach (var line in lines)
            {
                if (!line.IsActive) { continue; }
                var stops = line.Stops;
                for (var i = 0; i + 1 < stops.Count; i++)
                {
                    Link(stops[i], stops[i + 1]);
                    Link(stops[i + 1], stops[i]);
                }
            }

            for (var k = 0; k < MetroConfig.Shapes; k++)
            {
                var shape = (StationShape)k;
                _queue.Clear();
                for (var s = 0; s < _stations; s++)
                {
                    if (Rules.ShapeOf(s) == shape)
                    {
                        _dist[Index(shape, s)] = 0;
                        _queue.Enqueue(s);
                    }
                    else
                    {
                        _dist[Index(shape, s)] = Unreachable;
                    }
                }

                while (_queue.Count > 0)
                {
                    var s = _queue.Dequeue();
                    var d = _dist[Index(shape, s)] + 1;
                    foreach (var t in _neighbors[s])
                    {
                        if (_dist[Index(shape, t)] != Unreachable) { continue; }
                        _dist[Index(shape, t)] = d;
                        _queue.Enqueue(t);
                    }
                }
            }
        }

        private void Link(int a, int b)
        {
            if (!_neighbors[a].Contains(b)) { _neighbors[a].Add(b); }
        }

        private int Index(StationShape shape, int station) => ((int)shape * _stations) + station;
    }
}
