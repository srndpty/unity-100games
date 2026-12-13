using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Game.Core
{
    /// <summary>データの誤り。行番号は 1 から数える。</summary>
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

    /// <summary>データの解析の結果。誤りがあれば値はない。</summary>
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
        private static readonly char[] _separators = { ' ', '\t' };

        public static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        public static bool IsBlankOrComment(string trimmed) =>
            trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal);

        public static string[] SplitWords(string text) =>
            text.Split(_separators, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>符号・先頭の 0・空白を許さない 10 進の整数（書き方を 1 通りに限る）。</summary>
        public static bool TryInt(string text, out int value)
        {
            value = 0;
            if (text.Length == 0 || text.Length > 9) { return false; }
            if (text.Length > 1 && text[0] == '0') { return false; }
            foreach (var c in text)
            {
                if (c < '0' || c > '9') { return false; }
                value = (value * 10) + (c - '0');
            }

            return true;
        }
    }
}
