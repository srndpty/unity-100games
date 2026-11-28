using System.Collections.Generic;
using Game.Core;

namespace Game.Core.Tests
{
    /// <summary>テストの場面を作る補助。</summary>
    internal static class Lab
    {
        public static BattleRules Rules(BattleConfig? config = null) => BattleRules.From(config ?? new BattleConfig());

        /// <summary>高さ 100 の平らな地面（y = 0〜100 が固体）。</summary>
        public static TerrainSketch Flat(int top = 100) => new TerrainSketch().Fill(0, 0, Terrain.Width - 1, top);

        /// <summary>平らな地面の上に、x の列ごとに 1 人ずつ（チームは順に 0, 1, 0, …）置く。</summary>
        public static World FlatWorld(BattleRules rules, params int[] xs)
        {
            var sketch = Flat();
            var list = new List<(int, int, int)>();
            for (var i = 0; i < xs.Length; i++) { list.Add((i % 2, xs[i], World.PlaceAbove(rules, sketch, xs[i]))); }
            return World.FromSketch(rules, sketch, list);
        }

        public static void Run(World world, int ticks)
        {
            for (var i = 0; i < ticks; i++) { world.Step(); }
        }

        public static List<WorldEvent> Of(World world, WorldEventKind kind)
        {
            var list = new List<WorldEvent>();
            foreach (var e in world.Events)
            {
                if (e.Kind == kind) { list.Add(e); }
            }

            return list;
        }

        /// <summary>静かになるまで進める（上限つき）。進めた Tick 数を返す。</summary>
        public static int Settle(World world, int limit = 3000)
        {
            var t = 0;
            while (!world.IsQuiet && t < limit)
            {
                world.Step();
                t++;
            }

            return t;
        }
    }
}
