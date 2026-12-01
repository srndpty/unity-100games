using System;

namespace Game.Core
{
    /// <summary>地面（地形編集はしない）。</summary>
    public enum Ground : byte
    {
        Land,
        Water,
    }

    /// <summary>マスに建っている物。道路と電線だけは重ねられる（<see cref="RoadLine"/>）。</summary>
    public enum Facility : byte
    {
        None,
        Road,
        Line,
        RoadLine,
        Residential,
        Commercial,
        Industrial,
        Plant,
    }

    /// <summary>建設の道具。</summary>
    public enum BuildTool
    {
        Road,
        Line,
        Residential,
        Commercial,
        Industrial,
        Plant,
        Bulldoze,
    }

    /// <summary>マスの中身。発電所は 2 × 2 の左下のマスの番号（<see cref="PlantAnchor"/>）を 4 マスとも持つ。</summary>
    public readonly struct CityTile : IEquatable<CityTile>
    {
        public CityTile(Facility facility, int level, int plantAnchor)
        {
            Facility = facility;
            Level = level;
            PlantAnchor = plantAnchor;
        }

        public Facility Facility { get; }

        /// <summary>区画の段階（0〜3）。区画以外は 0。</summary>
        public int Level { get; }

        /// <summary>発電所の左下のマス（発電所以外は -1）。</summary>
        public int PlantAnchor { get; }

        public bool IsZone => Facility is Facility.Residential or Facility.Commercial or Facility.Industrial;

        public bool HasRoad => Facility is Facility.Road or Facility.RoadLine;

        public bool HasLine => Facility is Facility.Line or Facility.RoadLine;

        /// <summary>電気を伝える（発電所・電線・区画）。道路だけのマスは伝えない。</summary>
        public bool Conducts => HasLine || IsZone || Facility == Facility.Plant;

        public static CityTile Empty { get; } = new(Facility.None, 0, -1);

        public bool Equals(CityTile other) => Facility == other.Facility && Level == other.Level && PlantAnchor == other.PlantAnchor;

        public override bool Equals(object? obj) => obj is CityTile other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Facility, Level, PlantAnchor);

        public override string ToString() => $"{Facility}{(IsZone ? $" 段階 {Level}" : "")}";

        public static bool operator ==(CityTile left, CityTile right) => left.Equals(right);

        public static bool operator !=(CityTile left, CityTile right) => !left.Equals(right);
    }

    /// <summary>区画の種類の番号（需要の配列の添字）。</summary>
    public static class Zones
    {
        public const int Residential = 0;
        public const int Commercial = 1;
        public const int Industrial = 2;
        public const int Count = 3;

        /// <summary>区画の種類の番号（区画でなければ -1）。</summary>
        public static int KindOf(Facility s) => s switch
        {
            Facility.Residential => Residential,
            Facility.Commercial => Commercial,
            Facility.Industrial => Industrial,
            _ => -1,
        };

        public static Facility FacilityOf(BuildTool tool) => tool switch
        {
            BuildTool.Residential => Facility.Residential,
            BuildTool.Commercial => Facility.Commercial,
            BuildTool.Industrial => Facility.Industrial,
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };
    }
}
