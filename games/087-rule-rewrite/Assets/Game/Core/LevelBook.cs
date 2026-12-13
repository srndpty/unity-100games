using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Game.Core
{
    /// <summary>1 問：名前・ひとことの案内・始めの盤。</summary>
    public sealed class Level
    {
        public Level(int index, string name, string hint, Board start)
        {
            Index = index;
            Name = name;
            Hint = hint;
            Start = start;
        }

        /// <summary>0 から数えた問題の番号。</summary>
        public int Index { get; }
        public string Name { get; }
        public string Hint { get; }

        /// <summary>地図のとおりの盤（始めの規則の効果をまだ当てていない）。</summary>
        public Board Start { get; }
    }

    /// <summary>
    /// 問題データ（Data/Levels.txt）。凡例の塊 <c>legend … end</c> と、問題の塊
    /// <c>level 名前</c>・<c>hint 案内</c>（省略可）・<c>map</c> … <c>end</c> を並べる。
    /// 地図の 1 文字が 1 マスで、<c>.</c> は空き。凡例の行は <c>文字 thing 名詞</c> か <c>文字 text 語</c>。
    /// </summary>
    public sealed class LevelBook
    {
        public const int MinSize = 3;
        public const int MaxWidth = 20;
        public const int MaxHeight = 12;
        public const int MaxLevels = 20;
        public const char Empty = '.';

        private LevelBook(Level[] levels)
        {
            Levels = Array.AsReadOnly(levels);
        }

        public ReadOnlyCollection<Level> Levels { get; }

        public int Count => Levels.Count;

        public static ParseResult<LevelBook> Parse(string text, WordBook words)
        {
            if (text == null) { throw new ArgumentNullException(nameof(text)); }
            if (words == null) { throw new ArgumentNullException(nameof(words)); }

            var errors = new List<DataError>();
            var legend = new Dictionary<char, Glyph>();
            var levels = new List<Level>();
            var lines = DataText.Lines(text);
            int i = 0;
            bool sawLegend = false;
            while (i < lines.Length)
            {
                string line = lines[i].Trim();
                int lineNo = i + 1;
                i++;
                if (DataText.IsBlankOrComment(line)) { continue; }

                if (line == "legend")
                {
                    if (sawLegend) { errors.Add(new DataError(lineNo, "凡例は 1 つだけ書きます。")); }
                    sawLegend = true;
                    i = ReadLegend(lines, i, words, legend, errors);
                }
                else if (line.StartsWith("level ", StringComparison.Ordinal) || line == "level")
                {
                    if (!sawLegend) { errors.Add(new DataError(lineNo, "問題より前に凡例が必要です。")); }
                    i = ReadLevel(lines, i, lineNo, line.Substring(5).Trim(), words, legend, levels, errors);
                }
                else
                {
                    errors.Add(new DataError(lineNo, $"未知の行です: {line}"));
                }
            }

            if (levels.Count == 0) { errors.Add(new DataError(lines.Length, "問題が 1 つもありません。")); }
            if (levels.Count > MaxLevels) { errors.Add(new DataError(lines.Length, $"問題は {MaxLevels} 問までです。")); }

            return errors.Count > 0
                ? ParseResult<LevelBook>.Failure(errors)
                : ParseResult<LevelBook>.Success(new LevelBook(levels.ToArray()));
        }

        private static int ReadLegend(string[] lines, int i, WordBook words, Dictionary<char, Glyph> legend, List<DataError> errors)
        {
            while (i < lines.Length)
            {
                string line = lines[i].Trim();
                int lineNo = i + 1;
                i++;
                if (DataText.IsBlankOrComment(line)) { continue; }
                if (line == "end") { return i; }

                string[] parts = DataText.SplitWords(line);
                if (parts.Length != 3 || parts[0].Length != 1)
                {
                    errors.Add(new DataError(lineNo, "凡例は「文字 thing 名詞」か「文字 text 語」の形で書きます。"));
                    continue;
                }

                char key = parts[0][0];
                if (key == Empty || key < '!' || key > '~')
                {
                    errors.Add(new DataError(lineNo, $"凡例に使えない文字です: {key}"));
                    continue;
                }

                if (legend.ContainsKey(key))
                {
                    errors.Add(new DataError(lineNo, $"凡例の文字が重複しています: {key}"));
                    continue;
                }

                if (!words.TryFind(parts[2], out var word))
                {
                    errors.Add(new DataError(lineNo, $"語データにない語です: {parts[2]}"));
                    continue;
                }

                if (parts[1] == "thing")
                {
                    if (word.Kind != WordKind.Noun)
                    {
                        errors.Add(new DataError(lineNo, $"物になれるのは名詞だけです: {parts[2]}"));
                        continue;
                    }

                    legend[key] = Glyph.Thing(word.Index);
                }
                else if (parts[1] == "text")
                {
                    legend[key] = Glyph.Text(word);
                }
                else
                {
                    errors.Add(new DataError(lineNo, $"thing か text を書きます: {parts[1]}"));
                }
            }

            errors.Add(new DataError(lines.Length, "凡例が end で閉じていません。"));
            return i;
        }

        private static int ReadLevel(
            string[] lines,
            int i,
            int headerLine,
            string name,
            WordBook words,
            Dictionary<char, Glyph> legend,
            List<Level> levels,
            List<DataError> errors)
        {
            if (name.Length == 0) { errors.Add(new DataError(headerLine, "問題の名前がありません。")); }

            string hint = string.Empty;
            var rows = new List<string>();
            int mapLine = -1;
            bool inMap = false;
            while (i < lines.Length)
            {
                string raw = lines[i];
                string line = raw.Trim();
                int lineNo = i + 1;
                i++;
                if (inMap)
                {
                    if (line == "end")
                    {
                        AddLevel(headerLine, mapLine, name, hint, rows, words, legend, levels, errors);
                        return i;
                    }

                    rows.Add(line);
                    continue;
                }

                if (DataText.IsBlankOrComment(line)) { continue; }
                if (line.StartsWith("hint ", StringComparison.Ordinal))
                {
                    hint = line.Substring(5).Trim();
                }
                else if (line == "map")
                {
                    inMap = true;
                    mapLine = lineNo + 1;
                }
                else
                {
                    errors.Add(new DataError(lineNo, $"問題の中に未知の行があります: {line}"));
                }
            }

            errors.Add(new DataError(headerLine, "問題の地図が map … end で閉じていません。"));
            return i;
        }

        private static void AddLevel(
            int headerLine,
            int mapLine,
            string name,
            string hint,
            List<string> rows,
            WordBook words,
            Dictionary<char, Glyph> legend,
            List<Level> levels,
            List<DataError> errors)
        {
            int before = errors.Count;
            int height = rows.Count;
            int width = height > 0 ? rows[0].Length : 0;
            if (width < MinSize || height < MinSize || width > MaxWidth || height > MaxHeight)
            {
                errors.Add(new DataError(headerLine, $"盤の大きさは {MinSize}×{MinSize}〜{MaxWidth}×{MaxHeight} です（{width}×{height}）。"));
                return;
            }

            var pieces = new List<Piece>();
            for (int y = 0; y < height; y++)
            {
                if (rows[y].Length != width)
                {
                    errors.Add(new DataError(mapLine + y, $"行の長さがそろっていません（{rows[y].Length} 文字、1 行目は {width} 文字）。"));
                    continue;
                }

                for (int x = 0; x < width; x++)
                {
                    char c = rows[y][x];
                    if (c == Empty) { continue; }
                    if (!legend.TryGetValue(c, out var glyph))
                    {
                        errors.Add(new DataError(mapLine + y, $"凡例にない文字です: {c}"));
                        continue;
                    }

                    pieces.Add(new Piece(pieces.Count + 1, glyph, x, y));
                }
            }

            if (errors.Count > before) { return; }

            var board = new Board(width, height, pieces);
            var settled = RuleEngine.Settle(board, words);
            if (!settled.HasControlled)
            {
                errors.Add(new DataError(headerLine, "始めの盤に操作できる物がありません。"));
                return;
            }

            if (settled.Outcome == TurnOutcome.Won)
            {
                errors.Add(new DataError(headerLine, "始めの盤で既に勝っています。"));
                return;
            }

            levels.Add(new Level(levels.Count, name, hint, board));
        }
    }
}
