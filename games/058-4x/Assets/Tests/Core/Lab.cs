using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る補助。</summary>
    internal static class Lab
    {
        /// <summary>
        /// テストの計算の基準の設定：中心は 食 2・生 1、成長は 10 ＋ 人口 × 5（既定の値は試遊で替えるので、テストの数の計算は固定の値で書く）。
        /// </summary>
        public static GameConfig Config() => new() { CenterFood = 2, CenterProduction = 1, GrowthBase = 10, GrowthPerPop = 5 };

        public static Board Board => GameRules.From(Config()).Board;

        /// <summary>盤の番号（列, 行）。</summary>
        public static int T(int col, int row) => (row * 16) + col;

        /// <summary>全て草原の盤。<paramref name="set"/> で一部の地形を変える。</summary>
        public static Terrain[] Plain(params (int Tile, Terrain T)[] set)
        {
            var t = new Terrain[16 * 10];
            for (var i = 0; i < t.Length; i++) { t[i] = Terrain.Grassland; }
            foreach (var (tile, terrain) in set) { t[tile] = terrain; }
            return t;
        }

        /// <summary>中心の周り 1 を同じ地形にする指定。</summary>
        public static (int Tile, Terrain T)[] Around(int center, Terrain terrain)
        {
            var list = new List<(int, Terrain)>();
            foreach (var nb in Board.Neighbors(center)) { list.Add((nb, terrain)); }
            return list.ToArray();
        }

        public static Match Custom(GameConfig? config = null, params (int Tile, Terrain T)[] set) => Match.Custom(config ?? Config(), Plain(set));

        /// <summary>手番を終え、相手も手番を終えて、元の文明の次の手番へ戻る。</summary>
        public static void Round(Match m)
        {
            var civ = m.Active;
            Assert.That(m.EndTurn(civ), Is.EqualTo(Rejection.None));
            if (m.IsOver) { return; }
            Assert.That(m.EndTurn(1 - civ), Is.EqualTo(Rejection.None));
        }

        public static List<GameEvent> Of(Match m, GameEventKind kind)
        {
            var list = new List<GameEvent>();
            foreach (var e in m.Events)
            {
                if (e.Kind == kind) { list.Add(e); }
            }

            return list;
        }

        /// <summary>文明 <paramref name="civ"/> がターン <paramref name="turn"/> の精算で収穫した都市の、収穫の合計。</summary>
        public static Yield HarvestedYield(Match m, int civ, int turn)
        {
            var y = default(Yield);
            foreach (var c in m.Cities)
            {
                if (c.HarvestedBy == civ && c.HarvestedTurn == turn) { y += c.LastYield; }
            }

            return y;
        }
    }
}
