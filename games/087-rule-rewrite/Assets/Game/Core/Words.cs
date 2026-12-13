using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Game.Core
{
    /// <summary>コードが知っている基本の特性。性質の語はこの組をデータで指す。</summary>
    [Flags]
    public enum Trait
    {
        None = 0,
        /// <summary>方向キーで動く。</summary>
        Controlled = 1 << 0,
        /// <summary>Controlled の物と同じマスにあれば勝ち。</summary>
        Win = 1 << 1,
        /// <summary>通れない（Push があれば押せる方が優先）。</summary>
        Stop = 1 << 2,
        /// <summary>押せる。</summary>
        Push = 1 << 3,
        /// <summary>同じマスの Controlled の物を壊す。</summary>
        Defeat = 1 << 4,
        /// <summary>同じマスに別の物があれば、そのマスの物を全て沈める。</summary>
        Sink = 1 << 5,
        /// <summary>同じマスの Melt の物を溶かす。</summary>
        Hot = 1 << 6,
        /// <summary>Hot の物と同じマスにあれば溶ける。</summary>
        Melt = 1 << 7,
    }

    public enum WordKind
    {
        Noun,
        Is,
        Property,
    }

    /// <summary>文字ブロックに書かれた語。名詞と性質は語データの番号で指す。</summary>
    public readonly struct Word : IEquatable<Word>
    {
        private Word(WordKind kind, int index)
        {
            Kind = kind;
            Index = index;
        }

        public WordKind Kind { get; }

        /// <summary>名詞・性質の番号（語データの順）。IS では 0。</summary>
        public int Index { get; }

        public static Word Is => new(WordKind.Is, 0);

        public static Word Noun(int index) => new(WordKind.Noun, index);

        public static Word Property(int index) => new(WordKind.Property, index);

        public bool Equals(Word other) => Kind == other.Kind && Index == other.Index;

        public override bool Equals(object? obj) => obj is Word other && Equals(other);

        public override int GetHashCode() => ((int)Kind * 397) ^ Index;

        public static bool operator ==(Word left, Word right) => left.Equals(right);

        public static bool operator !=(Word left, Word right) => !left.Equals(right);

        public override string ToString() => Kind == WordKind.Is ? "IS" : $"{Kind}#{Index.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>データの誤り。行番号は 1 から。</summary>
    public readonly struct DataError
    {
        public DataError(int line, string message)
        {
            Line = line;
            Message = message;
        }

        public int Line { get; }
        public string Message { get; }

        public override string ToString() => $"{Line.ToString(CultureInfo.InvariantCulture)} 行目: {Message}";
    }

    /// <summary>性質の語。基本の特性の組を指す。</summary>
    public sealed class PropertyWord
    {
        public PropertyWord(string name, Trait traits)
        {
            Name = name;
            Traits = traits;
        }

        public string Name { get; }
        public Trait Traits { get; }
    }

    /// <summary>
    /// 語データ（Data/Words.txt）。名詞と性質の語の一覧。接続語 IS だけはコードが持つ。
    /// 名詞の順は「X IS Y と X IS Z が同時に成り立つときの変身先の優先度」にも使う（先が優先）。
    /// </summary>
    public sealed class WordBook
    {
        public const string IsName = "IS";
        public const int MaxNameLength = 8;
        public const int MaxNouns = 12;
        public const int MaxProperties = 16;

        private readonly string[] _nouns;
        private readonly PropertyWord[] _properties;
        private readonly Dictionary<string, Word> _byName;

        private WordBook(string[] nouns, PropertyWord[] properties)
        {
            _nouns = nouns;
            _properties = properties;
            _byName = new Dictionary<string, Word>(StringComparer.Ordinal) { [IsName] = Word.Is };
            for (int i = 0; i < nouns.Length; i++)
            {
                _byName[nouns[i]] = Word.Noun(i);
            }

            for (int i = 0; i < properties.Length; i++)
            {
                _byName[properties[i].Name] = Word.Property(i);
            }

            Nouns = Array.AsReadOnly(nouns);
            Properties = Array.AsReadOnly(properties);
        }

        public ReadOnlyCollection<string> Nouns { get; }
        public ReadOnlyCollection<PropertyWord> Properties { get; }

        public int NounCount => _nouns.Length;
        public int PropertyCount => _properties.Length;

        public string NounName(int index) => _nouns[index];

        public Trait TraitsOf(int property) => _properties[property].Traits;

        public bool TryFind(string name, out Word word) => _byName.TryGetValue(name, out word);

        public string NameOf(Word word) => word.Kind switch
        {
            WordKind.Is => IsName,
            WordKind.Noun => _nouns[word.Index],
            _ => _properties[word.Index].Name,
        };

        public bool IsValid(Word word) => word.Kind switch
        {
            WordKind.Is => word.Index == 0,
            WordKind.Noun => word.Index >= 0 && word.Index < _nouns.Length,
            WordKind.Property => word.Index >= 0 && word.Index < _properties.Length,
            _ => false,
        };

        /// <summary>
        /// 語データを読む。1 行に 1 語：<c>noun 名前</c> または <c>prop 名前 = 特性 + 特性</c>。
        /// <c>//</c> で始まる行と空行は読み飛ばす。誤りは全て集めて行番号付きで返す。
        /// </summary>
        public static ParseResult<WordBook> Parse(string text)
        {
            if (text == null) { throw new ArgumentNullException(nameof(text)); }

            var errors = new List<DataError>();
            var nouns = new List<string>();
            var properties = new List<PropertyWord>();
            var seen = new HashSet<string>(StringComparer.Ordinal) { IsName };
            var lines = DataText.Lines(text);
            for (int i = 0; i < lines.Length; i++)
            {
                int lineNo = i + 1;
                string line = lines[i].Trim();
                if (DataText.IsBlankOrComment(line)) { continue; }

                string[] head = DataText.SplitWords(line);
                if (head[0] == "noun")
                {
                    if (head.Length != 2)
                    {
                        errors.Add(new DataError(lineNo, "名詞は「noun 名前」の形で書きます。"));
                        continue;
                    }

                    if (CheckName(head[1], seen, lineNo, errors))
                    {
                        nouns.Add(head[1]);
                    }
                }
                else if (head[0] == "prop")
                {
                    int eq = line.IndexOf('=', StringComparison.Ordinal);
                    string[] left = eq < 0 ? head : DataText.SplitWords(line.Substring(0, eq));
                    if (eq < 0 || left.Length != 2)
                    {
                        errors.Add(new DataError(lineNo, "性質は「prop 名前 = 特性 + 特性」の形で書きます。"));
                        continue;
                    }

                    var traits = ParseTraits(line.Substring(eq + 1), lineNo, errors);
                    if (traits == Trait.None) { continue; }

                    if (CheckName(left[1], seen, lineNo, errors))
                    {
                        properties.Add(new PropertyWord(left[1], traits));
                    }
                }
                else
                {
                    errors.Add(new DataError(lineNo, $"未知の行です: {head[0]}"));
                }
            }

            if (nouns.Count == 0) { errors.Add(new DataError(lines.Length, "名詞が 1 つもありません。")); }
            if (properties.Count == 0) { errors.Add(new DataError(lines.Length, "性質の語が 1 つもありません。")); }
            if (nouns.Count > MaxNouns) { errors.Add(new DataError(lines.Length, $"名詞は {MaxNouns} 個までです（{nouns.Count} 個）。")); }
            if (properties.Count > MaxProperties) { errors.Add(new DataError(lines.Length, $"性質の語は {MaxProperties} 個までです（{properties.Count} 個）。")); }

            return errors.Count > 0
                ? ParseResult<WordBook>.Failure(errors)
                : ParseResult<WordBook>.Success(new WordBook(nouns.ToArray(), properties.ToArray()));
        }

        private static bool CheckName(string name, HashSet<string> seen, int lineNo, List<DataError> errors)
        {
            if (name.Length == 0 || name.Length > MaxNameLength)
            {
                errors.Add(new DataError(lineNo, $"語の長さは 1〜{MaxNameLength} 文字です: {name}"));
                return false;
            }

            foreach (char c in name)
            {
                if (c < 'A' || c > 'Z')
                {
                    errors.Add(new DataError(lineNo, $"語は英大文字だけで書きます: {name}"));
                    return false;
                }
            }

            if (!seen.Add(name))
            {
                errors.Add(new DataError(lineNo, name == IsName ? "IS は予約語です。" : $"語が重複しています: {name}"));
                return false;
            }

            return true;
        }

        private static Trait ParseTraits(string text, int lineNo, List<DataError> errors)
        {
            var traits = Trait.None;
            foreach (string raw in text.Split('+'))
            {
                string name = raw.Trim();
                if (!TryParseTrait(name, out var trait))
                {
                    errors.Add(new DataError(lineNo, $"未知の特性です: {name}"));
                    return Trait.None;
                }

                if ((traits & trait) != 0)
                {
                    errors.Add(new DataError(lineNo, $"特性が重複しています: {name}"));
                    return Trait.None;
                }

                traits |= trait;
            }

            return traits;
        }

        private static bool TryParseTrait(string name, out Trait trait)
        {
            foreach (Trait t in AllTraits)
            {
                if (string.Equals(t.ToString(), name, StringComparison.Ordinal))
                {
                    trait = t;
                    return true;
                }
            }

            trait = Trait.None;
            return false;
        }

        /// <summary>基本の特性の一覧（None を除く）。</summary>
        public static readonly ReadOnlyCollection<Trait> AllTraits = Array.AsReadOnly(new[]
        {
            Trait.Controlled, Trait.Win, Trait.Stop, Trait.Push, Trait.Defeat, Trait.Sink, Trait.Hot, Trait.Melt,
        });
    }

    /// <summary>データの読み込みの結果。成功なら値、失敗なら誤りの一覧。</summary>
    public sealed class ParseResult<T>
        where T : class
    {
        private ParseResult(T? value, DataError[] errors)
        {
            Value = value;
            Errors = Array.AsReadOnly(errors);
        }

        public T? Value { get; }
        public ReadOnlyCollection<DataError> Errors { get; }
        public bool Ok => Value != null;

        internal static ParseResult<T> Success(T value) => new(value, Array.Empty<DataError>());

        internal static ParseResult<T> Failure(List<DataError> errors) => new(null, errors.ToArray());

        /// <summary>成功していれば値を返し、失敗なら誤りを並べた例外にする（製品のデータ用）。</summary>
        public T Require()
        {
            if (Value != null) { return Value; }
            throw new FormatException(string.Join("\n", Errors));
        }
    }

    internal static class DataText
    {
        public static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        public static bool IsBlankOrComment(string trimmed) =>
            trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal);

        private static readonly char[] _separators = { ' ', '\t' };

        public static string[] SplitWords(string text) =>
            text.Split(_separators, StringSplitOptions.RemoveEmptyEntries);
    }
}
