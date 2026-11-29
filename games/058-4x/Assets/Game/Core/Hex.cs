using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>
    /// 六角形のマスの軸座標 (q, r)。とがった上の向きで、隣は 6 方向。距離は立方座標 (q, r, −q−r) の差の最大。
    /// 盤の並び（列 col・行 row、奇数行を右へ半マスずらす）との変換は <see cref="FromOffset"/>・<see cref="ToOffset"/>。
    /// </summary>
    public readonly struct Hex : IEquatable<Hex>
    {
        private static readonly int[] _dq = { 1, 1, 0, -1, -1, 0 };
        private static readonly int[] _dr = { 0, -1, -1, 0, 1, 1 };

        public Hex(int q, int r)
        {
            Q = q;
            R = r;
        }

        public int Q { get; }

        public int R { get; }

        /// <summary>立方座標の 3 つ目（q + r + s = 0）。</summary>
        public int S => -Q - R;

        /// <summary>方向 0〜5 の隣（0 が右、反時計回り）。</summary>
        public Hex Neighbor(int direction)
        {
            if (direction < 0 || direction >= 6) { throw new ArgumentOutOfRangeException(nameof(direction)); }
            return new Hex(Q + _dq[direction], R + _dr[direction]);
        }

        public static int Distance(Hex a, Hex b) => Math.Max(Math.Abs(a.Q - b.Q), Math.Max(Math.Abs(a.R - b.R), Math.Abs(a.S - b.S)));

        /// <summary>並び（奇数行を右へずらす）から軸座標へ。</summary>
        public static Hex FromOffset(int col, int row) => new(col - ((row - (row & 1)) / 2), row);

        /// <summary>軸座標から並び（列, 行）へ。</summary>
        public (int Col, int Row) ToOffset() => (Q + ((R - (R & 1)) / 2), R);

        public bool Equals(Hex other) => Q == other.Q && R == other.R;

        public override bool Equals(object? obj) => obj is Hex h && Equals(h);

        public override int GetHashCode() => (Q * 397) ^ R;

        public static bool operator ==(Hex a, Hex b) => a.Equals(b);

        public static bool operator !=(Hex a, Hex b) => !a.Equals(b);

        public override string ToString() => $"({Q},{R})";
    }

    /// <summary>
    /// 盤（幅 × 高さの六角形）。マスは番号 0〜Count−1（行 × 幅 + 列）で持つ。
    /// 盤は点対称：番号 i と Count−1−i が向かい合う（行の数が偶数なら軸座標でも点対称になる）。
    /// </summary>
    public sealed class Board
    {
        public Board(int width, int height)
        {
            if (width < 2 || height < 2) { throw new ArgumentOutOfRangeException(nameof(width)); }
            Width = width;
            Height = height;
            Count = width * height;
            _neighbors = new System.Collections.ObjectModel.ReadOnlyCollection<int>[Count];
            for (var i = 0; i < Count; i++)
            {
                var list = new System.Collections.Generic.List<int>(6);
                var h = HexOf(i);
                for (var d = 0; d < 6; d++)
                {
                    var n = IndexOf(h.Neighbor(d));
                    if (n >= 0) { list.Add(n); }
                }

                _neighbors[i] = Array.AsReadOnly(list.ToArray());
            }
        }

        private readonly System.Collections.ObjectModel.ReadOnlyCollection<int>[] _neighbors;

        public int Width { get; }

        public int Height { get; }

        public int Count { get; }

        public Hex HexOf(int index) => Hex.FromOffset(index % Width, index / Width);

        /// <summary>軸座標のマスの番号。盤の外は −1。</summary>
        public int IndexOf(Hex hex)
        {
            var (col, row) = hex.ToOffset();
            return col < 0 || col >= Width || row < 0 || row >= Height ? -1 : (row * Width) + col;
        }

        /// <summary>盤の中の隣（方向 0〜5 の順）。読み取り専用（盤の隣の関係は外から書き換えられない）。</summary>
        public IReadOnlyList<int> Neighbors(int index) => _neighbors[index];

        public int Distance(int a, int b) => Hex.Distance(HexOf(a), HexOf(b));

        /// <summary>点対称の向かいのマス。</summary>
        public int Mirror(int index) => Count - 1 - index;

        /// <summary>
        /// 文明から見たマスの順番（文明 0 はそのまま、文明 1 は向かいの番号）。同点を「番号の小さい方」で決める所はこの順で比べ、
        /// 点対称の地図で両方の文明が鏡写しに同じ決め方をする。
        /// </summary>
        public int Relative(int civ, int index) => civ == 0 ? index : Mirror(index);
    }
}
