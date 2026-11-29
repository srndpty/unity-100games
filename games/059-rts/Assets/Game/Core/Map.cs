using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IntGeometry;

namespace Game.Core
{
    /// <summary>座標の単位。1 マス ＝ <see cref="Cell"/> 単位の整数で、y は上向き。</summary>
    public static class Space
    {
        public const int Cell = 1024;

        public const int Half = Cell / 2;

        /// <summary>マスの中心の座標。</summary>
        public static Vec2i Center(int x, int y) => new((x * Cell) + Half, (y * Cell) + Half);

        /// <summary>座標を含むマス（負の座標も切り捨てる）。</summary>
        public static int CellOf(int units) => units >= 0 ? units / Cell : ((units + 1) / Cell) - 1;

        /// <summary>2 点の距離（切り捨て）。</summary>
        public static int Distance(Vec2i a, Vec2i b) => (int)IntMath.Sqrt(Vec2i.DistanceSquared(a, b));
    }

    /// <summary>マスの矩形（左下のマスと幅・高さ）。</summary>
    public readonly struct CellRect : IEquatable<CellRect>
    {
        public CellRect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public int X { get; }
        public int Y { get; }
        public int Width { get; }
        public int Height { get; }

        public int Right => X + Width;
        public int Top => Y + Height;

        public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Top;

        public bool Overlaps(CellRect o) => X < o.Right && o.X < Right && Y < o.Top && o.Y < Top;

        /// <summary>座標の中心。</summary>
        public Vec2i CenterUnits => new(((X * 2) + Width) * Space.Half, ((Y * 2) + Height) * Space.Half);

        /// <summary>点に最も近い矩形の中（縁を含む）の点。</summary>
        public Vec2i Closest(Vec2i p) => new(
            IntMath.Clamp(p.X, X * Space.Cell, Right * Space.Cell),
            IntMath.Clamp(p.Y, Y * Space.Cell, Top * Space.Cell));

        /// <summary>点から矩形までの距離の 2 乗（中なら 0）。</summary>
        public long DistanceSquared(Vec2i p) => Vec2i.DistanceSquared(p, Closest(p));

        /// <summary>マスから矩形のマスまでのチェビシェフ距離（中なら 0、隣なら 1）。</summary>
        public int Chebyshev(int x, int y)
        {
            var dx = x < X ? X - x : x >= Right ? x - Right + 1 : 0;
            var dy = y < Y ? Y - y : y >= Top ? y - Top + 1 : 0;
            return Math.Max(dx, dy);
        }

        public bool Equals(CellRect other) => X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;

        public override bool Equals(object? obj) => obj is CellRect o && Equals(o);

        public override int GetHashCode() => unchecked((((((X * 397) ^ Y) * 397) ^ Width) * 397) ^ Height);

        public static bool operator ==(CellRect a, CellRect b) => a.Equals(b);

        public static bool operator !=(CellRect a, CellRect b) => !a.Equals(b);

        public override string ToString() => $"[{X},{Y} {Width}x{Height}]";
    }

    /// <summary>
    /// 手作りの面。文字の行で書き、最初の行が一番上（y が最大）。
    /// '.' 草地、'#' 岩（通れない）、'o' 鉱石、't' 木材、'A' / 'B' 陣営 0 / 1 の本拠地（3 × 3）の左下のマス。
    /// </summary>
    public sealed class MapData
    {
        private readonly bool[] _rock;

        private MapData(int width, int height, bool[] rock, IReadOnlyList<(int X, int Y, ResourceKind Kind)> resources, (int X, int Y)[] bases)
        {
            Width = width;
            Height = height;
            _rock = rock;
            Resources = resources;
            _bases = bases;
        }

        private readonly (int X, int Y)[] _bases;

        public int Width { get; }

        public int Height { get; }

        public IReadOnlyList<(int X, int Y, ResourceKind Kind)> Resources { get; }

        public bool IsRock(int x, int y) => _rock[(y * Width) + x];

        /// <summary>陣営の本拠地の左下のマス（無ければ null）。</summary>
        public (int X, int Y)? BaseOf(int side) => _bases[side].X < 0 ? null : _bases[side];

        public const int BaseSize = 3;

