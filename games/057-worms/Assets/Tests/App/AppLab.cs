using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;

namespace Game.App.Tests
{
    /// <summary>App のテストの補助：CPU どうしの試合と、比べるための素朴な砲手。</summary>
    internal static class AppLab
    {
        /// <summary>素朴な砲手：自分のターンの 10 Tick 目に、無作為な武器（バズーカ・手榴弾）・向き・角度・強さで撃つ。</summary>
        public sealed class Naive
        {
            private readonly int _team;
            private readonly SeededRandom _random;
            private int _turn = -1;
            private int _ticks;

            public Naive(int team, int seed)
            {
                _team = team;
                _random = new SeededRandom((seed * 31) + team);
            }

            public void Act(Battle b)
            {
                if (b.IsOver || b.ActiveTeam != _team || b.Phase != TurnPhase.Aiming) { return; }
                if (b.Turn != _turn)
                {
                    _turn = b.Turn;
                    _ticks = 0;
                }

                if (++_ticks != 10) { return; }
                var worm = b.ActiveWorm;
                b.Face(worm, _random.Next(2) == 0 ? -1 : 1);
                b.Select(worm, _random.Next(2) == 0 ? Weapon.Bazooka : Weapon.Grenade);
                b.SetAim(worm, _random.Next(b.Rules.AimMax - b.Rules.AimMin + 1) + b.Rules.AimMin);
                b.Fire(worm, 20 + _random.Next(81));
            }
        }

        /// <summary>1 試合の結果。</summary>
        public sealed class Tally
        {
            public int Winner { get; set; } = -1;
            public int Turns { get; set; }
            public int Ticks { get; set; }
            public bool ByTurnLimit { get; set; }

            /// <summary>正式に決着したか（false は Tick の上限で打ち切った未決着。引き分けの Winner −1 と区別する）。</summary>
            public bool Decided { get; set; }

            /// <summary>着地の落下ダメージ（受けたチームごと。発生源は数えない）。</summary>
            public int[] FallDamage { get; } = new int[2];
            public int[] DamageDealt { get; } = new int[2];
            public int[] SelfDamage { get; } = new int[2];
            public int[] Shots { get; } = new int[2];
            public uint Hash { get; set; }
        }

        /// <summary>チームごとの操作（CPU の設定か、null なら素朴な砲手）で 1 試合を回す。</summary>
        public static Tally Play(int seed, CpuSettings?[] teams, BattleConfig? config = null, int maxTicks = 400_000)
        {
            var battle = Battle.Create(config ?? new BattleConfig(), seed);
            var cpus = new CpuGunner?[2];
            var naive = new Naive?[2];
            for (var t = 0; t < 2; t++)
            {
                if (teams[t] != null) { cpus[t] = new CpuGunner(t, teams[t]!, seed); }
                else { naive[t] = new Naive(t, seed); }
            }

            var tally = new Tally();
            while (!battle.IsOver && battle.Tick < maxTicks)
            {
                var team = battle.ActiveTeam;
                if (cpus[team] != null) { cpus[team]!.Act(battle); }
                else { naive[team]!.Act(battle); }
                battle.Step();

                // 爆発のダメージ（Damaged）は撃ったチームのターンの中で起きる（弾は落ち着き待ちの打ち切りで消える）ので、
                // Step の前のターンのチームを発生源にする。ターンをまたぎうる落下ダメージは発生源を決めず、受けたチームで数える
                foreach (var e in battle.World.Events)
                {
                    if (e.Kind == WorldEventKind.Fired) { tally.Shots[battle.World.Worms[e.Worm].Team]++; }
                    if (e.Kind == WorldEventKind.Landed && e.Amount > 0) { tally.FallDamage[battle.World.Worms[e.Worm].Team] += e.Amount; }
                    if (e.Kind != WorldEventKind.Damaged) { continue; }
                    var victim = battle.World.Worms[e.Worm].Team;
                    if (victim == team) { tally.SelfDamage[victim] += e.Amount; }
                    else { tally.DamageDealt[team] += e.Amount; }
                }
            }

            tally.Decided = battle.IsOver;
            tally.Winner = battle.Winner;
            tally.Turns = battle.Turn;
            tally.Ticks = battle.Tick;
            tally.ByTurnLimit = battle.IsOver && battle.Turn >= battle.Rules.MaxTurns && battle.Remaining(0) > 0 && battle.Remaining(1) > 0;
            tally.Hash = battle.Hash();
            return tally;
        }
    }
}
