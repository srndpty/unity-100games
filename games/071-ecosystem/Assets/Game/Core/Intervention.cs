using System;
using IntGeometry;

namespace Game.Core
{
    /// <summary>介入の種類。<see cref="EcoConfig.InterventionUses"/> の順と同じ。</summary>
    public enum InterventionKind
    {
        ReleaseHerbivore = 0,
        ReleaseCarnivore = 1,
        Cull = 2,
        Plant = 3,
        Burn = 4,
    }

    /// <summary>介入を受け付けない理由。</summary>
    public enum Refusal
    {
        None = 0,

        /// <summary>試合が終わっている。</summary>
        Finished,

        /// <summary>地図の外・範囲が裏返し。</summary>
        OutOfMap,

        /// <summary>範囲の 1 辺が上限を超える。</summary>
        TooLarge,

        /// <summary>岩・水には放てない。</summary>
        Blocked,

        /// <summary>そのマスには既に同じ種がいる（放つ予定を含む）。</summary>
        Occupied,

        /// <summary>この介入はもう使えない（予定を含む）。</summary>
        NoUsesLeft,

        /// <summary>何も変わらない（範囲に対象がいない・草がない）。</summary>
        Nothing,

        /// <summary>個体の番号を使い切った。</summary>
        NoMoreIds,

        /// <summary>種類が不明。</summary>
        Unknown,
    }

    /// <summary>マスの矩形（両端を含む）。</summary>
    public readonly struct Area : IEquatable<Area>
    {
        public Area(int minX, int minY, int maxX, int maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        public int MinX { get; }

        public int MinY { get; }

        public int MaxX { get; }

        public int MaxY { get; }

        public int Columns => MaxX - MinX + 1;

        public int Rows => MaxY - MinY + 1;

        public static Area Cell(Vec2i p) => new(p.X, p.Y, p.X, p.Y);

        /// <summary>2 つの角から作る（どちらの角が先でもよい）。</summary>
        public static Area FromCorners(Vec2i a, Vec2i b) =>
            new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

        public bool Contains(Vec2i p) => p.X >= MinX && p.X <= MaxX && p.Y >= MinY && p.Y <= MaxY;

        public bool Equals(Area other) => MinX == other.MinX && MinY == other.MinY && MaxX == other.MaxX && MaxY == other.MaxY;

        public override bool Equals(object? obj) => obj is Area other && Equals(other);

        public override int GetHashCode() => unchecked((((((MinX * 397) ^ MinY) * 397) ^ MaxX) * 397) ^ MaxY);

        public static bool operator ==(Area left, Area right) => left.Equals(right);

        public static bool operator !=(Area left, Area right) => !left.Equals(right);

        public override string ToString() => $"[{MinX}, {MinY}]-[{MaxX}, {MaxY}]";
    }

    /// <summary>
    /// 介入の命令。放つは 1 マス（<see cref="Area"/> の左上）、他は矩形。間引くは <see cref="Target"/> の種だけを除く。
    /// </summary>
    public readonly struct Intervention : IEquatable<Intervention>
    {
        public Intervention(InterventionKind kind, Area area, Animal target = Animal.Herbivore)
        {
            Kind = kind;
            Area = area;
            Target = kind switch
            {
                InterventionKind.ReleaseHerbivore => Animal.Herbivore,
                InterventionKind.ReleaseCarnivore => Animal.Carnivore,
                _ => target,
            };
        }

        public InterventionKind Kind { get; }

        public Area Area { get; }

        /// <summary>放つ・間引く種。</summary>
        public Animal Target { get; }

        public bool IsRelease => Kind == InterventionKind.ReleaseHerbivore || Kind == InterventionKind.ReleaseCarnivore;

        public static Intervention Release(Animal animal, Vec2i cell) =>
            new(animal == Animal.Herbivore ? InterventionKind.ReleaseHerbivore : InterventionKind.ReleaseCarnivore, Area.Cell(cell));

        public static Intervention Cull(Area area, Animal target) => new(InterventionKind.Cull, area, target);

        public static Intervention Plant(Area area) => new(InterventionKind.Plant, area);

        public static Intervention Burn(Area area) => new(InterventionKind.Burn, area);

        public bool Equals(Intervention other) => Kind == other.Kind && Area.Equals(other.Area) && Target == other.Target;

        public override bool Equals(object? obj) => obj is Intervention other && Equals(other);

        public override int GetHashCode() => unchecked((((int)Kind * 397) ^ Area.GetHashCode()) * 397) ^ (int)Target;

        public static bool operator ==(Intervention left, Intervention right) => left.Equals(right);

        public static bool operator !=(Intervention left, Intervention right) => !left.Equals(right);

        public override string ToString() => $"{Kind} {Area} {Target}";
    }

    public static class Interventions
    {
        public const int KindCount = 5;

        public static bool IsValid(InterventionKind kind) => kind >= InterventionKind.ReleaseHerbivore && kind <= InterventionKind.Burn;
    }
}