        public static MapData Parse(IReadOnlyList<string> lines)
        {
            if (lines == null || lines.Count == 0) { throw new ArgumentException("行がない", nameof(lines)); }
            var height = lines.Count;
            var width = lines[0].Length;
            if (width < 4 || height < 4 || width > 64 || height > 64) { throw new ArgumentException($"大きさ {width} × {height} は 4〜64", nameof(lines)); }
            var rock = new bool[width * height];
            var resources = new List<(int, int, ResourceKind)>();
            var bases = new[] { (-1, -1), (-1, -1) };
            for (var row = 0; row < height; row++)
            {
                var line = lines[row];
                if (line.Length != width) { throw new ArgumentException($"{row + 1} 行目の幅 {line.Length} が {width} でない", nameof(lines)); }
                var y = height - 1 - row;
                for (var x = 0; x < width; x++)
                {
                    switch (line[x])
                    {
                        case '.': break;
                        case '#': rock[(y * width) + x] = true; break;
                        case 'o': resources.Add((x, y, ResourceKind.Ore)); break;
                        case 't': resources.Add((x, y, ResourceKind.Wood)); break;
                        case 'A':
                        case 'B':
                            var side = line[x] == 'A' ? 0 : 1;
                            if (bases[side].Item1 >= 0) { throw new ArgumentException($"本拠地 {line[x]} が 2 つある", nameof(lines)); }
                            bases[side] = (x, y);
                            break;
                        default: throw new ArgumentException($"{row + 1} 行目 {x + 1} 文字目の '{line[x]}' は使えない", nameof(lines));
                    }
                }
            }

            var map = new MapData(width, height, rock, new ReadOnlyCollection<(int, int, ResourceKind)>(resources), bases);
            for (var side = 0; side < 2; side++)
            {
                if (map.BaseOf(side) is not { } b) { continue; }
                var rect = new CellRect(b.X, b.Y, BaseSize, BaseSize);
                if (rect.Right > width || rect.Top > height) { throw new ArgumentException($"陣営 {side} の本拠地が地図の外に出る", nameof(lines)); }
                for (var y = rect.Y; y < rect.Top; y++)
                {
                    for (var x = rect.X; x < rect.Right; x++)
                    {
                        if (map.IsRock(x, y) || map.HasResource(x, y)) { throw new ArgumentException($"陣営 {side} の本拠地のマス ({x}, {y}) がふさがっている", nameof(lines)); }
                    }
                }
            }

            return map;
        }

        public bool HasResource(int x, int y)
        {
            foreach (var r in Resources)
            {
                if (r.X == x && r.Y == y) { return true; }
            }

            return false;
        }

        /// <summary>点対称（岩・資源・本拠地が 180 度回して陣営を入れ替えたものと一致する）か。</summary>
        public bool IsPointSymmetric()
        {
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    if (IsRock(x, y) != IsRock(Width - 1 - x, Height - 1 - y)) { return false; }
                }
            }

            foreach (var r in Resources)
            {
                var found = false;
                foreach (var o in Resources)
                {
                    if (o.X == Width - 1 - r.X && o.Y == Height - 1 - r.Y && o.Kind == r.Kind) { found = true; }
                }

                if (!found) { return false; }
            }

            if (BaseOf(0) is not { } a || BaseOf(1) is not { } b) { return false; }
            return b.X == Width - a.X - BaseSize && b.Y == Height - a.Y - BaseSize;
        }

        /// <summary>遊ぶ面（40 × 22、点対称。左上が陣営 0、右下が陣営 1）。</summary>
        public static MapData Default { get; } = Parse(new[]
        {
            "........tttttt...........#..............",
            "..o.....tttttt...........#..............",
            ".o........ttt............#..............",
            ".o.......................#..............",
            ".o......................................",
            ".o......................................",
            ".o...A.............##....#..............",
            ".o.................##...###.............",
            "..o................##....#..............",
            "...................#######..............",
            ".........##..................##.........",
            ".........##..................##.........",
            "..............#######...................",
            "..............#....##................o..",
            ".............###...##.................o.",
            "..............#....##.................o.",
            "......................................o.",
            "................................B.....o.",
            "..............#.......................o.",
            "..............#............ttt........o.",
            "..............#...........tttttt.....o..",
            "..............#...........tttttt........",
        });
    }
}
