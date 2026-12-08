using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>マスの種類。スタートと 8 つのイベント。</summary>
    public enum SquareKind
    {
        Start,

        /// <summary>コイン +（<see cref="PartyConfig.BlueCoins"/>）。</summary>
        Blue,

        /// <summary>コイン −（<see cref="PartyConfig.RedCoins"/>、持っている分まで）。</summary>
        Red,

        /// <summary>コイン +乱数（<see cref="PartyConfig.LuckyMin"/>〜<see cref="PartyConfig.LuckyMax"/>）。</summary>
        Lucky,

        /// <summary>前へ <see cref="PartyConfig.ForwardSteps"/> マス。</summary>
        Forward,

        /// <summary>後ろへ <see cref="PartyConfig.BackSteps"/> マス。</summary>
        Back,

        /// <summary>乱数で選んだ他の 1 人と位置を入れ替える。</summary>
        Swap,

        /// <summary>他の全員に <see cref="PartyConfig.DonateCoins"/> 枚ずつ払う。</summary>
        Donate,

        /// <summary>次の自分の手番を休む。</summary>
        Rest,
    }

    /// <summary>
    /// 盤：マスの輪。番号 0 がスタートで、番号の増える向きに進む。描画の位置はマスの格子の整数座標。
    /// 作るときに構造（マスの数・スタートの位置）を検証する。8 種のイベントが揃っているかは製品の盤の条件なので <see cref="MissingEvents"/> で別に確かめる。
    /// </summary>
    public sealed class BoardLayout
    {
        public const int MinSquares = 8;

        public const int MaxSquares = 40;

        private readonly SquareKind[] _kinds;

        private readonly Vec2i[] _cells;

        public BoardLayout(SquareKind[] kinds, Vec2i[] cells)
        {
            if (kinds == null) { throw new ArgumentNullException(nameof(kinds)); }
            if (cells == null) { throw new ArgumentNullException(nameof(cells)); }
            if (kinds.Length < MinSquares || kinds.Length > MaxSquares)
            {
                throw new ArgumentException($"マスの数は {MinSquares}〜{MaxSquares}（{kinds.Length}）。");
            }

            if (cells.Length != kinds.Length) { throw new ArgumentException("マスの種類と位置の数が違います。"); }
            if (kinds[0] != SquareKind.Start) { throw new ArgumentException("番号 0 のマスはスタートでなければなりません。"); }
            for (var i = 0; i < kinds.Length; i++)
            {
                if (!Enum.IsDefined(typeof(SquareKind), kinds[i])) { throw new ArgumentException($"マス {i} の種類が不正です（{(int)kinds[i]}）。"); }
                if (i > 0 && kinds[i] == SquareKind.Start) { throw new ArgumentException($"スタートは 1 つだけです（マス {i}）。"); }
                for (var j = 0; j < i; j++)
                {
                    if (cells[j] == cells[i]) { throw new ArgumentException($"マス {j} と {i} の位置が同じです。"); }
                }
            }

            _kinds = (SquareKind[])kinds.Clone();
            _cells = (Vec2i[])cells.Clone();
        }

        public int Count => _kinds.Length;

        public SquareKind KindAt(int square) => _kinds[square];

        public Vec2i CellAt(int square) => _cells[square];

        /// <summary>前へ steps マス進んだ番号。</summary>
        public int Ahead(int square, int steps) => (square + steps) % Count;

        /// <summary>後ろへ steps マス戻った番号。</summary>
        public int Behind(int square, int steps) => ((square - steps) % Count + Count) % Count;

        /// <summary>盤に 1 つもない種類のイベント（スタートを除く）。製品の盤では空でなければならない。</summary>
        public IReadOnlyList<SquareKind> MissingEvents()
        {
            var missing = new List<SquareKind>();
            foreach (SquareKind kind in Enum.GetValues(typeof(SquareKind)))
            {
                if (kind != SquareKind.Start && Array.IndexOf(_kinds, kind) < 0) { missing.Add(kind); }
            }

            return missing.AsReadOnly();
        }

        internal void MixInto(ref StateHash hash)
        {
            hash.Mix(Count);
            for (var i = 0; i < Count; i++)
            {
                hash.Mix((int)_kinds[i]);
                hash.Mix(_cells[i].X);
                hash.Mix(_cells[i].Y);
            }
        }
    }

    /// <summary>製品の盤：横 7 × 縦 5 の格子の外周を回る 20 マス。左下のスタートから右へ、反時計回り。</summary>
    public static class StandardBoard
    {
        public const int Width = 7;

        public const int Height = 5;

        private static readonly SquareKind[] _kinds =
        {
            SquareKind.Start, SquareKind.Blue, SquareKind.Red, SquareKind.Lucky, SquareKind.Blue,
            SquareKind.Forward, SquareKind.Rest, SquareKind.Blue, SquareKind.Swap, SquareKind.Red,
            SquareKind.Back, SquareKind.Blue, SquareKind.Donate, SquareKind.Lucky, SquareKind.Forward,
            SquareKind.Red, SquareKind.Rest, SquareKind.Blue, SquareKind.Swap, SquareKind.Back,
        };

        public static BoardLayout Create() => new(_kinds, RingCells(Width, Height));

        /// <summary>横 width × 縦 height の外周のマス。左下 (0,0) から右へ、反時計回り。</summary>
        public static Vec2i[] RingCells(int width, int height)
        {
            var cells = new List<Vec2i>();
            for (var x = 0; x < width; x++) { cells.Add(new Vec2i(x, 0)); }
            for (var y = 1; y < height; y++) { cells.Add(new Vec2i(width - 1, y)); }
            for (var x = width - 2; x >= 0; x--) { cells.Add(new Vec2i(x, height - 1)); }
            for (var y = height - 2; y >= 1; y--) { cells.Add(new Vec2i(0, y)); }
            return cells.ToArray();
        }
    }
}
