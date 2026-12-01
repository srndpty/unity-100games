#nullable enable
using Game.Core;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Game.Unity
{
    /// <summary>
    /// 町の描画に使うタイルの組（エディタの <c>AkariArtGenerator</c> がドット絵の PNG と Tile アセットから作る）。
    /// 道路と電線は上・右・下・左（1・2・4・8）の隣接の組 16 通り、建物は種類 × 段階 1〜3 × 灯り（通電）の有無。
    /// </summary>
    [CreateAssetMenu(menuName = "Akari/TileSet", fileName = "AkariTileSet")]
    public sealed class AkariTileSet : ScriptableObject
    {
        public const int Masks = 16;
        public const int BuildingCount = Zones.Count * (CityConfig.Levels - 1) * 2;

        /// <summary>陸 2 種・水 2 種（市松に交互に置く）。</summary>
        public TileBase[] Land = new TileBase[4];
        public TileBase[] Road = new TileBase[Masks];
        public TileBase[] Line = new TileBase[Masks];

        /// <summary>段階 0 の区画（住宅・商業・工業）。</summary>
        public TileBase[] Lot = new TileBase[Zones.Count];
        public TileBase[] Building = new TileBase[BuildingCount];

        /// <summary>2 × 2 の発電所（左下のマスに置く）。</summary>
        public TileBase? Plant;
        public TileBase? NoPower;
        public TileBase? NoRoad;
        public TileBase? NoCommute;

        /// <summary>色を付けて使う白い正方形（重ね表示・プレビュー）。</summary>
        public TileBase? Square;

        /// <summary>カーソルの枠。</summary>
        public TileBase? Frame;

        public static int BuildingIndex(int kind, int level, bool lit) => (((kind * (CityConfig.Levels - 1)) + (level - 1)) * 2) + (lit ? 1 : 0);

        public static int LandIndex(Ground ground, int x, int y) => (ground == Game.Core.Ground.Water ? 2 : 0) + ((x + y) & 1);

        /// <summary>欠けている物の名前（揃っていれば null）。</summary>
        public string? Missing()
        {
            if (Land == null || Land.Length != 4) { return "Land は 4 つ"; }
            if (Road == null || Road.Length != Masks) { return "Road は 16"; }
            if (Line == null || Line.Length != Masks) { return "Line は 16"; }
            if (Lot == null || Lot.Length != Zones.Count) { return "Lot は 3"; }
            if (Building == null || Building.Length != BuildingCount) { return $"Building は {BuildingCount}"; }
            for (var i = 0; i < 4; i++) { if (Land[i] == null) { return $"Land[{i}]"; } }
            for (var i = 0; i < Masks; i++)
            {
                if (Road[i] == null) { return $"Road[{i}]"; }
                if (Line[i] == null) { return $"Line[{i}]"; }
            }

            for (var i = 0; i < Zones.Count; i++) { if (Lot[i] == null) { return $"Lot[{i}]"; } }
            for (var i = 0; i < BuildingCount; i++) { if (Building[i] == null) { return $"Building[{i}]"; } }
            if (Plant == null) { return nameof(Plant); }
            if (NoPower == null) { return nameof(NoPower); }
            if (NoRoad == null) { return nameof(NoRoad); }
            if (NoCommute == null) { return nameof(NoCommute); }
            if (Square == null) { return nameof(Square); }
            return Frame == null ? nameof(Frame) : null;
        }
    }
}
