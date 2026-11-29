using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 通れるかどうかの静的な格子（岩・資源・建物と基礎）。変わるたびに <see cref="Version"/> を進め、古い版で引いた経路は次に使うときに引き直す。
    /// ユニットは格子に入れない（ユニットどうしは押し合いで避ける）。
    /// </summary>
    public sealed class NavGrid
    {
        private readonly bool[] _rock;
        private readonly int[] _occupant;

        public NavGrid(MapData map)
        {
            if (map == null) { throw new ArgumentNullException(nameof(map)); }
            Width = map.Width;
            Height = map.Height;
            _rock = new bool[Width * Height];
            _occupant = new int[Width * Height];
            for (var i = 0; i < _occupant.Length; i++) { _occupant[i] = -1; }
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++) { _rock[(y * Width) + x] = map.IsRock(x, y); }
            }
        }

        public int Width { get; }

        public int Height { get; }

        public int Count => Width * Height;

        /// <summary>格子が変わった回数。</summary>
        public int Version { get; private set; }

        public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public int Index(int x, int y) => (y * Width) + x;

        public bool IsRock(int x, int y) => _rock[Index(x, y)];

        /// <summary>そのマスを占める資源・建物の ID（無ければ -1）。</summary>
        public int Occupant(int x, int y) => _occupant[Index(x, y)];

        /// <summary>通れるか（地図の外は通れない）。</summary>
        public bool Passable(int x, int y) => Inside(x, y) && !_rock[Index(x, y)] && _occupant[Index(x, y)] < 0;

        /// <summary>矩形の全てのマスが地図の中で、岩も資源も建物もないか。</summary>
        public bool IsFree(CellRect r)
        {
            for (var y = r.Y; y < r.Top; y++)
            {
                for (var x = r.X; x < r.Right; x++)
                {
                    if (!Passable(x, y)) { return false; }
                }
            }

            return true;
        }

        /// <summary>格子の全て（大きさ・岩・占める物・版）をハッシュに混ぜる（初期の地形が違う試合も区別する）。</summary>
        internal void MixInto(ref StateHash h)
        {
            h.Mix(Width);
            h.Mix(Height);
            h.Mix(Version);
            for (var i = 0; i < _rock.Length; i++)
            {
                h.Mix(_rock[i]);
                h.Mix(_occupant[i]);
            }
        }

        internal void Occupy(CellRect r, int id)
        {
            for (var y = r.Y; y < r.Top; y++)
            {
                for (var x = r.X; x < r.Right; x++) { _occupant[Index(x, y)] = id; }
            }

            Version++;
        }

        internal void Release(CellRect r, int id)
        {
            for (var y = r.Y; y < r.Top; y++)
            {
                for (var x = r.X; x < r.Right; x++)
                {
                    if (_occupant[Index(x, y)] == id) { _occupant[Index(x, y)] = -1; }
                }
            }

            Version++;
        }
    }

    /// <summary>経路の目標：1 つのマス、または矩形（建物・資源）に隣り合う（8 近傍）通れるマス。</summary>
    public readonly struct PathGoal
    {
        private PathGoal(bool isRect, int x, int y, CellRect rect)
        {
            IsRect = isRect;
            X = x;
            Y = y;
            Rect = rect;
        }

        public bool IsRect { get; }

        public int X { get; }

        public int Y { get; }

        public CellRect Rect { get; }

        public static PathGoal Cell(int x, int y) => new(false, x, y, default);

        public static PathGoal Beside(CellRect rect) => new(true, 0, 0, rect);

        public bool IsGoal(NavGrid grid, int x, int y) => IsRect ? grid.Passable(x, y) && Rect.Chebyshev(x, y) == 1 : x == X && y == Y;

        /// <summary>目標までのマスの距離（8 近傍、直進 10・斜め 14）。矩形なら矩形の最も近いマスまで。</summary>
        public int Distance(int x, int y)
        {
            int tx, ty;
            if (IsRect)
            {
                tx = IntMath.Clamp(x, Rect.X, Rect.Right - 1);
                ty = IntMath.Clamp(y, Rect.Y, Rect.Top - 1);
            }
            else
            {
                tx = X;
                ty = Y;
            }

            return PathFinder.Octile(Math.Abs(x - tx), Math.Abs(y - ty));
        }

        /// <summary>A* の推定（許容的）。矩形は隣のマスで止まるので、斜め 1 歩ぶん引く。</summary>
        public int Heuristic(int x, int y) => IsRect ? Math.Max(0, Distance(x, y) - PathFinder.Diagonal) : Distance(x, y);
    }

    /// <summary>
    /// 格子の A*（8 近傍・角抜けなし・直進 10・斜め 14）。届かない目標は、届く中で目標に最も近いマス（距離 → 費用 → 番号）へ置き換える。
    /// 作業用の配列を使い回す（同時に 1 つの探索だけ）。
    /// </summary>
    public sealed class PathFinder
    {
        public const int Straight = 10;
        public const int Diagonal = 14;

        private static readonly int[] _dx = { 1, 0, -1, 0, 1, -1, -1, 1 };
        private static readonly int[] _dy = { 0, 1, 0, -1, 1, 1, -1, -1 };

        private int[] _g = Array.Empty<int>();
        private int[] _parent = Array.Empty<int>();
        private int[] _stamp = Array.Empty<int>();
        private bool[] _closed = Array.Empty<bool>();
        private int _current;
        private readonly List<long> _heap = new();

        public static int Octile(int dx, int dy) => (Straight * Math.Max(dx, dy)) + ((Diagonal - Straight) * Math.Min(dx, dy));

        /// <summary>探索で閉じたマスの数（計測用）。</summary>
        public int Expanded { get; private set; }

        /// <summary>
        /// 開始のマスから目標への経路のマスの列（開始を除く）を <paramref name="cells"/> に入れ、目標に届いたかを返す。
        /// <paramref name="cost"/> は列の費用。開始のマスがふさがっていても、そこから隣へは出られる。
        /// <paramref name="mirrored"/> なら同点のマスの番号を 180 度回した番号で比べる（点対称の面で、陣営 1 の経路が陣営 0 の経路を回した形になる）。
        /// </summary>
        public bool Find(NavGrid grid, int startX, int startY, PathGoal goal, List<int> cells, out int cost, bool mirrored = false)
        {
            _mirrored = mirrored;
            _count = grid?.Count ?? 0;
            if (grid == null) { throw new ArgumentNullException(nameof(grid)); }
            if (cells == null) { throw new ArgumentNullException(nameof(cells)); }
            if (!grid.Inside(startX, startY)) { throw new ArgumentOutOfRangeException(nameof(startX), $"開始 ({startX}, {startY}) が地図の外"); }
            Prepare(grid.Count);
            cells.Clear();
            _heap.Clear();
            Expanded = 0;
            var w = grid.Width;
            var start = grid.Index(startX, startY);
            Touch(start, 0, -1);
            Push(goal.Heuristic(startX, startY), goal.Distance(startX, startY), start);
            var best = start;
            var bestDistance = goal.Distance(startX, startY);
            var reached = -1;
            while (_heap.Count > 0)
            {
                var key = Pop();
                var index = Order((int)(key & 0xFFFFF));
                if (_closed[index]) { continue; }
                _closed[index] = true;
                Expanded++;
                var x = index % w;
                var y = index / w;
                if (goal.IsGoal(grid, x, y)) { reached = index; break; }
                var distance = goal.Distance(x, y);
                if (distance < bestDistance || (distance == bestDistance && (_g[index] < _g[best] || (_g[index] == _g[best] && Order(index) < Order(best)))))
                {
                    best = index;
                    bestDistance = distance;
                }

                for (var d = 0; d < 8; d++)
                {
                    var nx = x + _dx[d];
                    var ny = y + _dy[d];
                    if (!grid.Passable(nx, ny)) { continue; }
                    if (d >= 4 && (!grid.Passable(x + _dx[d], y) || !grid.Passable(x, y + _dy[d]))) { continue; }
                    var n = grid.Index(nx, ny);
                    var g = _g[index] + (d >= 4 ? Diagonal : Straight);
                    if (_stamp[n] == _current && (_closed[n] || _g[n] <= g)) { continue; }
                    Touch(n, g, index);
                    Push(g + goal.Heuristic(nx, ny), goal.Distance(nx, ny), n);
                }
            }

            var end = reached >= 0 ? reached : best;
            cost = _g[end];
            for (var i = end; i != start; i = _parent[i]) { cells.Add(i); }
            cells.Reverse();
            return reached >= 0;
        }

        private bool _mirrored;
        private int _count;

        /// <summary>同点を比べる番号（回した番号は同じ式で元に戻る）。</summary>
        private int Order(int index) => _mirrored ? _count - 1 - index : index;

        private void Prepare(int count)
        {
            if (_g.Length != count)
            {
                _g = new int[count];
                _parent = new int[count];
                _stamp = new int[count];
                _closed = new bool[count];
                _current = 0;
            }

            _current++;
        }

        private void Touch(int index, int g, int parent)
        {
            if (_stamp[index] != _current)
            {
                _stamp[index] = _current;
                _closed[index] = false;
            }

            _g[index] = g;
            _parent[index] = parent;
        }

        // 鍵 = f（上位）・目標への距離・マスの番号。同じ f なら目標に近い方、さらに番号の小さい方（決まった順）。
        private void Push(int f, int h, int index)
        {
            var key = ((long)f << 40) | ((long)h << 20) | (uint)Order(index);
            _heap.Add(key);
            var i = _heap.Count - 1;
            while (i > 0)
            {
                var p = (i - 1) / 2;
                if (_heap[p] <= key) { break; }
                _heap[i] = _heap[p];
                i = p;
            }

            _heap[i] = key;
        }

        private long Pop()
        {
            var top = _heap[0];
            var last = _heap[_heap.Count - 1];
            _heap.RemoveAt(_heap.Count - 1);
            if (_heap.Count == 0) { return top; }
            var i = 0;
            while (true)
            {
                var l = (i * 2) + 1;
                if (l >= _heap.Count) { break; }
                var r = l + 1;
                var c = r < _heap.Count && _heap[r] < _heap[l] ? r : l;
                if (_heap[c] >= last) { break; }
                _heap[i] = _heap[c];
                i = c;
            }

            _heap[i] = last;
            return top;
        }
    }

    /// <summary>マスの列を、体の大きさで通れる見通しで間引いた点の列にする。</summary>
    public static class PathSmoother
    {
        /// <summary>見通しを確かめる刻み。</summary>
        public const int SampleStep = 128;

        /// <summary>
        /// <paramref name="from"/> から <paramref name="cells"/> の中心をたどり <paramref name="final"/> で終わる点の列を、見通しの届く最も遠い点へ飛ばして <paramref name="output"/> に入れる。
        /// </summary>
        public static void Build(NavGrid grid, Vec2i from, List<int> cells, Vec2i final, int radius, List<Vec2i> output)
        {
            if (grid == null) { throw new ArgumentNullException(nameof(grid)); }
            if (cells == null) { throw new ArgumentNullException(nameof(cells)); }
            if (output == null) { throw new ArgumentNullException(nameof(output)); }
            output.Clear();
            var count = cells.Count + 1;
            Vec2i At(int i) => i < cells.Count ? Space.Center(cells[i] % grid.Width, cells[i] / grid.Width) : final;
            var anchor = from;
            var next = 0;
            while (next < count)
            {
                // 見通しの届く最も遠い点（届かなくても次の点へは進む）。
                var far = next;
                for (var j = count - 1; j > next; j--)
                {
                    if (Clear(grid, anchor, At(j), radius)) { far = j; break; }
                }

                anchor = At(far);
                output.Add(anchor);
                next = far + 1;
            }
        }

        /// <summary>半径 <paramref name="radius"/> の箱を a から b まで動かして、通れないマスに触れないか。</summary>
        public static bool Clear(NavGrid grid, Vec2i a, Vec2i b, int radius)
        {
            if (grid == null) { throw new ArgumentNullException(nameof(grid)); }
            var dx = (long)b.X - a.X;
            var dy = (long)b.Y - a.Y;
            var steps = (int)(Math.Max(Math.Abs(dx), Math.Abs(dy)) / SampleStep) + 1;
            for (var i = 0; i <= steps; i++)
            {
                var px = (int)(a.X + (dx * i / steps));
                var py = (int)(a.Y + (dy * i / steps));
                var x0 = Space.CellOf(px - radius);
                var x1 = Space.CellOf(px + radius - 1);
                var y0 = Space.CellOf(py - radius);
                var y1 = Space.CellOf(py + radius - 1);
                for (var y = y0; y <= y1; y++)
                {
                    for (var x = x0; x <= x1; x++)
                    {
                        if (!grid.Passable(x, y)) { return false; }
                    }
                }
            }

            return true;
        }
    }
}
