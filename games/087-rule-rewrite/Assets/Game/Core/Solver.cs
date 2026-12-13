using System;
using System.Collections.Generic;
using System.Text;

namespace Game.Core
{
    public enum SolveStatus
    {
        Solved,
        /// <summary>到達できる局面を全て調べて、勝てる局面がなかった。</summary>
        Unsolvable,
        /// <summary>局面の数の上限で打ち切った（解けるかどうかは言わない）。</summary>
        LimitReached,
    }

    public sealed class SolveResult
    {
        internal SolveResult(SolveStatus status, string moves, int explored)
        {
            Status = status;
            Moves = moves;
            Explored = explored;
        }

        public SolveStatus Status { get; }

        /// <summary>最短の手の列（U・D・L・R）。解けなければ空。</summary>
        public string Moves { get; }

        /// <summary>調べた局面の数。</summary>
        public int Explored { get; }
    }

    /// <summary>
    /// 幅優先探索の解き手。遊ぶときと同じ段の列（<see cref="RuleEngine"/>）で 1 手ずつ進める。
    /// 局面は駒の番号を無視した形でまとめる（番号は移動の結果を変えない：同じ前後位置の物は別の列にいるか、同じマスで同じ動きをする）。
    /// 行き詰まった局面からは進めない（Undo は探索に要らない）。
    /// </summary>
    public static class Solver
    {
        private static readonly Direction[] _directions = { Direction.Up, Direction.Down, Direction.Left, Direction.Right };

        public static char Letter(Direction d) => d switch
        {
            Direction.Up => 'U',
            Direction.Down => 'D',
            Direction.Left => 'L',
            _ => 'R',
        };

        public static Direction FromLetter(char c) =>
            TryParseLetter(c, out var d) ? d : throw new ArgumentException($"手は U・D・L・R です: {c}", nameof(c));

        public static bool TryParseLetter(char c, out Direction d)
        {
            switch (c)
            {
                case 'U': d = Direction.Up; return true;
                case 'D': d = Direction.Down; return true;
                case 'L': d = Direction.Left; return true;
                case 'R': d = Direction.Right; return true;
                default: d = Direction.Up; return false;
            }
        }

        public static SolveResult Solve(Level level, WordBook words, int maxStates, EngineOptions? options = null)
        {
            if (level == null) { throw new ArgumentNullException(nameof(level)); }
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            if (maxStates <= 0) { throw new ArgumentOutOfRangeException(nameof(maxStates)); }

            var opts = options ?? EngineOptions.Default;
            var start = RuleEngine.Settle(level.Start, words, opts);
            if (start.Outcome == TurnOutcome.Won) { return new SolveResult(SolveStatus.Solved, string.Empty, 1); }

            var parent = new Dictionary<string, (string Key, char Move)>(StringComparer.Ordinal);
            string startKey = start.Board.ShapeKey();
            parent[startKey] = (string.Empty, ' ');
            var queue = new Queue<(TurnResult State, string Key)>();
            queue.Enqueue((start, startKey));
            while (queue.Count > 0)
            {
                var (state, key) = queue.Dequeue();
                if (state.Outcome != TurnOutcome.Playing) { continue; }

                foreach (var d in _directions)
                {
                    var next = RuleEngine.Turn(state, d, words, opts);
                    if (!next.Report.Moved) { continue; }
                    string nextKey = next.Board.ShapeKey();
                    if (parent.ContainsKey(nextKey)) { continue; }
                    parent[nextKey] = (key, Letter(d));
                    if (next.Outcome == TurnOutcome.Won)
                    {
                        return new SolveResult(SolveStatus.Solved, PathTo(parent, nextKey), parent.Count);
                    }

                    if (parent.Count >= maxStates)
                    {
                        return new SolveResult(SolveStatus.LimitReached, string.Empty, parent.Count);
                    }

                    queue.Enqueue((next, nextKey));
                }
            }

            return new SolveResult(SolveStatus.Unsolvable, string.Empty, parent.Count);
        }

        private static string PathTo(Dictionary<string, (string Key, char Move)> parent, string key)
        {
            var moves = new StringBuilder();
            while (parent[key].Move != ' ')
            {
                var (prev, move) = parent[key];
                moves.Insert(0, move);
                key = prev;
            }

            return moves.ToString();
        }
    }
}
