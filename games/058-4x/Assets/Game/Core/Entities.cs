using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>部隊。状態の変更は <see cref="Match"/> の命令と精算だけが行う。</summary>
    public sealed class Unit
    {
        internal Unit(int id, int owner, Item kind, int tile)
        {
            if (!Catalog.IsUnit(kind)) { throw new ArgumentOutOfRangeException(nameof(kind)); }
            Id = id;
            Owner = owner;
            Kind = kind;
            Tile = tile;
            Hp = 100;
        }

        public int Id { get; }

        public int Owner { get; }

        public Item Kind { get; }

        public int Tile { get; internal set; }

        public int Hp { get; internal set; }

        /// <summary>この手番の残りの移動力。</summary>
        public int MovesLeft { get; internal set; }

        /// <summary>この手番に動いたか攻撃したか（回復の条件）。</summary>
        public bool Acted { get; internal set; }

        /// <summary>この手番に攻撃したか（攻撃は 1 回）。</summary>
        public bool Attacked { get; internal set; }

        public ItemInfo Info => Catalog.Of(Kind);

        internal Unit Clone() => (Unit)MemberwiseClone();
    }

    /// <summary>都市の 1 ターンの収穫。</summary>
    public readonly struct Yield : IEquatable<Yield>
    {
        public Yield(int food, int production, int science)
        {
            Food = food;
            Production = production;
            Science = science;
        }

        public int Food { get; }

        public int Production { get; }

        public int Science { get; }

        public static Yield operator +(Yield a, Yield b) => new(a.Food + b.Food, a.Production + b.Production, a.Science + b.Science);

        public static bool operator ==(Yield a, Yield b) => a.Equals(b);

        public static bool operator !=(Yield a, Yield b) => !a.Equals(b);

        public bool Equals(Yield other) => Food == other.Food && Production == other.Production && Science == other.Science;

        public override bool Equals(object? obj) => obj is Yield y && Equals(y);

        public override int GetHashCode() => (Food * 1009) ^ (Production * 31) ^ Science;

        public override string ToString() => $"食 {Food}・生 {Production}・研 {Science}";
    }

    /// <summary>都市。番号が小さいほど古い（働くマスを先に取る）。</summary>
    public sealed class City
    {
        internal City(int id, int owner, int tile, string name)
        {
            Id = id;
            Owner = owner;
            Tile = tile;
            Name = name;
            Pop = 1;
            Hp = 100;
        }

        public int Id { get; }

        public int Owner { get; internal set; }

        public int Tile { get; }

        public string Name { get; }

        public int Pop { get; internal set; }

        public int FoodStock { get; internal set; }

        /// <summary>作っている物（<see cref="Item.None"/> は何も作らない）。</summary>
        public Item Production { get; internal set; }

        public int ProductionProgress { get; internal set; }

        /// <summary>建物のビット（<see cref="Catalog.BuildingBit"/>）。</summary>
        public int Buildings { get; internal set; }

        public int Hp { get; internal set; }

        /// <summary>直前の精算の収穫（その精算の持ち主の分として数えた値）。</summary>
        public Yield LastYield { get; internal set; }

        /// <summary>最後に収穫したターンと、そのときの持ち主（1 つの都市はターンごとに 1 回だけ収穫する）。</summary>
        public int HarvestedTurn { get; internal set; }

        public int HarvestedBy { get; internal set; } = -1;

        /// <summary>直前の精算で働いたマス（中心を除く）。読み取り専用（精算が新しい列に替える）。</summary>
        public IReadOnlyList<int> Worked { get; internal set; } = Array.AsReadOnly(Array.Empty<int>());

        public bool Has(Item building) => (Buildings & Catalog.BuildingBit(building)) != 0;

        internal City Clone()
        {
            // 働くマスの列は読み取り専用で書き換えないので、複製と共有してよい
            return (City)MemberwiseClone();
        }
    }

    /// <summary>文明（研究・視界・収入・スコア）。</summary>
    public sealed class Civ
    {
        internal Civ(int id, int tiles)
        {
            Id = id;
            Explored = new bool[tiles];
            Visible = new bool[tiles];
            SeenCityOwner = new int[tiles];
            SeenRuins = new bool[tiles];
            for (var i = 0; i < tiles; i++) { SeenCityOwner[i] = -1; }
            Research = Tech.None;
        }

        public int Id { get; }

        /// <summary>研究済みの技術のビット。</summary>
        public int Known { get; internal set; }

        /// <summary>研究している技術（<see cref="Tech.None"/> は未選択。研究は貯えに貯まる）。</summary>
        public Tech Research { get; internal set; }

        /// <summary>研究の貯え（完成で費用を引き、余りは次へ持ち越す）。</summary>
        public int ScienceStock { get; internal set; }

        /// <summary>直前の精算の文明全体の収入（都市の収穫の合計）。</summary>
        public Yield LastIncome { get; internal set; }

        public int Score { get; internal set; }

        public bool Eliminated { get; internal set; }

        internal bool[] Explored { get; private set; }

        internal bool[] Visible { get; private set; }

        /// <summary>マスごとに、最後に見た都市の持ち主（都市を見ていなければ −1）。</summary>
        internal int[] SeenCityOwner { get; private set; }

        /// <summary>マスごとに、最後に見たときに遺跡があったか（見ていなければ false）。遺跡は取られて消えるので、霧の中は最後に見た値を出す。</summary>
        internal bool[] SeenRuins { get; private set; }

        public bool IsKnown(Tech t) => t == Tech.None || (Known & (1 << (int)t)) != 0;

        public int KnownCount
        {
            get
            {
                var n = 0;
                for (var t = 0; t < Catalog.TechCount; t++) { n += (Known >> t) & 1; }
                return n;
            }
        }

        internal Civ Clone()
        {
            var c = (Civ)MemberwiseClone();
            c.Explored = (bool[])Explored.Clone();
            c.Visible = (bool[])Visible.Clone();
            c.SeenCityOwner = (int[])SeenCityOwner.Clone();
            c.SeenRuins = (bool[])SeenRuins.Clone();
            return c;
        }
    }
}
