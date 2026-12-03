using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core
{
    /// <summary>家具の正面の向き（画面の下が南、y は上向き）。回転 r は南から時計回りに 90° × r。</summary>
    public enum Facing
    {
        South,
        West,
        North,
        East,
    }

    /// <summary>
    /// マスの辺。横の辺 <c>H(X, Y)</c> はマス (X, Y−1) と (X, Y) の間（Y = 0..Height）、
    /// 縦の辺 <c>V(X, Y)</c> はマス (X−1, Y) と (X, Y) の間（X = 0..Width）。敷地の外の辺も値としては作れる。
    /// </summary>
    public readonly struct Edge : IEquatable<Edge>
    {
        public Edge(bool vertical, int x, int y)
        {
            IsVertical = vertical;
            X = x;
            Y = y;
        }

        public bool IsVertical { get; }

        public int X { get; }

        public int Y { get; }

        /// <summary>辺の左（縦）・下（横）のマス。敷地の外のこともある。</summary>
        public Vec2i SideA => IsVertical ? new Vec2i(X - 1, Y) : new Vec2i(X, Y - 1);

        /// <summary>辺の右（縦）・上（横）のマス。</summary>
        public Vec2i SideB => new(X, Y);

        /// <summary>敷地の外周の辺（片側だけが敷地の中）。</summary>
        public bool IsBoundary => Lot.Contains(this) && (!Lot.Contains(SideA) || !Lot.Contains(SideB));

        /// <summary>敷地の辺の番号（横の辺が先）。<see cref="Lot.Contains(Edge)"/> の辺だけ。</summary>
        public int Index => IsVertical ? Lot.HorizontalCount + (Y * (Lot.Width + 1)) + X : (Y * Lot.Width) + X;

        public static Edge Horizontal(int x, int y) => new(false, x, y);

        public static Edge Vertical(int x, int y) => new(true, x, y);

        public static Edge FromIndex(int index)
        {
            if (index < 0 || index >= Lot.EdgeCount) { throw new ArgumentOutOfRangeException(nameof(index)); }
            if (index < Lot.HorizontalCount) { return Horizontal(index % Lot.Width, index / Lot.Width); }
            var v = index - Lot.HorizontalCount;
            return Vertical(v % (Lot.Width + 1), v / (Lot.Width + 1));
        }

        public bool Equals(Edge other) => IsVertical == other.IsVertical && X == other.X && Y == other.Y;

        public override bool Equals(object? obj) => obj is Edge other && Equals(other);

        public override int GetHashCode() => unchecked((((X * 397) ^ Y) * 2) + (IsVertical ? 1 : 0));

        public override string ToString() => $"{(IsVertical ? "V" : "H")}({X}, {Y})";

        public static bool operator ==(Edge left, Edge right) => left.Equals(right);

        public static bool operator !=(Edge left, Edge right) => !left.Equals(right);
    }

    /// <summary>敷地（固定の大きさ。画面の配置がこの大きさ専用なので設定にしない、010）。</summary>
    public static class Lot
    {
        public const int Width = 16;
        public const int Height = 12;
        public const int CellCount = Width * Height;
        public const int HorizontalCount = Width * (Height + 1);
        public const int EdgeCount = HorizontalCount + ((Width + 1) * Height);

        public static IReadOnlyList<Facing> Directions { get; } = Array.AsReadOnly(new[] { Facing.South, Facing.West, Facing.North, Facing.East });

        public static bool Contains(Vec2i cell) => cell.X >= 0 && cell.Y >= 0 && cell.X < Width && cell.Y < Height;

        public static bool Contains(Edge e) => e.IsVertical
            ? e.X >= 0 && e.X <= Width && e.Y >= 0 && e.Y < Height
            : e.X >= 0 && e.X < Width && e.Y >= 0 && e.Y <= Height;

        /// <summary>壁の線の端点（マスの角）。0..Width × 0..Height。</summary>
        public static bool ContainsCorner(Vec2i corner) => corner.X >= 0 && corner.Y >= 0 && corner.X <= Width && corner.Y <= Height;

        public static int Cell(Vec2i cell) => (cell.Y * Width) + cell.X;

        public static Vec2i CellAt(int index) => new(index % Width, index / Width);

        public static Vec2i Step(Vec2i cell, Facing f) => f switch
        {
            Facing.South => new Vec2i(cell.X, cell.Y - 1),
            Facing.West => new Vec2i(cell.X - 1, cell.Y),
            Facing.North => new Vec2i(cell.X, cell.Y + 1),
            Facing.East => new Vec2i(cell.X + 1, cell.Y),
            _ => throw new ArgumentOutOfRangeException(nameof(f)),
        };

        /// <summary>マスの f の側の辺。</summary>
        public static Edge EdgeToward(Vec2i cell, Facing f) => f switch
        {
            Facing.South => Edge.Horizontal(cell.X, cell.Y),
            Facing.West => Edge.Vertical(cell.X, cell.Y),
            Facing.North => Edge.Horizontal(cell.X, cell.Y + 1),
            Facing.East => Edge.Vertical(cell.X + 1, cell.Y),
            _ => throw new ArgumentOutOfRangeException(nameof(f)),
        };

        public static Facing Opposite(Facing f) => (Facing)(((int)f + 2) % 4);

        /// <summary>
        /// 角 <paramref name="from"/> から <paramref name="to"/> までの直線の辺を並べる（横か縦の線だけ）。
        /// 角が敷地の外なら <see cref="Refusal.OutOfLot"/>、斜めなら <see cref="Refusal.NotStraight"/>、同じ角なら <see cref="Refusal.Nothing"/>。
        /// </summary>
        public static Refusal Line(Vec2i from, Vec2i to, List<Edge> into)
        {
            if (into == null) { throw new ArgumentNullException(nameof(into)); }
            into.Clear();
            if (!ContainsCorner(from) || !ContainsCorner(to)) { return Refusal.OutOfLot; }
            if (from == to) { return Refusal.Nothing; }
            if (from.Y == to.Y)
            {
                for (var x = Math.Min(from.X, to.X); x < Math.Max(from.X, to.X); x++) { into.Add(Edge.Horizontal(x, from.Y)); }
                return Refusal.None;
            }

            if (from.X == to.X)
            {
                for (var y = Math.Min(from.Y, to.Y); y < Math.Max(from.Y, to.Y); y++) { into.Add(Edge.Vertical(from.X, y)); }
                return Refusal.None;
            }

            return Refusal.NotStraight;
        }
    }
}
