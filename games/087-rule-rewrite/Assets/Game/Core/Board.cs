using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    public enum Direction
    {
        Up,
        Down,
        Left,
        Right,
    }

    public static class Directions
    {
        /// <summary>横の移動量。x は右が正。</summary>
        public static int Dx(Direction d) => d == Direction.Left ? -1 : d == Direction.Right ? 1 : 0;

        /// <summary>縦の移動量。y は下が正（地図の行の順）。</summary>
        public static int Dy(Direction d) => d == Direction.Up ? -1 : d == Direction.Down ? 1 : 0;
    }

    /// <summary>盤の駒の見た目と種類：名詞の物（Thing）か、語の書かれた文字ブロック（Text）。</summary>
    public readonly struct Glyph : IEquatable<Glyph>
    {
        private Glyph(bool isText, int noun, Word word)
        {
            IsText = isText;
            Noun = noun;
            Word = word;
        }

        public bool IsText { get; }

        /// <summary>物の名詞の番号。文字では -1。</summary>
        public int Noun { get; }

        /// <summary>文字の語。物では既定値。</summary>
        public Word Word { get; }

        public static Glyph Thing(int noun) => new(false, noun, default);

        public static Glyph Text(Word word) => new(true, -1, word);

        /// <summary>状態の比較・ハッシュ用の番号。物は 0〜、文字は 1000〜。</summary>
        public int Code => IsText ? 1000 + ((int)Word.Kind * 100) + Word.Index : Noun;

        public bool Equals(Glyph other) => Code == other.Code;

        public override bool Equals(object? obj) => obj is Glyph other && Equals(other);

        public override int GetHashCode() => Code;

        public static bool operator ==(Glyph left, Glyph right) => left.Equals(right);

        public static bool operator !=(Glyph left, Glyph right) => !left.Equals(right);
    }

    /// <summary>盤の駒。番号は問題の中で一意で、変身しても変わらない（描画が同じ物を追える）。</summary>
    public readonly struct Piece : IEquatable<Piece>
    {
        public Piece(int id, Glyph glyph, int x, int y)
        {
            Id = id;
            Glyph = glyph;
            X = x;
            Y = y;
        }

        public int Id { get; }
        public Glyph Glyph { get; }
        public int X { get; }
        public int Y { get; }

        public Piece At(int x, int y) => new(Id, Glyph, x, y);

        public Piece As(Glyph glyph) => new(Id, glyph, X, Y);

        public bool Equals(Piece other) => Id == other.Id && Glyph == other.Glyph && X == other.X && Y == other.Y;

        public override bool Equals(object? obj) => obj is Piece other && Equals(other);

        public override int GetHashCode() => (((((Id * 397) ^ Glyph.Code) * 397) ^ X) * 397) ^ Y;

        public static bool operator ==(Piece left, Piece right) => left.Equals(right);

        public static bool operator !=(Piece left, Piece right) => !left.Equals(right);
    }

    /// <summary>
    /// 盤：大きさと駒の一覧（番号の順）。駒の一覧は変更できない値で、手を打つと新しい盤を作る。
    /// 盤の端は通れない（壁の物とは別）。
    /// </summary>
    public sealed class Board : IEquatable<Board>
    {
        private readonly Piece[] _pieces;

        public Board(int width, int height, IEnumerable<Piece> pieces)
        {
            if (width <= 0 || height <= 0) { throw new ArgumentOutOfRangeException(nameof(width), "盤の大きさは正です。"); }
            if (pieces == null) { throw new ArgumentNullException(nameof(pieces)); }

            Width = width;
            Height = height;
            var list = new List<Piece>(pieces);
            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (!Contains(p.X, p.Y)) { throw new ArgumentException($"駒 {p.Id} が盤の外にあります。", nameof(pieces)); }
                if (i > 0 && list[i - 1].Id == p.Id) { throw new ArgumentException($"駒の番号 {p.Id} が重複しています。", nameof(pieces)); }
            }

            _pieces = list.ToArray();
            Pieces = Array.AsReadOnly(_pieces);
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary>駒の一覧（番号の順）。</summary>
        public ReadOnlyCollection<Piece> Pieces { get; }

        public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public bool TryGet(int id, out Piece piece)
        {
            int lo = 0;
            int hi = _pieces.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                int cmp = _pieces[mid].Id.CompareTo(id);
                if (cmp == 0)
                {
                    piece = _pieces[mid];
                    return true;
                }

                if (cmp < 0) { lo = mid + 1; } else { hi = mid - 1; }
            }

            piece = default;
            return false;
        }

        public bool Equals(Board? other)
        {
            if (other is null) { return false; }
            if (Width != other.Width || Height != other.Height || _pieces.Length != other._pieces.Length) { return false; }
            for (int i = 0; i < _pieces.Length; i++)
            {
                if (_pieces[i] != other._pieces[i]) { return false; }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is Board other && Equals(other);

        public override int GetHashCode() => (int)Hash();

        /// <summary>盤の全ての駒（番号・種類・位置）のハッシュ。</summary>
        public uint Hash()
        {
            var h = StateHash.Start();
            h.Mix(Width);
            h.Mix(Height);
            h.Mix(_pieces.Length);
            foreach (var p in _pieces)
            {
                h.Mix(p.Id);
                h.Mix(p.Glyph.Code);
                h.Mix(p.X);
                h.Mix(p.Y);
            }

            return h.Value;
        }

        /// <summary>
        /// 番号を無視した形（マスごとの種類の多重集合）のキー。探索で同じ局面をまとめるのに使う。
        /// </summary>
        public string ShapeKey()
        {
            var codes = new int[_pieces.Length];
            for (int i = 0; i < _pieces.Length; i++)
            {
                var p = _pieces[i];
                codes[i] = ((((p.Y * Width) + p.X) & 0xFFFF) << 16) | (p.Glyph.Code & 0xFFFF);
            }

            Array.Sort(codes);
            var chars = new char[codes.Length * 2];
            for (int i = 0; i < codes.Length; i++)
            {
                chars[i * 2] = (char)((codes[i] >> 16) & 0xFFFF);
                chars[(i * 2) + 1] = (char)(codes[i] & 0xFFFF);
            }

            return new string(chars);
        }
    }
}
