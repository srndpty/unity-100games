using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>歩ける・入る費用を経路に教える口。</summary>
    internal interface IWalkGrid
    {
        int CellCount { get; }

        bool Walkable(int cell);

        /// <summary>そのマスへ入る Tick。</summary>
        int EnterCost(int cell);

        /// <summary>上・右・下・左の d 番目の隣（地図の外は −1）。</summary>
        int Neighbor(int cell, int d);
    }

    /// <summary>
    /// 1 つの始点からの歩く Tick の距離場（ダイクストラ法）。同点はマスの番号の小さい方を先に確定するので、結果は決定的。
    /// 候補の距離を O(1) で引け、経路はたどった前のマスから作る。
    /// </summary>
    internal sealed class PathField
    {
        public const int Unreachable = int.MaxValue;

        private readonly int[] _dist;
        private readonly int[] _prev;
        private readonly List<long> _heap = new();

        public PathField(int cellCount)
        {
            _dist = new int[cellCount];
            _prev = new int[cellCount];
        }

        public int Origin { get; private set; } = -1;

        public int DistanceTo(int cell) => _dist[cell];

        public bool Reaches(int cell) => _dist[cell] != Unreachable;

        /// <summary>対象の隣（上・右・下・左）のうち一番近いマス（同点は方向の順）と距離。届かなければ (−1, Unreachable)。</summary>
        public (int Cell, int Distance) NearestNeighborOf(IWalkGrid grid, int target)
        {
            var best = -1;
            var bestDist = Unreachable;
            for (var d = 0; d < 4; d++)
            {
                var n = grid.Neighbor(target, d);
                if (n < 0 || _dist[n] >= bestDist) { continue; }
                best = n;
                bestDist = _dist[n];
            }

            return (best, bestDist);
        }

        public void Compute(IWalkGrid grid, int origin)
        {
            Origin = origin;
            Array.Fill(_dist, Unreachable);
            Array.Fill(_prev, -1);
            _heap.Clear();
            _dist[origin] = 0;
            Push(origin);
            while (_heap.Count > 0)
            {
                var key = Pop();
                var cell = (int)(key & 0xFFFF);
                var dist = (int)(key >> 16);
                if (dist != _dist[cell]) { continue; }
                for (var d = 0; d < 4; d++)
                {
                    var n = grid.Neighbor(cell, d);
                    if (n < 0 || !grid.Walkable(n)) { continue; }
                    var nd = dist + grid.EnterCost(n);
                    if (nd >= _dist[n]) { continue; }
                    _dist[n] = nd;
                    _prev[n] = cell;
                    Push(n);
                }
            }
        }

        /// <summary>始点から goal までの経路（始点を含まず goal を含む。始点が goal なら空）。届かなければ null。</summary>
        public List<int>? PathTo(int goal)
        {
            if (goal < 0 || _dist[goal] == Unreachable) { return null; }
            var path = new List<int>();
            for (var c = goal; c != Origin; c = _prev[c]) { path.Add(c); }
            path.Reverse();
            return path;
        }

        private void Push(int cell)
        {
            _heap.Add(((long)_dist[cell] << 16) | (uint)cell);
            var i = _heap.Count - 1;
            while (i > 0)
            {
                var p = (i - 1) / 2;
                if (_heap[p] <= _heap[i]) { break; }
                (_heap[p], _heap[i]) = (_heap[i], _heap[p]);
                i = p;
            }
        }

        private long Pop()
        {
            var top = _heap[0];
            var last = _heap.Count - 1;
            _heap[0] = _heap[last];
            _heap.RemoveAt(last);
            var i = 0;
            while (true)
            {
                var l = (2 * i) + 1;
                var r = l + 1;
                var m = i;
                if (l < _heap.Count && _heap[l] < _heap[m]) { m = l; }
                if (r < _heap.Count && _heap[r] < _heap[m]) { m = r; }
                if (m == i) { break; }
                (_heap[m], _heap[i]) = (_heap[i], _heap[m]);
                i = m;
            }

            return top;
        }
    }
}
