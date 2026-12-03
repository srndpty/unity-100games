using System.Collections.Generic;
using IntGeometry;

namespace Game.Core.Tests
{
    /// <summary>テストの場面づくり。</summary>
    internal static class Lab
    {
        /// <summary>全て草地の小さな地図の設定。乱数に頼らない場面を作るため、芽吹き・再生・初期の草を 0 にする。</summary>
        public static EcoConfig Quiet(int width = 8, int height = 6)
        {
            var c = new EcoConfig();
            var rows = new string[height];
            for (var y = 0; y < height; y++) { rows[y] = new string('.', width); }
            c.MapRows = rows;
            c.RegrowRates = new[] { 0, 0, 0 };
            c.SproutPermille = 0;
            c.InitialGrassMin = 0;
            c.InitialGrassMax = 0;
            c.MaxInitialHerbivores = 1;
            c.MaxInitialCarnivores = 1;
            c.DefaultHerbivores = 1;
            c.DefaultCarnivores = 1;
            return c;
        }

        /// <summary>個体を置かない（Put で置く）試合。絶滅しても終わらない。</summary>
        public static Ecosystem Empty(EcoConfig config, int seed = 1) =>
            Ecosystem.Create(config, new EcoSetup(0, 0, 0, seed, sandbox: true));

        public static Ecosystem Default(int seed = 1) =>
            Ecosystem.Create(new EcoConfig(), EcoSetup.Default(new EcoConfig(), seed));

        public static void Run(Ecosystem eco, int ticks)
        {
            for (var i = 0; i < ticks; i++) { eco.Step(); }
        }

        /// <summary>
        /// 不変条件の検査。数が負にならない・一覧と数と占有が一致する・番号が昇順で重複しない・草が範囲内・
        /// 個体の収支（開始 ＋ 生まれた ＋ 放った − 倒れた − 老いた − 間引いた − 食べられた ＝ 今の数）。
        /// </summary>
        public static string? Violation(Ecosystem eco, int initialHerbivores, int initialCarnivores)
        {
            if (eco.HerbivoreCount < 0 || eco.CarnivoreCount < 0 || eco.GrassCells < 0 || eco.GrassTotal < 0) { return "数が負"; }
            var herb = 0;
            var carn = 0;
            var lastId = 0;
            var seen = new HashSet<Vec2i>[] { new(), new() };
            foreach (var c in eco.Creatures)
            {
                if (c.Gone) { return $"倒れた個体 {c.Id} が一覧に残っている"; }
                if (c.Id <= lastId) { return $"番号が昇順でない（{lastId} → {c.Id}）"; }
                lastId = c.Id;
                if (c.Energy <= 0) { return $"エネルギーが 0 以下の個体 {c.Id}"; }
                if (!eco.Map.IsMeadow(c.Position)) { return $"個体 {c.Id} が草地の外"; }
                if (!seen[(int)c.Animal].Add(c.Position)) { return $"{c.Position} に同じ種が 2 頭"; }
                var at = c.Animal == Animal.Herbivore ? eco.HerbivoreAt(c.Position) : eco.CarnivoreAt(c.Position);
                if (at != c) { return $"個体 {c.Id} の占有の索引がずれている"; }
                if (c.Animal == Animal.Herbivore) { herb++; } else { carn++; }
            }

            if (lastId >= eco.NextId) { return "次の番号が使った番号以下"; }
            if (herb != eco.HerbivoreCount || carn != eco.CarnivoreCount) { return "数が一覧と違う"; }
            var t = eco.Tally;
            var herbBalance = initialHerbivores + t.Births(Animal.Herbivore) + t.Released(Animal.Herbivore)
                - t.Starved(Animal.Herbivore) - t.OldAge(Animal.Herbivore) - t.Culled(Animal.Herbivore) - t.Predations;
            if (herbBalance != herb) { return $"草食の収支が合わない（{herbBalance} ≠ {herb}）"; }
            var carnBalance = initialCarnivores + t.Births(Animal.Carnivore) + t.Released(Animal.Carnivore)
                - t.Starved(Animal.Carnivore) - t.OldAge(Animal.Carnivore) - t.Culled(Animal.Carnivore);
            if (carnBalance != carn) { return $"肉食の収支が合わない（{carnBalance} ≠ {carn}）"; }

            long total = 0;
            var cells = 0;
            for (var i = 0; i < eco.Map.CellCount; i++)
            {
                var g = eco.GrassAt(i);
                if (g < 0 || g > eco.GrassMax) { return $"草が範囲外（{g}）"; }
                if (g > 0 && eco.Map.GroundAt(i) != Ground.Meadow) { return "草地でないマスに草"; }
                total += g;
                if (g > 0) { cells++; }
            }

            if (total != eco.GrassTotal || cells != eco.GrassCells) { return "草の集計が合わない"; }
            if (eco.Log.Samples.Count != eco.Tick + 1) { return "統計の点の数が Tick と合わない"; }
            var last = eco.Log.Last;
            if (last.Herbivores != herb || last.Carnivores != carn || last.GrassCells != cells) { return "統計の最後の点が今の数と違う"; }
            return null;
        }
    }
}
