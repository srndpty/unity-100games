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

            /// <summary>倒れたマスに自分の爆風が届いていた（自分だけ・他人と重なったの両方）。</summary>
            public int[] SelfKills { get; } = new int[Match.Seats];

            /// <summary>倒れたマスに届いていたのが自分の爆風だけ。</summary>
            public int[] OwnOnly { get; } = new int[Match.Seats];

            /// <summary>倒れたマスに届いていたのが他人の爆風だけ。</summary>
            public int[] OthersOnly { get; } = new int[Match.Seats];

            /// <summary>倒れたマスに自分と他人の爆風が重なっていた。</summary>
            public int[] Mixed { get; } = new int[Match.Seats];

            /// <summary>倒した数（倒れたマスに届いていた爆風の持ち主の、本人以外の全員に 1 ずつ）。</summary>
            public int[] Kills { get; } = new int[Match.Seats];

            /// <summary>壊した壁の数。</summary>
            public int[] Walls { get; } = new int[Match.Seats];

            /// <summary>生き残った Tick 数（倒れた Tick、生き残りは試合の長さ）。</summary>
            public int[] Survived { get; } = new int[Match.Seats];

            public int[] Ranks { get; } = new int[Match.Seats];
            public int Winner { get; set; } = -1;
            public int Ticks { get; set; }
            public bool TimedOut { get; set; }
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

        /// <summary>
        /// 座席ごとの判断（null の座席は素朴な爆弾魔）で 1 試合を回す。
        /// 爆風の持ち主は、燃えている間に届いた全員をマスごとのビットで持つ（最後の 1 人だけにしない。処理の順序に依らない）。
        /// </summary>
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
            var owners = new int[match.Arena.CellCount];
            var inputs = new FighterInput[Match.Seats];
            while (!match.IsOver && match.Tick < maxTicks)
            {
                for (var s = 0; s < Match.Seats; s++) { inputs[s] = brains[s]?.Decide(match) ?? reckless[s]!.Decide(match); }
                match.Step(inputs);
                foreach (var e in match.Events)
                {
                    if (e.Kind == MatchEventKind.BombPlaced) { tally.Placed[e.Seat]++; }
                    if (e.Kind == MatchEventKind.Flame) { owners[e.Cell] |= 1 << e.Seat; }
                    if (e.Kind == MatchEventKind.WallBroken) { tally.Walls[e.Seat]++; }
                }

                foreach (var e in match.Events)
                {
                    if (e.Kind != MatchEventKind.Down) { continue; }
                    var f = match.Fighters[e.Seat];
                    var mask = owners[match.Arena.Index(f.Column, f.Row)];
                    var own = 1 << e.Seat;
                    if (mask == own) { tally.OwnOnly[e.Seat]++; }
                    else if ((mask & own) == 0) { tally.OthersOnly[e.Seat]++; }
                    else { tally.Mixed[e.Seat]++; }
                    if ((mask & own) != 0) { tally.SelfKills[e.Seat]++; }
                    for (var s = 0; s < Match.Seats; s++)
                    {
                        if (s != e.Seat && (mask & (1 << s)) != 0) { tally.Kills[s]++; }
                    }
                }

                // 燃え終わったマスは持ち主を忘れる
                for (var cell = 0; cell < owners.Length; cell++)
                {
                    if (!match.Arena.IsBurning(cell)) { owners[cell] = 0; }
                }
            }

            tally.Winner = match.Winner;
            tally.Ticks = match.Tick;
            tally.TimedOut = !match.IsOver || match.TimedOut;
            tally.Hash = match.Hash();
            for (var s = 0; s < Match.Seats; s++)
            {
                tally.Ranks[s] = match.Rank(s);
                var f = match.Fighters[s];
                tally.Survived[s] = f.Alive ? match.Tick : f.DownTick;
            }

            return tally;
        }
    }
}
