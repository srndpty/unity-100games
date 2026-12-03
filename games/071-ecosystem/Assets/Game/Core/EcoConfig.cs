using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>地面。Unity の <c>Terrain</c> と名前を重ねない（059）。</summary>
    public enum Ground
    {
        /// <summary>草地。草が育ち、動物が歩ける。</summary>
        Meadow = 0,

        /// <summary>岩。通れない・草も育たない。</summary>
        Rock = 1,

        /// <summary>水。通れない・草も育たない。隣の草地は水辺として草がよく育つ。</summary>
        Water = 2,
    }

    /// <summary>動物の種。植物（草）は個体ではなくマスごとの量で持つ。</summary>
    public enum Animal
    {
        Herbivore = 0,
        Carnivore = 1,
    }

    /// <summary>生物の 3 種。絶滅の記録とグラフの系列に使う。</summary>
    public enum Species
    {
        Grass = 0,
        Herbivore = 1,
        Carnivore = 2,
    }

    /// <summary>
    /// 生態系の規則の設定（Unity のシリアライズのため公開フィールド）。<see cref="Validate"/> を通った値だけを <see cref="Ecosystem.Create"/> が受け付ける。
    /// 時間は Tick。草の量・エネルギー・確率（1/1000 単位）は全て整数で、Mono と .NET で同じ系列になる。
    /// 地図は文字の行で、先頭の行が一番上：<c>.</c> 草地・<c>#</c> 岩・<c>~</c> 水。
    /// </summary>
    [Serializable]
    public sealed class EcoConfig
    {
        public const int MaxWidth = 64;
        public const int MaxHeight = 40;
        public const int RegrowLevels = 3;

        /// <summary>既定の地図（40 × 24）。</summary>
        public string[] MapRows =
        {
            "........................................",
            "...........##...........................",
            "..........###.................~~~.......",
            "..........##.................~~~~~......",
            "..............................~~~.......",
            "........................................",
            "....~~..................................",
            "...~~~~...........##....................",
            "...~~~~~..........###...................",
            "....~~~............#....................",
            "........................................",
            "........................................",
            "..................................##....",
            ".........................~~......###....",
            "........................~~~~.....##.....",
            ".......##...............~~~.............",
            "......###...............................",
            ".......#................................",
            "........................................",
            "..............~~~...............~~......",
            ".............~~~~~.............~~~~.....",
            "..............~~~...............~~......",
            "........................................",
            "........................................",
        };

        /// <summary>1 日の長さ（Tick）。</summary>
        public int DayTicks = 24;

        /// <summary>共存を目指す日数。この日数ぶんの Tick の終わりで勝敗を決める。</summary>
        public int Days = 40;

        // ---- 植物（草） ----

        /// <summary>1 マスの草の上限。</summary>
        public int GrassMax = 60;

        /// <summary>再生の速さ（3 段階、Tick ごとに草が 1 以上のマスへ足す量）。開始前の設定で選ぶ。</summary>
        public int[] RegrowRates = { 1, 2, 3 };

        /// <summary>水辺（上下左右に水がある草地）の再生に足す量。</summary>
        public int WaterBonus = 1;

        /// <summary>草が 0 のマスが、隣に草があるときに芽吹く確率（1/1000、Tick ごと）。</summary>
        public int SproutPermille = 100;

        /// <summary>芽吹いたときの草の量。</summary>
        public int SproutAmount = 4;

        /// <summary>開始時の草の量（マスごとに 下限〜上限 の乱数）。</summary>
        public int InitialGrassMin = 20;
        public int InitialGrassMax = 60;

        // ---- 草食 ----

        public AnimalRules Herbivore = new()
        {
            EnergyMax = 100,
            Metabolism = 2,
            BreedEnergy = 60,
            BreedPermille = 250,
            BreedCooldown = 24,
            MatureTicks = 24,
            Lifespan = 240,
            LifespanJitter = 40,
            InitialEnergyMin = 30,
            InitialEnergyMax = 70,
        };

        /// <summary>草食が 1 Tick に食べる草の上限（食べた量がそのままエネルギーになる）。</summary>
        public int HerbivoreBite = 8;

        /// <summary>今のマスの草（食べた後）がこの値以上なら、草食は動かない。</summary>
        public int HerbivoreStayGrass = 12;

        /// <summary>同じマスか上下左右に肉食がいるとき、草食が逃げる確率（1/1000）。逃げるときは食べずに、肉食から一番遠い空いた隣へ動く。</summary>
        public int FleePermille = 700;

        // ---- 肉食 ----

        public AnimalRules Carnivore = new()
        {
            EnergyMax = 200,
            Metabolism = 4,
            BreedEnergy = 170,
            BreedPermille = 200,
            BreedCooldown = 48,
            MatureTicks = 48,
            Lifespan = 480,
            LifespanJitter = 80,
            InitialEnergyMin = 100,
            InitialEnergyMax = 160,
        };

        /// <summary>捕食の成功率（1/1000）。</summary>
        public int HuntPermille = 200;

        /// <summary>捕食 1 回で得るエネルギー。</summary>
        public int PreyEnergy = 60;

        /// <summary>肉食が草食に気づく距離（チェビシェフ距離）。</summary>
        public int SenseRadius = 2;

        // ---- 介入 ----

        /// <summary>1 試合で使える回数（放つ草食・放つ肉食・間引く・植える・焼くの順）。</summary>
        public int[] InterventionUses = { 6, 6, 4, 4, 3 };

        /// <summary>矩形の介入の 1 辺の上限（マス）。</summary>
        public int MaxAreaSide = 7;

        /// <summary>植えた後の草の量。</summary>
        public int PlantAmount = 50;

        /// <summary>焼いたマスが再生しない Tick。</summary>
        public int BurnTicks = 48;

        // ---- 開始前の設定の範囲 ----

        /// <summary>開始前に選べる初期数の上限（草食・肉食）。</summary>
        public int MaxInitialHerbivores = 120;
        public int MaxInitialCarnivores = 40;

        /// <summary>開始前の設定の既定値。</summary>
        public int DefaultHerbivores = 60;
        public int DefaultCarnivores = 6;
        public int DefaultRegrowLevel = 1;

        public EcoConfig Copy()
        {
            var c = (EcoConfig)MemberwiseClone();
            c.MapRows = (string[])MapRows.Clone();
            c.RegrowRates = (int[])RegrowRates.Clone();
            c.InterventionUses = (int[])InterventionUses.Clone();
            c.Herbivore = Herbivore.Copy();
            c.Carnivore = Carnivore.Copy();
            return c;
        }

        public AnimalRules RulesOf(Animal animal) => animal == Animal.Herbivore ? Herbivore : Carnivore;

        /// <summary>範囲の外の値を理由付きで返す（空なら正しい）。積と和は long で確かめる（041・043）。</summary>
        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            void Range(string name, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(DayTicks), DayTicks, 1, 10_000);
            Range(nameof(Days), Days, 1, 1000);
            Range("総 Tick（Days × DayTicks）", (long)Days * DayTicks, 1, 1_000_000);
            Range(nameof(GrassMax), GrassMax, 1, 10_000);
            if (RegrowRates == null || RegrowRates.Length != RegrowLevels)
            {
                e.Add($"{nameof(RegrowRates)} は {RegrowLevels} 段階");
            }
            else
            {
                for (var i = 0; i < RegrowLevels; i++) { Range($"{nameof(RegrowRates)}[{i}]", RegrowRates[i], 0, GrassMax); }
            }

            Range(nameof(WaterBonus), WaterBonus, 0, GrassMax);
            Range(nameof(SproutPermille), SproutPermille, 0, 1000);
            Range(nameof(SproutAmount), SproutAmount, 1, GrassMax);
            Range(nameof(InitialGrassMin), InitialGrassMin, 0, GrassMax);
            Range(nameof(InitialGrassMax), InitialGrassMax, InitialGrassMin, GrassMax);

            AnimalErrors(e, "草食", Herbivore);
            AnimalErrors(e, "肉食", Carnivore);
            Range(nameof(HerbivoreBite), HerbivoreBite, 1, GrassMax);
            Range(nameof(HerbivoreStayGrass), HerbivoreStayGrass, 0, (long)GrassMax + 1);
            Range(nameof(FleePermille), FleePermille, 0, 1000);
            Range(nameof(HuntPermille), HuntPermille, 0, 1000);
            Range(nameof(PreyEnergy), PreyEnergy, 1, 100_000);
            Range(nameof(SenseRadius), SenseRadius, 0, 20);

            if (InterventionUses == null || InterventionUses.Length != Interventions.KindCount)
            {
                e.Add($"{nameof(InterventionUses)} は {Interventions.KindCount} 種類");
            }
            else
            {
                for (var i = 0; i < Interventions.KindCount; i++) { Range($"{nameof(InterventionUses)}[{i}]", InterventionUses[i], 0, 1000); }
            }

            Range(nameof(MaxAreaSide), MaxAreaSide, 1, MaxWidth);
            Range(nameof(PlantAmount), PlantAmount, 1, GrassMax);
            Range(nameof(BurnTicks), BurnTicks, 0, 1_000_000);

            var meadows = MapErrors(e);
            Range(nameof(MaxInitialHerbivores), MaxInitialHerbivores, 1, Math.Max(1, meadows));
            Range(nameof(MaxInitialCarnivores), MaxInitialCarnivores, 1, Math.Max(1, meadows));
            Range(nameof(DefaultHerbivores), DefaultHerbivores, 1, MaxInitialHerbivores);
            Range(nameof(DefaultCarnivores), DefaultCarnivores, 1, MaxInitialCarnivores);
            Range(nameof(DefaultRegrowLevel), DefaultRegrowLevel, 0, RegrowLevels - 1);
            return e;
        }

        private static void AnimalErrors(List<string> e, string name, AnimalRules? r)
        {
            if (r == null)
            {
                e.Add($"{name}の規則がありません");
                return;
            }

            void Range(string field, long value, long min, long max)
            {
                if (value < min || value > max) { e.Add($"{name}の {field} は {min}〜{max}（{value}）"); }
            }

            Range(nameof(r.EnergyMax), r.EnergyMax, 2, 1_000_000);
            Range(nameof(r.Metabolism), r.Metabolism, 1, r.EnergyMax);
            Range(nameof(r.BreedEnergy), r.BreedEnergy, 2, r.EnergyMax);
            Range(nameof(r.BreedPermille), r.BreedPermille, 0, 1000);
            Range(nameof(r.BreedCooldown), r.BreedCooldown, 0, 1_000_000);
            Range(nameof(r.MatureTicks), r.MatureTicks, 0, 1_000_000);
            Range(nameof(r.LifespanJitter), r.LifespanJitter, 0, 1_000_000);
            Range(nameof(r.Lifespan), r.Lifespan, (long)r.LifespanJitter + 1, 1_000_000);
            Range(nameof(r.InitialEnergyMin), r.InitialEnergyMin, 1, r.EnergyMax);
            Range(nameof(r.InitialEnergyMax), r.InitialEnergyMax, r.InitialEnergyMin, r.EnergyMax);
        }

        /// <summary>地図の誤りを足し、草地のマスの数を返す。草地は上下左右でつながっていること。</summary>
        private int MapErrors(List<string> e)
        {
            if (MapRows == null || MapRows.Length == 0)
            {
                e.Add("地図がありません");
                return 0;
            }

            var h = MapRows.Length;
            var w = MapRows[0] == null ? 0 : MapRows[0].Length;
            if (h < 4 || h > MaxHeight) { e.Add($"地図の高さは 4〜{MaxHeight}（{h}）"); }
            if (w < 4 || w > MaxWidth) { e.Add($"地図の幅は 4〜{MaxWidth}（{w}）"); }
            for (var r = 0; r < h; r++)
            {
                var row = MapRows[r];
                if (row == null || row.Length != w)
                {
                    e.Add($"地図の {r} 行目の幅が {w} ではない");
                    return 0;
                }

                for (var x = 0; x < w; x++)
                {
                    if (!EcoMap.IsKnown(row[x])) { e.Add($"地図の {r} 行目 {x} 列目の文字が不明（{row[x]}）"); }
                }
            }

            if (e.Count > 0) { return 0; }
            var map = EcoMap.Parse(MapRows);
            if (map.MeadowCount == 0)
            {
                e.Add("草地がありません");
                return 0;
            }

            if (!map.MeadowsConnected()) { e.Add("草地が上下左右でつながっていません"); }
            return map.MeadowCount;
        }
    }

    /// <summary>動物の種ごとの規則。</summary>
    [Serializable]
    public sealed class AnimalRules
    {
        /// <summary>エネルギーの上限。</summary>
        public int EnergyMax;

        /// <summary>Tick ごとに減るエネルギー。0 以下で倒れる。</summary>
        public int Metabolism;

        /// <summary>繁殖に要るエネルギー。子には親のエネルギーの半分を渡す。</summary>
        public int BreedEnergy;

        /// <summary>条件を満たした Tick に繁殖する確率（1/1000）。</summary>
        public int BreedPermille;

        /// <summary>繁殖の後に待つ Tick。</summary>
        public int BreedCooldown;

        /// <summary>繁殖できるようになる年齢（Tick）。</summary>
        public int MatureTicks;

        /// <summary>寿命の中心（Tick）。個体ごとに ± <see cref="LifespanJitter"/> のぶれ。</summary>
        public int Lifespan;
        public int LifespanJitter;

        /// <summary>開始時・放ったときのエネルギー（下限〜上限の乱数）。</summary>
        public int InitialEnergyMin;
        public int InitialEnergyMax;

        public AnimalRules Copy() => (AnimalRules)MemberwiseClone();
    }

    /// <summary>
    /// 開始前の設定（3 種の初期数・草の再生の速さ・シード）。製品の開始では草食・肉食とも 1 頭以上。
    /// <see cref="Sandbox"/> はテストと測定のための切替で、絶滅しても試合を終えない（ハッシュに混ぜる、040）。
    /// </summary>
    public readonly struct EcoSetup
    {
        public EcoSetup(int herbivores, int carnivores, int regrowLevel, int seed, bool sandbox = false)
        {
            Herbivores = herbivores;
            Carnivores = carnivores;
            RegrowLevel = regrowLevel;
            Seed = seed;
            Sandbox = sandbox;
        }

        public int Herbivores { get; }

        public int Carnivores { get; }

        public int RegrowLevel { get; }

        public int Seed { get; }

        public bool Sandbox { get; }

        public static EcoSetup Default(EcoConfig config, int seed) =>
            new(config.DefaultHerbivores, config.DefaultCarnivores, config.DefaultRegrowLevel, seed);

        /// <summary>範囲の外なら理由、正しければ null。</summary>
        public string? Validate(EcoConfig config)
        {
            var min = Sandbox ? 0 : 1;
            if (Herbivores < min || Herbivores > config.MaxInitialHerbivores) { return $"草食の初期数は {min}〜{config.MaxInitialHerbivores}（{Herbivores}）"; }
            if (Carnivores < min || Carnivores > config.MaxInitialCarnivores) { return $"肉食の初期数は {min}〜{config.MaxInitialCarnivores}（{Carnivores}）"; }
            if (RegrowLevel < 0 || RegrowLevel >= EcoConfig.RegrowLevels) { return $"再生の速さは 0〜{EcoConfig.RegrowLevels - 1}（{RegrowLevel}）"; }
            return null;
        }

        public EcoSetup WithSeed(int seed) => new(Herbivores, Carnivores, RegrowLevel, seed, Sandbox);
    }
}
