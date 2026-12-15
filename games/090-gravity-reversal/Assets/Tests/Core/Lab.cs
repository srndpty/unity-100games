using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using TileMotion;

namespace Game.Core.Tests
{
    /// <summary>テスト用の部屋・入力・乱数。</summary>
    internal static class Lab
    {
        /// <summary>壁で囲んだ一辺 10 の空き部屋。S は左下の床、G は右下の床。</summary>
        public static readonly string[] Box10 =
        {
            "##########",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#........#",
            "#S......G#",
            "##########",
        };

        public static Room Room(string[] map, Gravity gravity = Gravity.Down, string name = "test")
        {
            return RoomBook.Parse(Text(map, gravity, name)).Require().Rooms[0];
        }

        public static string Text(string[] map, Gravity gravity = Gravity.Down, string name = "test")
        {
            var text = new StringBuilder();
            text.Append("room ").Append(name).Append('\n');
            text.Append("gravity ").Append(RoomBook.GravityWord(gravity)).Append('\n');
            text.Append("map\n");
            foreach (var row in map) { text.Append(row).Append('\n'); }
            text.Append("end\n");
            return text.ToString();
        }

        /// <summary>地図を（見た目のまま）反時計回りに 90 度回す。</summary>
        public static string[] RotateMap(string[] map)
        {
            var n = map.Length;
            var rotated = new string[n];
            for (var r = 0; r < n; r++)
            {
                var row = new char[n];
                for (var c = 0; c < n; c++)
                {
                    row[c] = map[c][n - 1 - r];
                }

                rotated[r] = new string(row);
            }

            return rotated;
        }

        public static GravityRun Run(string[] map, Gravity gravity = Gravity.Down, GravityConfig? config = null)
        {
            return new GravityRun(Room(map, gravity), config ?? new GravityConfig());
        }

        /// <summary>同じ入力を <paramref name="ticks"/> Tick 続ける。</summary>
        public static void Hold(GravityRun run, PlayerInput input, int ticks)
        {
            for (var i = 0; i < ticks; i++) { run.Tick(input); }
        }

        /// <summary>回転を終えて接地するまで何も押さずに進める（上限付き）。</summary>
        public static void Settle(GravityRun run, int limit = 600)
        {
            for (var i = 0; i < limit; i++)
            {
                run.Tick(PlayerInput.None);
                if (run.Player.Grounded && run.Player.VelocityRight == 0 && run.Player.SinceTurn >= run.Config.TurnTicks) { return; }
            }

            throw new InvalidOperationException("接地しませんでした。");
        }

        public static PlayerInput Turn(Turn turn) => new(0, false, false, turn);

        /// <summary>Mono と .NET で同じ系列になる乱数（xorshift32）。</summary>
        public sealed class Rng
        {
            private uint _state;

            public Rng(uint seed)
            {
                _state = seed == 0 ? 1u : seed;
            }

            public int Next(int max)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return (int)(_state % (uint)max);
            }
        }

        /// <summary>乱択の入力（横・ジャンプ・ときどき重力の切り替え）。</summary>
        public static PlayerInput RandomInput(Rng rng)
        {
            var horizontal = rng.Next(3) - 1;
            var jump = rng.Next(4) == 0;
            var turn = rng.Next(12) switch
            {
                0 => Game.Core.Turn.Up,
                1 => Game.Core.Turn.Left,
                2 => Game.Core.Turn.Right,
                _ => Game.Core.Turn.None,
            };
            return new PlayerInput(horizontal, jump, false, turn);
        }

        /// <summary>壁で囲み、中に壁・灰色の床・トゲをばらまいた部屋（S は 1 つ、G は 1 つ）。</summary>
        public static string[] RandomMap(Rng rng, int size)
        {
            var cells = new char[size, size];
            var empties = new List<(int R, int C)>();
            for (var r = 0; r < size; r++)
            {
                for (var c = 0; c < size; c++)
                {
                    var border = r == 0 || c == 0 || r == size - 1 || c == size - 1;
                    char ch;
                    if (border) { ch = '#'; }
                    else
                    {
                        var roll = rng.Next(20);
                        ch = roll < 4 ? '#' : roll == 4 ? 'x' : roll == 5 ? '^' : '.';
                    }

                    cells[r, c] = ch;
                    if (ch == '.') { empties.Add((r, c)); }
                }
            }

            var s = empties[rng.Next(empties.Count)];
            cells[s.R, s.C] = 'S';
            empties.Remove(s);
            var g = empties[rng.Next(empties.Count)];
            cells[g.R, g.C] = 'G';
            var map = new string[size];
            for (var r = 0; r < size; r++)
            {
                var row = new char[size];
                for (var c = 0; c < size; c++) { row[c] = cells[r, c]; }
                map[r] = new string(row);
            }

            return map;
        }

        public static bool Overlaps(Room room, Box box) => SolidQuery.Overlaps(room, box);

        /// <summary>製品のデータ（Assets/Game/Data）の本文。</summary>
        public static string DataText(string name, [CallerFilePath] string source = "")
        {
            var dir = Path.GetDirectoryName(source) ?? ".";
            return File.ReadAllText(Path.GetFullPath(Path.Combine(dir, "..", "..", "Game", "Data", name)));
        }

        public static RoomBook Book => RoomBook.Parse(DataText("Rooms.txt")).Require();

        public static SolutionBook Solutions => SolutionBook.Parse(DataText("Solutions.txt"), Book.Count).Require();
    }
}
