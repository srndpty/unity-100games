using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;

namespace Game.App.Tests
{
    /// <summary>App のテストの補助：CPU だけの試合と、比べるための素朴な爆弾魔。</summary>
    internal static class AppLab
    {
        /// <summary>1 試合の結果。</summary>
        public sealed class Tally
        {
            public int[] Placed { get; } = new int[Match.Seats];
            public int[] SelfKills { get; } = new int[Match.Seats];
            public int[] Ranks { get; } = new int[Match.Seats];
            public int Winner { get; set; } = -1;
            public int Ticks { get; set; }
            public uint Hash { get; set; }
        }

        /// <summary>
        /// 比べるための素朴な爆弾魔：危険を見ない。壁が爆風に入るマスで 1/4 の確率で置き、15 Tick ごとに無作為に向きを変える。
        /// </summary>
        public sealed class Reckless
        {
            private readonly int _seat;
            private readonly SeededRandom _random;
            private readonly List<BlastCell> _scan = new();
            private Dir _dir = Dir.None;
            private int _timer;

            public Reckless(int seat, int seed)
            {
                _seat = seat;
                _random = new SeededRandom((seed * 31) + seat);
            }

            public FighterInput Decide(Match match)
            {
                var me = match.Fighters[_seat];
                if (!me.Alive) { return FighterInput.Idle; }
                if (--_timer <= 0)
                {
                    _dir = (Dir)(1 + _random.Next(4));
                    _timer = 15;
                }

                _scan.Clear();
                BlastScan.Scan(match, me.Column, me.Row, me.Range, _scan);
                var wall = _scan.Exists(c => c.Stop == BlastProbe.Wall);
                return new FighterInput(_dir, wall && _random.Next(4) == 0);
            }
        }

        /// <summary>座席ごとの判断（null の座席は素朴な爆弾魔）で 1 試合を回す。</summary>
        public static Tally Play(int seed, CpuProfile?[] profiles, int maxTicks = 10800, MatchConfig? config = null)
        {
            var match = Match.Create(config ?? new MatchConfig(), seed);
            var brains = new CpuBrain?[Match.Seats];
            var reckless = new Reckless?[Match.Seats];
            for (var s = 0; s < Match.Seats; s++)
            {
                if (profiles[s] != null) { brains[s] = new CpuBrain(s, profiles[s]!, seed); }
                else { reckless[s] = new Reckless(s, seed); }
            }

            var tally = new Tally();
            var owner = new int[match.Arena.CellCount];
            var inputs = new FighterInput[Match.Seats];
            while (!match.IsOver && match.Tick < maxTicks)
            {
                for (var s = 0; s < Match.Seats; s++) { inputs[s] = brains[s]?.Decide(match) ?? reckless[s]!.Decide(match); }
                match.Step(inputs);
                foreach (var e in match.Events)
                {
                    if (e.Kind == MatchEventKind.BombPlaced) { tally.Placed[e.Seat]++; }
                    if (e.Kind == MatchEventKind.Flame) { owner[e.Cell] = e.Seat; }
                }

                foreach (var e in match.Events)
                {
                    if (e.Kind != MatchEventKind.Down) { continue; }
                    var f = match.Fighters[e.Seat];
                    if (owner[match.Arena.Index(f.Column, f.Row)] == e.Seat) { tally.SelfKills[e.Seat]++; }
                }
            }

            tally.Winner = match.Winner;
            tally.Ticks = match.Tick;
            tally.Hash = match.Hash();
            for (var s = 0; s < Match.Seats; s++) { tally.Ranks[s] = match.Rank(s); }
            return tally;
        }
    }
}
