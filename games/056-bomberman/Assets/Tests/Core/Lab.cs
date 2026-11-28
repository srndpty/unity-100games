using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る補助。</summary>
    internal static class Lab
    {
        public static MatchConfig Config() => new();

        public static Match Map(MatchConfig config, params string[] rows) => Match.FromMap(config, rows);

        public static FighterInput[] Idle() => new FighterInput[Match.Seats];

        public static FighterInput[] Only(int seat, Dir move, bool bomb = false)
        {
            var inputs = Idle();
            inputs[seat] = new FighterInput(move, bomb);
            return inputs;
        }

        public static void Run(Match match, int ticks, FighterInput[] inputs)
        {
            for (var i = 0; i < ticks; i++) { match.Step(inputs); }
        }

        /// <summary>入力なしで、条件を満たす出来事が出るまで進める（上限つき）。その Tick の出来事を返す。</summary>
        public static List<MatchEvent> RunUntil(Match match, MatchEventKind kind, int limit = 1000)
        {
            for (var i = 0; i < limit; i++)
            {
                match.Step(Idle());
                foreach (var e in match.Events)
                {
                    if (e.Kind == kind) { return new List<MatchEvent>(match.Events); }
                }
            }

            throw new InvalidOperationException($"{kind} が {limit} Tick の間に起きませんでした。");
        }

        public static List<MatchEvent> Of(IEnumerable<MatchEvent> events, MatchEventKind kind)
        {
            var list = new List<MatchEvent>();
            foreach (var e in events)
            {
                if (e.Kind == kind) { list.Add(e); }
            }

            return list;
        }

        public static SortedSet<int> Cells(IEnumerable<MatchEvent> events, MatchEventKind kind)
        {
            var set = new SortedSet<int>();
            foreach (var e in Of(events, kind)) { set.Add(e.Cell); }
            return set;
        }

        public static int Cell(Match match, int column, int row) => match.Arena.Index(column, row);

        /// <summary>文字の地図の盤（爆風の走査の単体テスト用）。先頭の行が上。'#' 硬い壁、'+' 壁、'o' 爆弾、'i' アイテム、'.' 床。</summary>
        public sealed class TextField : IBlastField
        {
            private readonly string[] _rows;

            public TextField(params string[] rows)
            {
                _rows = rows;
            }

            public int Width => _rows[0].Length;

            public int Height => _rows.Length;

            public int Cell(int column, int row) => (row * Width) + column;

            public BlastProbe Probe(int column, int row)
            {
                switch (_rows[Height - 1 - row][column])
                {
                    case '#': return BlastProbe.Hard;
                    case '+': return BlastProbe.Wall;
                    case 'o': return BlastProbe.Bomb;
                    case 'i': return BlastProbe.Item;
                    default: return BlastProbe.Open;
                }
            }
        }
    }
}
