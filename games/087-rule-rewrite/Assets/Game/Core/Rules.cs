using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    public enum Orientation
    {
        Across,
        Down,
    }

    /// <summary>成り立っている 1 つの文：<c>名詞 IS 名詞</c> か <c>名詞 IS 性質</c>。</summary>
    public readonly struct Rule : IEquatable<Rule>, IComparable<Rule>
    {
        public Rule(int subject, Word complement, Orientation orientation, int subjectPiece, int isPiece, int complementPiece)
        {
            Subject = subject;
            Complement = complement;
            Orientation = orientation;
            SubjectPiece = subjectPiece;
            IsPiece = isPiece;
            ComplementPiece = complementPiece;
        }

        /// <summary>主語の名詞の番号。</summary>
        public int Subject { get; }

        /// <summary>IS の後の語（名詞か性質）。</summary>
        public Word Complement { get; }

        public Orientation Orientation { get; }
        public int SubjectPiece { get; }
        public int IsPiece { get; }
        public int ComplementPiece { get; }

        public bool Equals(Rule other) => CompareTo(other) == 0;

        public override bool Equals(object? obj) => obj is Rule other && Equals(other);

        public override int GetHashCode() => (((Subject * 397) ^ Complement.GetHashCode()) * 397) ^ SubjectPiece;

        /// <summary>意味（主語・語）→ 置き場（向き・駒の番号）の順。読み順に依らない並びになる。</summary>
        public int CompareTo(Rule other)
        {
            int c = Subject.CompareTo(other.Subject);
            if (c != 0) { return c; }
            c = Complement.Kind.CompareTo(other.Complement.Kind);
            if (c != 0) { return c; }
            c = Complement.Index.CompareTo(other.Complement.Index);
            if (c != 0) { return c; }
            c = Orientation.CompareTo(other.Orientation);
            if (c != 0) { return c; }
            c = SubjectPiece.CompareTo(other.SubjectPiece);
            if (c != 0) { return c; }
            c = IsPiece.CompareTo(other.IsPiece);
            return c != 0 ? c : ComplementPiece.CompareTo(other.ComplementPiece);
        }

        public static bool operator ==(Rule left, Rule right) => left.Equals(right);

        public static bool operator !=(Rule left, Rule right) => !left.Equals(right);

        public static bool operator <(Rule left, Rule right) => left.CompareTo(right) < 0;

        public static bool operator >(Rule left, Rule right) => left.CompareTo(right) > 0;

        public static bool operator <=(Rule left, Rule right) => left.CompareTo(right) <= 0;

        public static bool operator >=(Rule left, Rule right) => left.CompareTo(right) >= 0;
    }

    /// <summary>盤から読んだ文の集合。並びは <see cref="Rule.CompareTo"/> の順で、同じ盤なら必ず同じになる。</summary>
    public sealed class RuleSet : IEquatable<RuleSet>
    {
        private readonly Rule[] _rules;
        private readonly HashSet<int> _activeText;

        internal RuleSet(List<Rule> rules)
        {
            rules.Sort();
            _rules = rules.ToArray();
            Rules = Array.AsReadOnly(_rules);
            _activeText = new HashSet<int>();
            foreach (var r in _rules)
            {
                _activeText.Add(r.SubjectPiece);
                _activeText.Add(r.IsPiece);
                _activeText.Add(r.ComplementPiece);
            }
        }

        public static RuleSet Empty { get; } = new(new List<Rule>());

        public ReadOnlyCollection<Rule> Rules { get; }

        public int Count => _rules.Length;

        /// <summary>その文字ブロックが成り立っている文の一部か。</summary>
        public bool IsActive(int pieceId) => _activeText.Contains(pieceId);

        public bool Has(int subject, Word complement)
        {
            foreach (var r in _rules)
            {
                if (r.Subject == subject && r.Complement == complement) { return true; }
            }

            return false;
        }

        public bool Equals(RuleSet? other)
        {
            if (other is null || other._rules.Length != _rules.Length) { return false; }
            for (int i = 0; i < _rules.Length; i++)
            {
                if (_rules[i] != other._rules[i]) { return false; }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is RuleSet other && Equals(other);

        public override int GetHashCode()
        {
            int h = _rules.Length;
            foreach (var r in _rules)
            {
                h = (h * 31) ^ r.GetHashCode();
            }

            return h;
        }
    }

    /// <summary>
    /// 規則のパーサ。盤の文字ブロックの並びだけを読み、実行順序・性質・物を知らない。
    /// 横（左 → 右）と縦（上 → 下）に並んだ 3 マスの「名詞 IS 名詞／性質」を全て文とする（重なってもよい）。
    /// </summary>
    public static class RuleParser
    {
        public static RuleSet Parse(Board board)
        {
            if (board == null) { throw new ArgumentNullException(nameof(board)); }

            var cells = new List<Piece>?[board.Width * board.Height];
            foreach (var p in board.Pieces)
            {
                if (!p.Glyph.IsText) { continue; }
                int k = (p.Y * board.Width) + p.X;
                (cells[k] ??= new List<Piece>()).Add(p);
            }

            var rules = new List<Rule>();
            foreach (var p in board.Pieces)
            {
                if (!p.Glyph.IsText || p.Glyph.Word.Kind != WordKind.Noun) { continue; }
                Read(board, cells, p, 1, 0, Orientation.Across, rules);
                Read(board, cells, p, 0, 1, Orientation.Down, rules);
            }

            return new RuleSet(rules);
        }

        private static void Read(Board board, List<Piece>?[] cells, Piece subject, int dx, int dy, Orientation orientation, List<Rule> rules)
        {
            var middle = At(board, cells, subject.X + dx, subject.Y + dy);
            var last = At(board, cells, subject.X + (2 * dx), subject.Y + (2 * dy));
            if (middle == null || last == null) { return; }

            foreach (var isPiece in middle)
            {
                if (isPiece.Glyph.Word.Kind != WordKind.Is) { continue; }
                foreach (var complement in last)
                {
                    if (complement.Glyph.Word.Kind == WordKind.Is) { continue; }
                    rules.Add(new Rule(subject.Glyph.Word.Index, complement.Glyph.Word, orientation, subject.Id, isPiece.Id, complement.Id));
                }
            }
        }

        private static List<Piece>? At(Board board, List<Piece>?[] cells, int x, int y) =>
            board.Contains(x, y) ? cells[(y * board.Width) + x] : null;
    }

    /// <summary>名詞ごとの特性と変身先。規則の集合だけから決まる。</summary>
    public sealed class Resolution : IEquatable<Resolution>
    {
        private readonly Trait[] _traits;
        private readonly int[] _transform;

        internal Resolution(Trait[] traits, int[] transform)
        {
            _traits = traits;
            _transform = transform;
        }

        public int NounCount => _traits.Length;

        public Trait TraitsOfNoun(int noun) => _traits[noun];

        /// <summary>変身先の名詞。変身しないなら -1。</summary>
        public int TransformOf(int noun) => _transform[noun];

        /// <summary>
        /// 駒の特性。文字ブロックは規則に依らず常に Push だけを持つ（壊れず、通れなくもならない）。
        /// </summary>
        public Trait TraitsOf(Glyph glyph) => glyph.IsText ? Trait.Push : _traits[glyph.Noun];

        public bool Equals(Resolution? other)
        {
            if (other is null || other._traits.Length != _traits.Length) { return false; }
            for (int i = 0; i < _traits.Length; i++)
            {
                if (_traits[i] != other._traits[i] || _transform[i] != other._transform[i]) { return false; }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is Resolution other && Equals(other);

        public override int GetHashCode()
        {
            int h = 17;
            for (int i = 0; i < _traits.Length; i++)
            {
                h = (h * 31) ^ (int)_traits[i] ^ (_transform[i] << 12);
            }

            return h;
        }
    }

    /// <summary>
    /// 規則の集合から名詞ごとの性質を求め直す。盤も実行順序も知らない。相反する規則の優先度はここで固定する：
    /// <list type="bullet">
    /// <item><c>X IS X</c> があれば X は変身しない。</item>
    /// <item><c>X IS Y</c> と <c>X IS Z</c> が両方あれば、語データで先の名詞にだけ変身する（盤の上の並びに依らない）。</item>
    /// <item>性質は全て足し合わせる（<c>Stop</c> と <c>Push</c> の両方なら押せる、は移動の段で決める）。</item>
    /// </list>
    /// </summary>
    public static class PropertyResolver
    {
        public static Resolution Resolve(RuleSet rules, WordBook words)
        {
            if (rules == null) { throw new ArgumentNullException(nameof(rules)); }
            if (words == null) { throw new ArgumentNullException(nameof(words)); }

            int n = words.NounCount;
            var traits = new Trait[n];
            var transform = new int[n];
            var locked = new bool[n];
            for (int i = 0; i < n; i++) { transform[i] = -1; }

            foreach (var r in rules.Rules)
            {
                if (r.Complement.Kind == WordKind.Property)
                {
                    traits[r.Subject] |= words.TraitsOf(r.Complement.Index);
                }
                else if (r.Complement.Index == r.Subject)
                {
                    locked[r.Subject] = true;
                }
                else if (transform[r.Subject] < 0 || r.Complement.Index < transform[r.Subject])
                {
                    transform[r.Subject] = r.Complement.Index;
                }
            }

            for (int i = 0; i < n; i++)
            {
                if (locked[i]) { transform[i] = -1; }
            }

            return new Resolution(traits, transform);
        }
    }
}
