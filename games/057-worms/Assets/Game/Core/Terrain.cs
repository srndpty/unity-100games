using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>ピクセルの矩形（両端を含む）。</summary>
    public readonly struct PixelRect : IEquatable<PixelRect>
    {
        public PixelRect(int minX, int minY, int maxX, int maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        public int MinX { get; }
        public int MinY { get; }
        public int MaxX { get; }
        public int MaxY { get; }

        public bool IsEmpty => MaxX < MinX || MaxY < MinY;

        public static PixelRect Empty => new(0, 0, -1, -1);

        public PixelRect Union(PixelRect other)
        {
            if (IsEmpty) { return other; }
            if (other.IsEmpty) { return this; }
            return new PixelRect(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));
        }

        public bool Contains(int x, int y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;

        public bool Equals(PixelRect other) => MinX == other.MinX && MinY == other.MinY && MaxX == other.MaxX && MaxY == other.MaxY;

        public override bool Equals(object? obj) => obj is PixelRect other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(MinX, MinY, MaxX, MaxY);

        public override string ToString() => $"({MinX},{MinY})-({MaxX},{MaxY})";

        public static bool operator ==(PixelRect left, PixelRect right) => left.Equals(right);

        public static bool operator !=(PixelRect left, PixelRect right) => !left.Equals(right);
    }

    /// <summary>
    /// 地形マスク：1 ピクセル 1 ビットの固体の地図（行ごとに <c>ulong</c> で詰める。行 0 が下、y は上向き）。
    /// 当たり判定（<see cref="IsSolid"/>・<see cref="CircleOverlaps"/>）と描画（変わった範囲 <see cref="ChangedSince"/>）は同じマスクから作る。
    /// 盤の外は固体ではない（左右・上は空、下は水の下）。書き換えは <see cref="World"/> だけが行う。
    /// </summary>
    public sealed class Terrain
    {
        public const int Width = 960;
        public const int Height = 540;
        public const int WordsPerRow = (Width + 63) / 64;

        private readonly ulong[] _bits;
        private readonly List<PixelRect> _changes;

        internal Terrain()
        {
            _bits = new ulong[WordsPerRow * Height];
            _changes = new List<PixelRect>();
        }

        private Terrain(Terrain source)
        {
            _bits = (ulong[])source._bits.Clone();
            _changes = new List<PixelRect>(source._changes);
        }

        /// <summary>書き換えの版（削った回数）。描画は前に写した版からの変わった範囲だけを書き直す。</summary>
        public int Revision => _changes.Count;

        public static bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public bool IsSolid(int x, int y)
        {
            if (!InBounds(x, y)) { return false; }
            return (_bits[(y * WordsPerRow) + (x >> 6)] & (1UL << (x & 63))) != 0;
        }

        /// <summary>版 <paramref name="revision"/> の後に変わったピクセルを全て含む矩形（無ければ空）。</summary>
        public PixelRect ChangedSince(int revision)
        {
            var rect = PixelRect.Empty;
            for (var i = Math.Max(0, revision); i < _changes.Count; i++) { rect = rect.Union(_changes[i]); }
            return rect;
        }

        /// <summary>中心 (cx, cy)・半径 r の円（dx² + dy² ≤ r²）に固体のピクセルがあるか。</summary>
        public bool CircleOverlaps(int cx, int cy, int r)
        {
            for (var dy = -r; dy <= r; dy++)
            {
                var y = cy + dy;
                if (y < 0 || y >= Height) { continue; }
                var half = (int)IntMath.Sqrt(((long)r * r) - ((long)dy * dy));
                if (AnyInRow(y, cx - half, cx + half)) { return true; }
            }

            return false;
        }

        /// <summary>行 y の x0〜x1（両端を含む）に固体があるか。</summary>
        public bool AnyInRow(int y, int x0, int x1)
        {
            if (y < 0 || y >= Height) { return false; }
            x0 = Math.Max(0, x0);
            x1 = Math.Min(Width - 1, x1);
            if (x1 < x0) { return false; }
            var row = y * WordsPerRow;
            for (var w = x0 >> 6; w <= x1 >> 6; w++)
            {
                var mask = WordMask(w, x0, x1);
                if ((_bits[row + w] & mask) != 0) { return true; }
            }

            return false;
        }

        /// <summary>固体のピクセルの数。</summary>
        public int CountSolid()
        {
            var n = 0;
            foreach (var word in _bits)
            {
                var v = word;
                while (v != 0)
                {
                    v &= v - 1;
                    n++;
                }
            }

            return n;
        }

        /// <summary>列 x の、上から見て最初の固体の y（無ければ −1）。</summary>
        public int SurfaceY(int x)
        {
            for (var y = Height - 1; y >= 0; y--)
            {
                if (IsSolid(x, y)) { return y; }
            }

            return -1;
        }

        internal void SetRow(int y, int x0, int x1, bool solid)
        {
            x0 = Math.Max(0, x0);
            x1 = Math.Min(Width - 1, x1);
            if (y < 0 || y >= Height || x1 < x0) { return; }
            var row = y * WordsPerRow;
            for (var w = x0 >> 6; w <= x1 >> 6; w++)
            {
                var mask = WordMask(w, x0, x1);
                if (solid) { _bits[row + w] |= mask; }
                else { _bits[row + w] &= ~mask; }
            }
        }

        /// <summary>
        /// 中心 (cx, cy)・半径 r の円（dx² + dy² ≤ r²）のピクセルを全て消す。消したピクセルの数を返す。
        /// 変わった範囲（円を囲む矩形を盤に切り詰めたもの）を版として記録する（消したピクセルが無くても版は進める）。
        /// </summary>
        internal int Carve(int cx, int cy, int r)
        {
            var removed = 0;
            for (var dy = -r; dy <= r; dy++)
            {
                var y = cy + dy;
                if (y < 0 || y >= Height) { continue; }
                var half = (int)IntMath.Sqrt(((long)r * r) - ((long)dy * dy));
                var x0 = Math.Max(0, cx - half);
                var x1 = Math.Min(Width - 1, cx + half);
                if (x1 < x0) { continue; }
                var row = y * WordsPerRow;
                for (var w = x0 >> 6; w <= x1 >> 6; w++)
                {
                    var mask = WordMask(w, x0, x1);
                    removed += PopCount(_bits[row + w] & mask);
                    _bits[row + w] &= ~mask;
                }
            }

            var rect = new PixelRect(Math.Max(0, cx - r), Math.Max(0, cy - r), Math.Min(Width - 1, cx + r), Math.Min(Height - 1, cy + r));
            _changes.Add(rect);
            return removed;
        }

        internal Terrain Clone() => new(this);

        internal void MixInto(ref TileMotion.StateHash h)
        {
            foreach (var word in _bits) { h.Mix(unchecked((long)word)); }
        }

        private static ulong WordMask(int word, int x0, int x1)
        {
            var lo = Math.Max(x0, word * 64) - (word * 64);
            var hi = Math.Min(x1, (word * 64) + 63) - (word * 64);
            var upper = hi == 63 ? ulong.MaxValue : (1UL << (hi + 1)) - 1;
            var lower = (1UL << lo) - 1;
            return upper & ~lower;
        }

        private static int PopCount(ulong v)
        {
            var n = 0;
            while (v != 0)
            {
                v &= v - 1;
                n++;
            }

            return n;
        }
    }

    /// <summary>
    /// 地形の生成：シードの系列からランダムウォークの高さを作って均し、下を埋める。洞穴を円で削る。
    /// 高さは <see cref="BattleRules.HillMin"/>〜<see cref="BattleRules.HillMax"/> に収め、水より上に必ず地面がある。
    /// </summary>
    public static class TerrainGen
    {
        internal static Terrain Generate(BattleRules rules, RandomSeries random)
        {
            var heights = new int[Terrain.Width];
            var h = (rules.HillMin + rules.HillMax) / 2;
            var slope = 0;
            for (var x = 0; x < Terrain.Width; x++)
            {
                slope = IntMath.Clamp(slope + random.Range(-1, 1), -3, 3);
                h = IntMath.Clamp(h + slope, rules.HillMin, rules.HillMax);
                if (h == rules.HillMin || h == rules.HillMax) { slope = -slope; }
                heights[x] = h;
            }

            // 均す（幅 31 の移動平均を 3 回）
            var tmp = new int[Terrain.Width];
            for (var pass = 0; pass < 3; pass++)
            {
                for (var x = 0; x < Terrain.Width; x++)
                {
                    long sum = 0;
                    var n = 0;
                    for (var k = -15; k <= 15; k++)
                    {
                        var xx = x + k;
                        if (xx < 0 || xx >= Terrain.Width) { continue; }
                        sum += heights[xx];
                        n++;
                    }

                    tmp[x] = (int)(sum / n);
                }

                Array.Copy(tmp, heights, heights.Length);
            }

            var terrain = new Terrain();
            for (var x = 0; x < Terrain.Width; x++)
            {
                for (var y = 0; y < heights[x]; y++) { terrain.SetRow(y, x, x, true); }
            }

            // 洞穴：地表から十分下、水より上に、半径 18〜34 の円
            for (var i = 0; i < rules.Caves; i++)
            {
                var cx = random.Range(80, Terrain.Width - 81);
                var top = heights[cx] - 50;
                var bottom = rules.WaterLevel + 50;
                if (top <= bottom) { continue; }
                var cy = random.Range(bottom, top);
                var r = random.Range(18, 34);
                for (var dy = -r; dy <= r; dy++)
                {
                    var half = (int)IntMath.Sqrt(((long)r * r) - ((long)dy * dy));
                    terrain.SetRow(cy + dy, cx - half, cx + half, false);
                }
            }

            return terrain;
        }
    }
}
