using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>
    /// 円の体の移動：経路の点へ進む・通れないマスからの押し出し・ユニットどうしの押し合い。全て整数。
    /// 前提（設定の検証で保証）：半径はマスの半分より小さく、1 Tick の移動と押し合いの量はそれぞれ半径以下。
    /// そのため 1 回ずつ壁で解決すれば、中心が通れないマスへ入らない。
    /// </summary>
    public static class Steering
    {
        /// <summary>
        /// 体を通れないマス（地図の外を含む）から押し出す。通れないマスの中へ中心が入っていない前提で、各マスの最も近い点から半径だけ離す。
        /// </summary>
        public static Vec2i ResolveWalls(NavGrid grid, Vec2i p, int radius)
        {
            if (grid == null) { throw new ArgumentNullException(nameof(grid)); }
            var maxX = (grid.Width * Space.Cell) - radius;
            var maxY = (grid.Height * Space.Cell) - radius;
            for (var pass = 0; pass < 2; pass++)
            {
                p = new Vec2i(IntMath.Clamp(p.X, radius, maxX), IntMath.Clamp(p.Y, radius, maxY));
                var x0 = Space.CellOf(p.X - radius);
                var x1 = Space.CellOf(p.X + radius);
                var y0 = Space.CellOf(p.Y - radius);
                var y1 = Space.CellOf(p.Y + radius);
                for (var y = y0; y <= y1; y++)
                {
                    for (var x = x0; x <= x1; x++)
                    {
                        if (grid.Passable(x, y) || !grid.Inside(x, y)) { continue; }
                        p = PushOut(p, radius, new CellRect(x, y, 1, 1));
                    }
                }
            }

            return p;
        }

        /// <summary>矩形から半径だけ離す（中心が矩形の中なら、最も近い辺の外へ）。</summary>
        public static Vec2i PushOut(Vec2i p, int radius, CellRect rect)
        {
            var q = rect.Closest(p);
            var d = p - q;
            var dist2 = d.LengthSquared;
            if (dist2 >= (long)radius * radius) { return p; }
            if (dist2 == 0)
            {
                // 中心が矩形の中か縁の上：最も浅い辺の外へ（同じ深さなら 左 → 右 → 下 → 上 の順）。
                var left = p.X - (rect.X * Space.Cell);
                var right = (rect.Right * Space.Cell) - p.X;
                var down = p.Y - (rect.Y * Space.Cell);
                var up = (rect.Top * Space.Cell) - p.Y;
                var min = Math.Min(Math.Min(left, right), Math.Min(down, up));
                if (min == left) { return new Vec2i((rect.X * Space.Cell) - radius, p.Y); }
                if (min == right) { return new Vec2i((rect.Right * Space.Cell) + radius, p.Y); }
                if (min == down) { return new Vec2i(p.X, (rect.Y * Space.Cell) - radius); }
                return new Vec2i(p.X, (rect.Top * Space.Cell) + radius);
            }

            var dist = (int)IntMath.Sqrt(dist2);
            return p + IntMath.Scale(d, radius - dist + 1);
        }

        /// <summary><paramref name="from"/> から <paramref name="to"/> へ最大 <paramref name="step"/> 進む（届けばちょうど止まる）。</summary>
        public static Vec2i Toward(Vec2i from, Vec2i to, int step)
        {
            var d = to - from;
            if (d.LengthSquared <= (long)step * step) { return to; }
            return from + IntMath.Scale(d, step);
        }

        /// <summary>ベクトルの長さを <paramref name="max"/> 以下に縮める。</summary>
        public static Vec2i Limit(Vec2i v, int max)
        {
            return v.LengthSquared <= (long)max * max ? v : IntMath.Scale(v, max);
        }
    }

    /// <summary>
    /// 近傍探索の一様グリッド（1 マスごとの連結リスト）。範囲外の点は端のマスへ寄せる（単調なので矩形の問い合わせで見逃さない、028）。
    /// 作り直しで割り当てない。
    /// </summary>
    public sealed class SpatialGrid
    {
        private readonly int _width;
        private readonly int _height;
        private readonly int[] _head;
        private int[] _next = Array.Empty<int>();

        public SpatialGrid(int width, int height)
        {
            _width = width;
            _height = height;
            _head = new int[width * height];
        }

        /// <summary>点の列の先頭 <paramref name="count"/> 個で作り直す（番号は列の添字）。</summary>
        public void Build(Vec2i[] positions, int count)
        {
            if (positions == null) { throw new ArgumentNullException(nameof(positions)); }
            if (_next.Length < count) { _next = new int[Math.Max(count, _next.Length * 2)]; }
            for (var i = 0; i < _head.Length; i++) { _head[i] = -1; }

            // 後ろから入れると、各マスのリストが番号の小さい順になる。
            for (var i = count - 1; i >= 0; i--)
            {
                var c = CellIndex(positions[i]);
                _next[i] = _head[c];
                _head[c] = i;
            }
        }

        private int CellIndex(Vec2i p) => (ClampY(Space.CellOf(p.Y)) * _width) + ClampX(Space.CellOf(p.X));

        private int ClampX(int x) => IntMath.Clamp(x, 0, _width - 1);

        private int ClampY(int y) => IntMath.Clamp(y, 0, _height - 1);

        /// <summary>点の周りの正方形（半辺 <paramref name="range"/>）に掛かるマスの範囲。各マスは <see cref="First"/> と <see cref="Next"/> で番号の小さい順にたどる。</summary>
        public void Range(Vec2i center, int range, out int x0, out int x1, out int y0, out int y1)
        {
            x0 = ClampX(Space.CellOf(center.X - range));
            x1 = ClampX(Space.CellOf(center.X + range));
            y0 = ClampY(Space.CellOf(center.Y - range));
            y1 = ClampY(Space.CellOf(center.Y + range));
        }

        public int First(int x, int y) => _head[(y * _width) + x];

        public int Next(int i) => _next[i];
    }
}
