using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace Game.Core.Tests
{
    /// <summary>
    /// テスト用の盤を地図の文字列から作る補助。大文字は物、小文字と記号は文字ブロック。
    /// 物：B=BOT W=WALL C=CRATE S=STAR P=POOL E=EMBER。
    /// 文字：b w c s p e（名詞）、= (IS)、m=ME g=GOAL o=SOLID u=PUSH h=HARM k=SINK t=HOT l=MELT。
    /// </summary>
    internal static class Lab
    {
        public const string Legend =
            "legend\n" +
            "B thing BOT\nW thing WALL\nC thing CRATE\nS thing STAR\nP thing POOL\nE thing EMBER\n" +
            "b text BOT\nw text WALL\nc text CRATE\ns text STAR\np text POOL\ne text EMBER\n" +
            "= text IS\nm text ME\ng text GOAL\no text SOLID\nu text PUSH\nh text HARM\nk text SINK\nt text HOT\nl text MELT\n" +
            "end\n";

        private static WordBook? _words;

        public static WordBook Words => _words ??= WordBook.Parse(DataText("Words.txt")).Require();

        public static string DataText(string name, [CallerFilePath] string source = "")
        {
            var dir = Path.GetDirectoryName(source) ?? ".";
            return File.ReadAllText(Path.GetFullPath(Path.Combine(dir, "..", "..", "Game", "Data", name)));
        }

        public static string ReadmeText([CallerFilePath] string source = "")
        {
            var dir = Path.GetDirectoryName(source) ?? ".";
            return File.ReadAllText(Path.GetFullPath(Path.Combine(dir, "..", "..", "..", "README.md")));
        }

        public static string LevelText(params string[] rows) =>
            Legend + "level テスト\nmap\n" + string.Join("\n", rows) + "\nend\n";

        public static Level Level(params string[] rows) => LevelBook.Parse(LevelText(rows), Words).Require().Levels[0];

        public static Puzzle Puzzle(params string[] rows) => new(Level(rows), Words);

        /// <summary>検証をせずに盤を作る（始めに操作できる物がない盤など）。</summary>
        public static Board Board(params string[] rows)
        {
            var pieces = new List<Piece>();
            for (int y = 0; y < rows.Length; y++)
            {
                for (int x = 0; x < rows[y].Length; x++)
                {
                    char ch = rows[y][x];
                    if (ch == '.') { continue; }
                    pieces.Add(new Piece(pieces.Count + 1, Glyph(ch), x, y));
                }
            }

            return new Board(rows[0].Length, rows.Length, pieces);
        }

        public static Glyph Glyph(char ch)
        {
            const string things = "BWCSPE";
            const string nouns = "bwcspe";
            const string props = "mgouhktl";
            int i = things.IndexOf(ch, StringComparison.Ordinal);
            if (i >= 0) { return Core.Glyph.Thing(Noun(i)); }
            i = nouns.IndexOf(ch, StringComparison.Ordinal);
            if (i >= 0) { return Core.Glyph.Text(Word.Noun(Noun(i))); }
            if (ch == '=') { return Core.Glyph.Text(Word.Is); }
            i = props.IndexOf(ch, StringComparison.Ordinal);
            if (i >= 0) { return Core.Glyph.Text(Words.TryFind(PropName(i), out var w) ? w : throw new InvalidOperationException()); }
            throw new ArgumentException($"未知の文字: {ch}", nameof(ch));
        }

        public static int Noun(string name) => Words.TryFind(name, out var w) && w.Kind == WordKind.Noun ? w.Index : throw new ArgumentException(name, nameof(name));

        private static readonly string[] _nounNames = { "BOT", "WALL", "CRATE", "STAR", "POOL", "EMBER" };
        private static readonly string[] _propNames = { "ME", "GOAL", "SOLID", "PUSH", "HARM", "SINK", "HOT", "MELT" };

        private static int Noun(int column) => Noun(_nounNames[column]);

        private static string PropName(int column) => _propNames[column];

        /// <summary>その文字の駒を全て（番号の順）。</summary>
        public static List<Piece> All(Board board, char ch)
        {
            var g = Glyph(ch);
            return new List<Piece>(Filter(board, g));
        }

        private static IEnumerable<Piece> Filter(Board board, Glyph g)
        {
            foreach (var p in board.Pieces)
            {
                if (p.Glyph == g) { yield return p; }
            }
        }

        /// <summary>その文字の駒がちょうど 1 つならそれを返す。</summary>
        public static Piece One(Board board, char ch)
        {
            var all = All(board, ch);
            if (all.Count != 1) { throw new InvalidOperationException($"{ch} が {all.Count} 個あります。"); }
            return all[0];
        }

        public static Direction Dir(char ch) => ch switch
        {
            'U' => Direction.Up,
            'D' => Direction.Down,
            'L' => Direction.Left,
            'R' => Direction.Right,
            _ => throw new ArgumentException($"未知の向き: {ch}", nameof(ch)),
        };

        /// <summary>U・D・L・R の列で動かし、各手の結果を返す。</summary>
        public static List<MoveResult> Play(Puzzle puzzle, string moves)
        {
            var results = new List<MoveResult>();
            foreach (char ch in moves)
            {
                results.Add(puzzle.Move(Dir(ch)));
            }

            return results;
        }
    }
}
