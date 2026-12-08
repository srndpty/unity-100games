using System;
using System.Collections.Generic;
using IntGeometry;

namespace Game.Core.Tests
{
    /// <summary>テストの道具：製品の盤と設定、文字で書く盤、乱数で選ぶ通しの試合。</summary>
    internal static class TestKit
    {
        public static readonly BoardLayout Standard = StandardBoard.Create();

        public static readonly int[] NormalFaces = { 1, 2, 3, 4, 5, 6 };

        public static readonly int[] SmallFaces = { 1, 2, 3 };

        public static readonly int[] Seats = { 0, 1, 2, 3 };

        public static PartyMatch Match(int seed) => PartyMatch.Create(new PartyConfig(), Standard, seed);

        /// <summary>
        /// 文字の盤：S スタート・B 青・R 赤・L 幸運・F 進む・K 戻る・W 入れ替え・D 寄付・Z 休み。位置は横一列。
        /// </summary>
        public static BoardLayout Board(string squares)
        {
            var kinds = new SquareKind[squares.Length];
            var cells = new Vec2i[squares.Length];
            for (var i = 0; i < squares.Length; i++)
            {
                kinds[i] = squares[i] switch
                {
                    'S' => SquareKind.Start,
                    'B' => SquareKind.Blue,
                    'R' => SquareKind.Red,
                    'L' => SquareKind.Lucky,
                    'F' => SquareKind.Forward,
                    'K' => SquareKind.Back,
                    'W' => SquareKind.Swap,
                    'D' => SquareKind.Donate,
                    'Z' => SquareKind.Rest,
                    _ => throw new ArgumentException($"知らない文字 {squares[i]}"),
                };
                cells[i] = new Vec2i(i, 0);
            }

            return new BoardLayout(kinds, cells);
        }

        public static PartyMatch Match(string squares, int seed = 1, PartyConfig? config = null) =>
            PartyMatch.Create(config ?? new PartyConfig(), Board(squares), seed);

        public static int Count(IReadOnlyList<PartyEvent> events, PartyEventKind kind)
        {
            var count = 0;
            foreach (var e in events)
            {
                if (e.Kind == kind) { count++; }
            }

            return count;
        }

        /// <summary>
        /// 乱数でサイコロの種類を選んで最後まで遊ぶ。各命令の後に check（試合, 命令の出来事）を呼ぶ。
        /// 戻り値は命令の数。
        /// </summary>
        public static int PlayOut(PartyMatch match, int choiceSeed, Action<PartyMatch, IReadOnlyList<PartyEvent>>? check = null)
        {
            var random = new RandomSeries(choiceSeed);
            var commands = 0;
            while (match.Status == MatchStatus.Running)
            {
                var kind = random.Chance(50) ? DieKind.Normal : DieKind.Small;
                var result = match.Roll(match.CurrentSeat, kind);
                if (result != TurnResult.Done) { throw new InvalidOperationException($"拒否された：{result}"); }
                commands++;
                check?.Invoke(match, match.Events);
            }

            return commands;
        }
    }
}
