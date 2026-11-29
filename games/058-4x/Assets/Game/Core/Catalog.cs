using System;

namespace Game.Core
{
    /// <summary>地形。</summary>
    public enum Terrain
    {
        Plains = 0,
        Grassland,
        Forest,
        Hills,
        Mountain,
        Water,
    }

    /// <summary>技術（7 つ）。</summary>
    public enum Tech
    {
        None = -1,
        Pottery = 0,
        Archery,
        Mining,
        Writing,
        Riding,
        Bronze,
        Mathematics,
    }

    /// <summary>都市が作れる物：部隊（開拓者〜投石機）と建物（穀物庫〜城壁）。部隊の種類にもこの値を使う。</summary>
    public enum Item
    {
        None = 0,
        Settler,
        Warrior,
        Archer,
        Horseman,
        Swordsman,
        Catapult,
        Granary,
        Library,
        Walls,
    }

    /// <summary>地形の性質。移動の費用 0 は通れない。</summary>
    public readonly struct TerrainInfo
    {
        public TerrainInfo(int food, int production, int moveCost, int defensePercent, bool cityOk)
        {
            Food = food;
            Production = production;
            MoveCost = moveCost;
            DefensePercent = defensePercent;
            CityOk = cityOk;
        }

        public int Food { get; }

        public int Production { get; }

        public int MoveCost { get; }

        public int DefensePercent { get; }

        /// <summary>都市を建てられる。</summary>
        public bool CityOk { get; }

        public bool Passable => MoveCost > 0;
    }

    /// <summary>技術の費用と前提。</summary>
    public readonly struct TechInfo
    {
        public TechInfo(string name, int cost, Tech prerequisite)
        {
            Name = name;
            Cost = cost;
            Prerequisite = prerequisite;
        }

        public string Name { get; }

        public int Cost { get; }

        public Tech Prerequisite { get; }
    }

    /// <summary>作れる物の費用・必要な技術と、部隊なら強さ・移動。</summary>
    public readonly struct ItemInfo
    {
        public ItemInfo(string name, int cost, Tech requires, int strength = 0, int ranged = 0, int range = 0, int moves = 0, int cityPercent = 100)
        {
            Name = name;
            Cost = cost;
            Requires = requires;
            Strength = strength;
            Ranged = ranged;
            Range = range;
            Moves = moves;
            CityPercent = cityPercent;
        }

        public string Name { get; }

        public int Cost { get; }

        public Tech Requires { get; }

        /// <summary>近接の強さ（守りにも使う）。開拓者は 0（戦えない）。</summary>
        public int Strength { get; }

        /// <summary>遠隔の強さ（0 は遠隔なし）。</summary>
        public int Ranged { get; }

        public int Range { get; }

        public int Moves { get; }

        /// <summary>都市を攻めるときの倍率（%）。</summary>
        public int CityPercent { get; }
    }

    /// <summary>
    /// 規則のデータ（地形・技術・作れる物の表）。遊んで決める数値は <see cref="GameConfig"/> に出し、
    /// この表はルール表（README）と同じ固定のデータにする。
    /// </summary>
    public static class Catalog
    {
        public const int TechCount = 7;

        public const int ItemCount = 10;

        private static readonly TerrainInfo[] _terrains =
        {
            new(1, 1, 1, 0, true),   // 平地
            new(2, 0, 1, 0, true),   // 草原
            new(0, 2, 2, 25, false), // 森
            new(0, 2, 2, 25, true),  // 丘
            new(0, 1, 0, 0, false),  // 山（通れない）
            new(1, 0, 0, 0, false),  // 海（通れない）
        };

        private static readonly string[] _terrainNames = { "平地", "草原", "森", "丘", "山", "海" };

        private static readonly TechInfo[] _techs =
        {
            new("陶器", 20, Tech.None),
            new("弓術", 20, Tech.None),
            new("採鉱", 20, Tech.None),
            new("筆記", 30, Tech.None),
            new("騎乗", 30, Tech.None),
            new("青銅", 45, Tech.Mining),
            new("数学", 45, Tech.Writing),
        };

        private static readonly ItemInfo[] _items =
        {
            new("なし", 0, Tech.None),
            new("開拓者", 30, Tech.None, moves: 2),
            new("戦士", 10, Tech.None, strength: 8, moves: 2),
            new("弓兵", 20, Tech.Archery, strength: 6, ranged: 8, range: 2, moves: 2),
            new("騎兵", 25, Tech.Riding, strength: 12, moves: 4),
            new("剣士", 30, Tech.Bronze, strength: 16, moves: 2),
            new("投石機", 35, Tech.Mathematics, strength: 4, ranged: 14, range: 2, moves: 1, cityPercent: 200),
            new("穀物庫", 30, Tech.Pottery),
            new("図書館", 35, Tech.Writing),
            new("城壁", 30, Tech.Mining),
        };

        public static TerrainInfo Of(Terrain t) => _terrains[(int)t];

        public static string Name(Terrain t) => _terrainNames[(int)t];

        public static TechInfo Of(Tech t) => t == Tech.None ? throw new ArgumentOutOfRangeException(nameof(t)) : _techs[(int)t];

        public static ItemInfo Of(Item item) => _items[(int)item];

        public static bool IsUnit(Item item) => item >= Item.Settler && item <= Item.Catapult;

        public static bool IsBuilding(Item item) => item >= Item.Granary && item <= Item.Walls;

        public static bool IsMilitary(Item item) => IsUnit(item) && item != Item.Settler;

        /// <summary>建物のビット（城郭などの有無を 1 つの int で持つ）。</summary>
        public static int BuildingBit(Item item) => IsBuilding(item) ? 1 << (item - Item.Granary) : throw new ArgumentOutOfRangeException(nameof(item));
    }
}
