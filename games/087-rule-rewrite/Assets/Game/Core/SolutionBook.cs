using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Game.Core
{
    /// <summary>
    /// 解答手順（Data/Solutions.txt）。1 行に 1 問：<c>問題の番号（1 から） 手の列（U・D・L・R）</c>。
    /// ゲーム本体は使わず、テスト・ビルド前の検証・撮影の操縦役が再生する。
    /// </summary>
    public sealed class SolutionBook
    {
        public const int MaxMoves = 2000;

        private SolutionBook(string[] moves)
        {
            Moves = Array.AsReadOnly(moves);
        }

        /// <summary>問題ごとの手の列（問題の番号の順）。</summary>
        public ReadOnlyCollection<string> Moves { get; }

        public static ParseResult<SolutionBook> Parse(string text, int levelCount)
        {
            if (text == null) { throw new ArgumentNullException(nameof(text)); }

            var errors = new List<DataError>();
            var moves = new string?[levelCount];
            var lines = DataText.Lines(text);
            for (int i = 0; i < lines.Length; i++)
            {
                int lineNo = i + 1;
                string line = lines[i].Trim();
                if (DataText.IsBlankOrComment(line)) { continue; }

                string[] parts = DataText.SplitWords(line);
                if (parts.Length != 2
                    || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                    || number < 1
                    || number > levelCount)
                {
                    errors.Add(new DataError(lineNo, $"「問題の番号（1〜{levelCount}） 手の列」の形で書きます。"));
                    continue;
                }

                if (moves[number - 1] != null)
                {
                    errors.Add(new DataError(lineNo, $"問題 {number} の手順が重複しています。"));
                    continue;
                }

                string seq = parts[1];
                if (seq.Length > MaxMoves)
                {
                    errors.Add(new DataError(lineNo, $"手順は {MaxMoves} 手までです。"));
                    continue;
                }

                bool ok = true;
                foreach (char c in seq)
                {
                    if (!Solver.TryParseLetter(c, out _))
                    {
                        errors.Add(new DataError(lineNo, $"手は U・D・L・R で書きます: {c}"));
                        ok = false;
                        break;
                    }
                }

                if (ok) { moves[number - 1] = seq; }
            }

            var result = new string[levelCount];
            for (int i = 0; i < levelCount; i++)
            {
                if (moves[i] == null)
                {
                    errors.Add(new DataError(lines.Length, $"問題 {i + 1} の手順がありません。"));
                    continue;
                }

                result[i] = moves[i]!;
            }

            return errors.Count > 0
                ? ParseResult<SolutionBook>.Failure(errors)
                : ParseResult<SolutionBook>.Success(new SolutionBook(result));
        }
    }
}
