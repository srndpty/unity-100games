using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 問題データ（Data/Levels.txt）。問題ごとに
    /// <c>level 名前</c>・<c>hint 案内</c>（省略可）・<c>map</c> … <c>end</c>・<c>move 文字 列 行 周期 位相</c> を並べる。
    /// 地図は上の行から書き、1 文字が 1 マス。<c>move</c> の列・行は地図に書いたとおり（左上が 0, 0）。
    /// </summary>
    /// <remarks>
    /// 凡例：<c>.</c> 空き・<c>#</c> 壁・<c>^</c> トゲ・<c>S</c> 自機の始め・<c>G</c> ゴールの扉・<c>C</c> 崩れる床・
    /// <c>D</c> 時限扉・<c>T</c> 時限スイッチ・<c>g</c> 緑のスイッチ・<c>E</c> <c>F</c> 巡回する敵（1 マス）・
    /// <c>P</c> <c>Q</c> 緑の動く足場（横に並べた数がマス数）。敵と足場のマスは空きとして扱い、<c>move</c> で往復の終点・周期・位相を決める。
    /// </remarks>
    public sealed class LevelBook
    {
        public const int MinSize = 3;
        public const int MaxWidth = 32;
        public const int MaxHeight = 18;
        public const int MaxLevels = 10;
        public const int MaxCrumbles = 64;
        public const int MaxGreens = 8;
        public const int MaxPeriod = 60 * 60 * 2;
        public const int MaxNameLength = 24;
        public const int MaxHintLength = 80;

        private LevelBook(Level[] levels)
        {
            Levels = Array.AsReadOnly(levels);
        }

        public ReadOnlyCollection<Level> Levels { get; }

        public int Count => Levels.Count;

        public static ParseResult<LevelBook> Parse(string text)
        {
            if (text == null) { throw new ArgumentNullException(nameof(text)); }

            var errors = new List<DataError>();
            var drafts = new List<Draft>();
            Draft? current = null;
            var lines = DataText.Lines(text);
            var i = 0;
            while (i < lines.Length)
            {
                var line = lines[i].Trim();
                var lineNo = i + 1;
                i++;
                if (DataText.IsBlankOrComment(line)) { continue; }

                var words = DataText.SplitWords(line);
                switch (words[0])
                {
                    case "level":
                        current = new Draft(lineNo, line.Substring(5).Trim());
                        drafts.Add(current);
                        if (current.Name.Length == 0 || current.Name.Length > MaxNameLength)
                        {
                            errors.Add(new DataError(lineNo, $"問題の名前は 1〜{MaxNameLength} 文字にします。"));
                        }

                        break;
                    case "hint":
                        if (current == null) { errors.Add(new DataError(lineNo, "hint は level の後に書きます。")); break; }
                        if (current.Hint != null) { errors.Add(new DataError(lineNo, "hint は 1 問に 1 つです。")); }
                        current.Hint = line.Substring(4).Trim();
                        if (current.Hint.Length > MaxHintLength) { errors.Add(new DataError(lineNo, $"hint は {MaxHintLength} 文字までです。")); }
                        break;
                    case "map":
                        if (current == null) { errors.Add(new DataError(lineNo, "map は level の後に書きます。")); break; }
                        if (current.Rows != null) { errors.Add(new DataError(lineNo, "map は 1 問に 1 つです。")); }
                        current.MapLine = lineNo;
                        current.Rows = new List<string>();
                        while (i < lines.Length && lines[i].Trim() != "end")
                        {
                            current.Rows.Add(lines[i].Trim());
                            i++;
                        }

                        if (i >= lines.Length) { errors.Add(new DataError(lineNo, "map の終わりの end がありません。")); }
                        i++;
                        break;
                    case "move":
                        if (current == null || current.Rows == null) { errors.Add(new DataError(lineNo, "move は map の後に書きます。")); break; }
                        current.Moves.Add((lineNo, words));
                        break;
                    default:
                        errors.Add(new DataError(lineNo, $"未知の行です: {line}"));
                        break;
                }
            }

            if (drafts.Count == 0) { errors.Add(new DataError(1, "問題が 1 つもありません。")); }
            if (drafts.Count > MaxLevels) { errors.Add(new DataError(drafts[MaxLevels].Line, $"問題は {MaxLevels} 問までです。")); }

            var levels = new List<Level>();
            foreach (var draft in drafts)
            {
                var level = Build(levels.Count, draft, errors);
                if (level != null) { levels.Add(level); }
            }

            return errors.Count == 0 ? ParseResult<LevelBook>.Success(new LevelBook(levels.ToArray())) : ParseResult<LevelBook>.Failure(errors);
        }

        private static Level? Build(int index, Draft draft, List<DataError> errors)
        {
            var before = errors.Count;
            var rows = draft.Rows;
            if (rows == null)
            {
                errors.Add(new DataError(draft.Line, $"問題「{draft.Name}」に map がありません。"));
                return null;
            }

            var height = rows.Count;
            var width = height == 0 ? 0 : rows[0].Length;
            if (height < MinSize || height > MaxHeight || width < MinSize || width > MaxWidth)
            {
                errors.Add(new DataError(draft.MapLine, $"地図の大きさは幅 {MinSize}〜{MaxWidth}・高さ {MinSize}〜{MaxHeight} にします（{width}×{height}）。"));
                return null;
            }

            var tiles = new TileKind[width * height];
            var starts = new List<(int Col, int Row)>();
            var letters = new Dictionary<char, List<(int Col, int Row, int Line)>>();
            int goals = 0, crumbles = 0, greens = 0;
            for (var r = 0; r < height; r++)
            {
                var text = rows[r];
                var lineNo = draft.MapLine + 1 + r;
                if (text.Length != width)
                {
                    errors.Add(new DataError(lineNo, $"地図の行の長さがそろっていません（{width} 文字にします）。"));
                    continue;
                }

                var row = height - 1 - r;
                for (var col = 0; col < width; col++)
                {
                    var c = text[col];
                    TileKind kind;
                    switch (c)
                    {
                        case '.': kind = TileKind.Empty; break;
                        case '#': kind = TileKind.Solid; break;
                        case '^': kind = TileKind.Spike; break;
                        case 'G': kind = TileKind.Goal; goals++; break;
                        case 'C': kind = TileKind.Crumble; crumbles++; break;
                        case 'D': kind = TileKind.Door; break;
                        case 'T': kind = TileKind.TimedSwitch; break;
                        case 'g': kind = TileKind.GreenSwitch; greens++; break;
                        case 'S': kind = TileKind.Empty; starts.Add((col, row)); break;
                        case 'E':
                        case 'F':
                        case 'P':
                        case 'Q':
                            kind = TileKind.Empty;
                            if (!letters.TryGetValue(c, out var cells)) { letters[c] = cells = new List<(int, int, int)>(); }
                            cells.Add((col, row, lineNo));
                            break;
                        default:
                            errors.Add(new DataError(lineNo, $"未知の文字です: {c}"));
                            kind = TileKind.Empty;
                            break;
                    }

                    tiles[(row * width) + col] = kind;
                }
            }

            if (starts.Count != 1) { errors.Add(new DataError(draft.MapLine, $"自機の始め S はちょうど 1 つ置きます（{starts.Count} 個）。")); }
            if (goals == 0) { errors.Add(new DataError(draft.MapLine, "ゴールの扉 G がありません。")); }
            if (crumbles > MaxCrumbles) { errors.Add(new DataError(draft.MapLine, $"崩れる床は {MaxCrumbles} マスまでです。")); }
            if (greens > MaxGreens) { errors.Add(new DataError(draft.MapLine, $"緑のスイッチは {MaxGreens} 個までです。")); }

            var walkers = new List<Mover>();
            var platforms = new List<Mover>();
            var moved = new HashSet<char>();
            foreach (var (lineNo, words) in draft.Moves)
            {
                var mover = ParseMove(lineNo, words, width, height, letters, moved, errors);
                if (mover == null) { continue; }
                (mover.Kind == MoverKind.Walker ? walkers : platforms).Add(mover);
            }

            foreach (var pair in letters)
            {
                if (!moved.Contains(pair.Key))
                {
                    errors.Add(new DataError(pair.Value[0].Line, $"{pair.Key} の move がありません。"));
                }
            }

            if (errors.Count != before || starts.Count != 1) { return null; }

            var (sc, sr) = starts[0];
            var startBox = new Box((sc * Units.Tile) + ((Units.Tile - Player.Width) / 2), sr * Units.Tile, Player.Width, Player.Height);
            walkers.Sort((a, b) => a.Letter.CompareTo(b.Letter));
            platforms.Sort((a, b) => a.Letter.CompareTo(b.Letter));
            return new Level(index, draft.Name, draft.Hint ?? string.Empty, width, height, tiles, startBox, walkers.ToArray(), platforms.ToArray());
        }

        private static Mover? ParseMove(int lineNo, string[] words, int width, int height, Dictionary<char, List<(int Col, int Row, int Line)>> letters, HashSet<char> moved, List<DataError> errors)
        {
            if (words.Length != 6 || words[1].Length != 1)
            {
                errors.Add(new DataError(lineNo, "move は「move 文字 列 行 周期 位相」と書きます。"));
                return null;
            }

            var letter = words[1][0];
            if (!letters.TryGetValue(letter, out var cells))
            {
                errors.Add(new DataError(lineNo, $"地図に {letter} がありません。"));
                return null;
            }

            if (!moved.Add(letter))
            {
                errors.Add(new DataError(lineNo, $"{letter} の move が 2 つあります。"));
                return null;
            }

            if (!DataText.TryInt(words[2], out var col) || !DataText.TryInt(words[3], out var mapRow) ||
                !DataText.TryInt(words[4], out var period) || !DataText.TryInt(words[5], out var phase))
            {
                errors.Add(new DataError(lineNo, "move の数は 0 以上の整数で書きます。"));
                return null;
            }

            var kind = letter == 'E' || letter == 'F' ? MoverKind.Walker : MoverKind.Platform;
            cells.Sort((a, b) => a.Col.CompareTo(b.Col));
            var first = cells[0];
            var tiles = cells.Count;
            for (var k = 1; k < cells.Count; k++)
            {
                if (cells[k].Row != first.Row || cells[k].Col != first.Col + k)
                {
                    errors.Add(new DataError(cells[k].Line, $"{letter} は横に続けて 1 か所だけ置きます。"));
                    return null;
                }
            }

            if (kind == MoverKind.Walker && tiles != 1)
            {
                errors.Add(new DataError(first.Line, $"敵 {letter} は 1 マスです。"));
                return null;
            }

            var row = height - 1 - mapRow;
            if (col + tiles > width || mapRow >= height)
            {
                errors.Add(new DataError(lineNo, $"{letter} の終点が地図の外です。"));
                return null;
            }

            if ((col != first.Col && row != first.Row) || (col == first.Col && row == first.Row))
            {
                errors.Add(new DataError(lineNo, $"{letter} の終点は、始めと同じ行か同じ列の別のマスにします。"));
                return null;
            }

            if (period < 2 || period > MaxPeriod || period % 2 != 0)
            {
                errors.Add(new DataError(lineNo, $"周期は 2〜{MaxPeriod.ToString(CultureInfo.InvariantCulture)} の偶数にします。"));
                return null;
            }

            if (phase >= period)
            {
                errors.Add(new DataError(lineNo, "位相は 0 以上・周期未満にします。"));
                return null;
            }

            var start = MoverBox(kind, first.Col, first.Row, tiles);
            var end = MoverBox(kind, col, row, tiles);
            return new Mover(kind, letter, start, end, period, phase);
        }

        private static Box MoverBox(MoverKind kind, int col, int row, int tiles)
        {
            return kind == MoverKind.Walker
                ? new Box((col * Units.Tile) + ((Units.Tile - Mover.WalkerWidth) / 2), row * Units.Tile, Mover.WalkerWidth, Mover.WalkerHeight)
                : new Box(col * Units.Tile, (row * Units.Tile) + Units.Tile - Mover.PlatformHeight, tiles * Units.Tile, Mover.PlatformHeight);
        }

        private sealed class Draft
        {
            public Draft(int line, string name)
            {
                Line = line;
                Name = name;
            }

            public int Line { get; }
            public string Name { get; }
            public string? Hint { get; set; }
            public int MapLine { get; set; }
            public List<string>? Rows { get; set; }
            public List<(int Line, string[] Words)> Moves { get; } = new();
        }
    }
}
