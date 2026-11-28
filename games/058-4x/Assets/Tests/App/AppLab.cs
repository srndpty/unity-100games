using System.Collections.Generic;
using Game.App;
using Game.Core;
using IntGeometry;

namespace Game.App.Tests
{
    /// <summary>App のテストの補助：AI どうし・AI と素朴な相手の試合と、その集計。</summary>
    internal static class AppLab
    {
        /// <summary>素朴な相手：開拓者はすぐ都市を建て、生産・研究・移動は無作為、攻撃できれば半分の確率で攻撃する。</summary>
        public sealed class Naive
        {
            private readonly SeededRandom _random;

            public Naive(int seed) => _random = new SeededRandom((seed * 31) + 7);

            public void PlayTurn(Match m, int civ)
            {
                for (var k = 0; k < 40 && !m.IsOver && m.Active == civ; k++)
                {
                    var cands = new List<Command>();
                    var view = new CivView(m, civ);
                    if (view.Research == Tech.None)
                    {
                        for (var t = Tech.Pottery; t <= Tech.Mathematics; t++)
                        {
                            if (view.CanResearch(t) == Rejection.None) { cands.Add(Command.Research(t)); }
                        }
                    }

                    foreach (var c in view.MyCities())
                    {
                        if (c.Production != Item.None) { continue; }
                        for (var i = Item.Settler; i <= Item.Walls; i++)
                        {
                            if (view.CanBuild(c.Id, i) == Rejection.None) { cands.Add(Command.Produce(c.Id, i)); }
                        }
                    }

                    foreach (var u in view.MyUnits())
                    {
                        if (u.Kind == Item.Settler && view.CheckFound(u.Id) == Rejection.None)
                        {
                            cands.Clear();
                            cands.Add(Command.Found(u.Id));
                            break;
                        }

                        if (u.MovesLeft <= 0) { continue; }
                        foreach (var e in view.VisibleEnemies())
                        {
                            if (view.CheckAttack(u.Id, e.Tile) == Rejection.None && _random.Next(2) == 0) { cands.Add(Command.Attack(u.Id, e.Tile)); }
                        }

                        foreach (var kv in view.Reachable(u.Id))
                        {
                            if (kv.Key != u.Tile && _random.Next(4) == 0) { cands.Add(Command.Move(u.Id, kv.Key)); }
                        }
                    }

                    if (cands.Count == 0) { break; }
                    m.Apply(civ, cands[_random.Next(cands.Count)]);
                }

                if (!m.IsOver && m.Active == civ) { m.EndTurn(civ); }
            }
        }

        /// <summary>1 試合の結果。</summary>
        public sealed class Tally
        {
            public int Winner { get; set; } = -1;
            public bool Decided { get; set; }
            public bool ByElimination { get; set; }
            public int Turns { get; set; }
            public int[] Cities { get; } = new int[2];
            public int[] Techs { get; } = new int[2];
            public int[] Explored { get; } = new int[2];
            public int[] Attacks { get; } = new int[2];
            public int[] Captures { get; } = new int[2];
            public int[] Kills { get; } = new int[2];
            public int[] Score { get; } = new int[2];
            public int Commands { get; set; }
            public uint Hash { get; set; }
        }

        /// <summary>文明ごとに AI（設定）か素朴な相手（null）で 1 試合を回す。</summary>
        public static Tally Play(int seed, AiSettings?[] civs, GameConfig? config = null)
        {
            var m = Match.Create(config ?? new GameConfig(), seed);
            var ais = new AiPlayer?[2];
            var naive = new Naive?[2];
            for (var c = 0; c < 2; c++)
            {
                if (civs[c] != null) { ais[c] = new AiPlayer(civs[c]!); }
                else { naive[c] = new Naive(seed + c); }
            }

            var tally = new Tally();
            while (!m.IsOver && m.Turn <= 200)
            {
                var civ = m.Active;
                if (ais[civ] is { } ai)
                {
                    for (var k = 0; k < MatchFlow.MaxAiCommands && !m.IsOver && m.Active == civ; k++)
                    {
                        var cmd = ai.Next(new CivView(m, civ));
                        var r = m.Apply(civ, cmd);
                        tally.Commands++;
                        if (r != Rejection.None) { ai.Rejected(cmd); }
                        Count(m, tally);
                    }

                    if (!m.IsOver && m.Active == civ) { m.EndTurn(civ); }
                }
                else
                {
                    naive[civ]!.PlayTurn(m, civ);
                }
            }

            tally.Decided = m.IsOver;
            tally.Winner = m.Winner;
            tally.ByElimination = m.ByElimination;
            tally.Turns = m.Turn;
            for (var c = 0; c < 2; c++)
            {
                foreach (var city in m.Cities) { tally.Cities[c] += city.Owner == c ? 1 : 0; }
                tally.Techs[c] = m.Civs[c].KnownCount;
                tally.Explored[c] = m.ExploredCount(c);
                tally.Attacks[c] = ais[c]?.Attacks ?? 0;
                tally.Score[c] = m.ScoreOf(c);
            }

            tally.Hash = m.Hash();
            return tally;
        }

        private static void Count(Match m, Tally t)
        {
            foreach (var e in m.Events)
            {
                if (e.Kind == GameEventKind.CityCaptured) { t.Captures[e.Civ]++; }
                if (e.Kind == GameEventKind.UnitKilled) { t.Kills[1 - e.Civ]++; }
            }
        }
    }
}
