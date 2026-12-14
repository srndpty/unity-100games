using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Game.Core;

namespace Game.Core.Tests
{
    /// <summary>テストの補助：小さな地図・操作の列・決まった乱数。</summary>
    internal static class Lab
    {
        public static PlayerInput Right => new(1, false);
        public static PlayerInput Left => new(-1, false);
        public static PlayerInput Jump => new(0, true);
        public static PlayerInput RightJump => new(1, true);
        public static PlayerInput Idle => PlayerInput.None;

        public static Level Level(string text) => LevelBook.Parse(text).Require().Levels[0];

        /// <summary>地図だけの 1 問（move の行は <paramref name="moves"/>）。</summary>
        public static Level Map(string map, string moves = "")
        {
            return Level("level テスト\nmap\n" + map.Trim() + "\nend\n" + moves);
        }

        public static RewindRun Run(Level level, RewindConfig? config = null, TimeLog? log = null) =>
            new(level, config ?? new RewindConfig(), log);

        public static void Forward(RewindRun run, PlayerInput input, int ticks)
        {
            for (var i = 0; i < ticks; i++) { run.Tick(input, false); }
        }

        public static void Rewind(RewindRun run, int ticks)
        {
            for (var i = 0; i < ticks; i++) { run.Tick(PlayerInput.None, true); }
        }

        /// <summary>決まった系列の乱数（xorshift32。System.Random は Mono と .NET で系列が一致する保証がない）。</summary>
        public sealed class Rng
        {
            private uint _x;

            public Rng(uint seed) => _x = seed == 0 ? 2463534242u : seed;

            public int Next(int max)
            {
                _x ^= _x << 13;
                _x ^= _x >> 17;
                _x ^= _x << 5;
                return (int)(_x % (uint)max);
            }

            public PlayerInput Input() => new(Next(3) - 1, Next(3) == 0);
        }

        /// <summary>入力を乱択で進めながら、世界の時刻ごとの時限のハッシュを記録する。</summary>
        public static Dictionary<long, uint> Play(RewindRun run, Rng rng, int ticks, List<PlayerInput>? inputs = null)
        {
            var recorded = new Dictionary<long, uint> { [run.WorldTick] = run.State.Hash() };
            for (var i = 0; i < ticks; i++)
            {
                var input = rng.Input();
                inputs?.Add(input);
                run.Tick(input, false);
                recorded[run.WorldTick] = run.State.Hash();
            }

            return recorded;
        }

        public static string DataText(string name, [CallerFilePath] string source = "")
        {
            var dir = Path.GetDirectoryName(source) ?? ".";
            return File.ReadAllText(Path.GetFullPath(Path.Combine(dir, "..", "..", "Game", "Data", name)));
        }
    }
}
