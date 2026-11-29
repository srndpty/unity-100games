#nullable enable
using System;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// 面の地形の 1 枚絵（地図から描く）、資源 2 種、2 陣営のユニット 4 種と建物 3 種、選択の輪、1 ピクセルを PNG で作り、
    /// スプライト（1 単位 = 1 ピクセル）として取り込む。既にある PNG は上書きしない（手で描き直した絵を残す）。
    /// </summary>
    public static class RtsArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";

        public const string TerrainFile = "Terrain.png";
        public const string OreFile = "Ore.png";
        public const string WoodFile = "Wood.png";
        public const string RingFile = "Ring.png";
        public const string DotFile = "Dot.png";

        private const int Cell = (int)RtsLayout.CellPixels;
        private const int UnitPixels = (int)RtsStage.UnitSpritePixels;

        public static string UnitFile(int side, UnitKind kind) => $"Unit{side}_{kind}.png";

        public static string BuildingFile(int side, BuildingKind kind) => $"Building{side}_{kind}.png";

        /// <summary>ユニットの種類の 8 × 8 の印（X が白）。作業員はつるはし、歩兵は剣、弓兵は弓、攻城は槌。</summary>
        private static readonly string[][] Glyphs =
        {
            new[] { ".XXXXX..", "X..X..X.", "...X....", "...X....", "...X....", "...X....", "...X....", "........" },
            new[] { "......X.", ".....X..", "....X...", ".X.X....", "..X.....", ".X.X....", "X.......", "........" },
            new[] { "..XX....", ".X..X...", "X....X..", "X..XXXXX", "X....X..", ".X..X...", "..XX....", "........" },
            new[] { "XXXX....", "XXXX....", "XXXXXXXX", "XXXX....", "XXXX....", "........", ".X...X..", "XXX.XXX." },
        };

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            created |= Write(TerrainFile, (int)RtsLayout.MapWidth, (int)RtsLayout.MapHeight, PaintTerrain);
            created |= Write(OreFile, Cell, Cell, PaintOre);
            created |= Write(WoodFile, Cell, Cell, PaintWood);
            created |= Write(RingFile, UnitPixels, UnitPixels, PaintRing);
            created |= Write(DotFile, 1, 1, t => t.SetPixel(0, 0, Color.white));
            for (var side = 0; side < 2; side++)
            {
                var color = RtsStage.SideColors[side];
                foreach (UnitKind k in Enum.GetValues(typeof(UnitKind)))
                {
                    var kind = k;
                    created |= Write(UnitFile(side, kind), UnitPixels, UnitPixels, tex => PaintUnit(tex, color, Glyphs[(int)kind]));
                }

                foreach (BuildingKind k in Enum.GetValues(typeof(BuildingKind)))
                {
                    var kind = k;
                    var size = GameRules.Default.Size(kind) * Cell;
                    created |= Write(BuildingFile(side, kind), size, size, tex => PaintBuilding(tex, color, kind));
                }
            }

            if (created) { AssetDatabase.Refresh(); }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ArtDir.TrimEnd('/') }))
            {
                Configure(AssetDatabase.GUIDToAssetPath(guid));
            }
        }

        private static bool Write(string file, int w, int h, Action<Texture2D> paint)
        {
            var path = ArtDir + file;
            if (File.Exists(path)) { return false; }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(new Color32[w * h]);
            paint(tex);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return true;
        }

        private static void Configure(string path)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) { return; }
            var dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, 1f)) { importer.spritePixelsPerUnit = 1f; dirty = true; }
            if (importer.filterMode != FilterMode.Bilinear) { importer.filterMode = FilterMode.Bilinear; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
            if (importer.maxTextureSize < 2048) { importer.maxTextureSize = 2048; dirty = true; }
            if (dirty) { importer.SaveAndReimport(); }
        }

        /// <summary>小さな模様の揺らぎ（4 × 4 ピクセルの塊ごと、4 段階。PNG を小さく保つ）。</summary>
        private static float Grain(int x, int y)
        {
            var h = ((x / 4) * 73856093) ^ ((y / 4) * 19349663);
            return ((h >> 3) & 3) * 0.018f;
        }

        private static void PaintTerrain(Texture2D t)
        {
            var map = MapData.Default;
            var grass = new Color(0.40f, 0.55f, 0.30f, 1f);
            var rock = new Color(0.43f, 0.41f, 0.38f, 1f);
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var cx = x / Cell;
                    var cy = y / Cell;
                    var lx = x % Cell;
                    var ly = y % Cell;
                    var g = Grain(x, y);
                    Color c;
                    if (map.IsRock(cx, cy))
                    {
                        // 岩：縁を暗く、上を明るく。
                        var edge = lx < 3 || ly < 3 || lx > Cell - 4 || ly > Cell - 4;
                        c = rock + new Color(g, g, g, 0f) + (ly > Cell - 10 ? new Color(0.06f, 0.06f, 0.06f, 0f) : Color.clear);
                        if (edge) { c *= 0.75f; }
                    }
                    else
                    {
                        c = grass + new Color(g * 0.6f, g, g * 0.4f, 0f);
                        if (lx == 0 || ly == 0) { c *= 0.93f; }
                    }

                    c.a = 1f;
                    t.SetPixel(x, y, c);
                }
            }
        }

        private static void PaintOre(Texture2D t)
        {
            Disc(t, Cell / 2f, Cell / 2f, Cell * 0.48f, new Color(0.30f, 0.28f, 0.30f, 1f));
            foreach (var (x, y, s) in new[] { (12f, 14f, 7f), (22f, 20f, 8f), (18f, 10f, 5f), (26f, 11f, 5f), (10f, 24f, 5f) })
            {
                Diamond(t, x, y, s, new Color(0.35f, 0.85f, 0.95f, 1f));
                Diamond(t, x - 1, y + 1, s * 0.45f, new Color(0.80f, 0.98f, 1f, 1f));
            }
        }

        private static void PaintWood(Texture2D t)
        {
            Rect(t, 16, 3, 20, 14, new Color(0.40f, 0.26f, 0.14f, 1f));
            Disc(t, 18f, 21f, 13f, new Color(0.14f, 0.38f, 0.16f, 1f));
            Disc(t, 15f, 24f, 7f, new Color(0.24f, 0.52f, 0.22f, 1f));
        }

        private static void PaintRing(Texture2D t)
        {
            var c = (UnitPixels - 1) / 2f;
            for (var y = 0; y < UnitPixels; y++)
            {
                for (var x = 0; x < UnitPixels; x++)
                {
                    var d = Mathf.Sqrt(((x - c) * (x - c)) + ((y - c) * (y - c)));
                    if (d <= c && d >= c - 2.2f) { t.SetPixel(x, y, Color.white); }
                }
            }
        }

        private static void PaintUnit(Texture2D t, Color side, string[] glyph)
        {
            var c = (UnitPixels - 1) / 2f;
            Disc(t, c, c, c, new Color(0.08f, 0.08f, 0.10f, 1f));
            Disc(t, c, c, c - 2f, side);
            Disc(t, c - 3f, c + 3f, c * 0.45f, Color.Lerp(side, Color.white, 0.25f));
            for (var gy = 0; gy < 8; gy++)
            {
                for (var gx = 0; gx < 8; gx++)
                {
                    if (glyph[gy][gx] != 'X') { continue; }
                    var px = 8 + (gx * 2);
                    var py = UnitPixels - 9 - (gy * 2);
                    Rect(t, px, py - 1, px + 1, py, Color.white);
                }
            }
        }

        private static void PaintBuilding(Texture2D t, Color side, BuildingKind kind)
        {
            var w = t.width;
            var stone = new Color(0.66f, 0.62f, 0.55f, 1f);
            var dark = new Color(0.12f, 0.11f, 0.10f, 1f);
            Rect(t, 2, 2, w - 3, w - 3, dark);
            Rect(t, 4, 4, w - 5, w - 5, stone);
            for (var y = 4; y < w - 4; y++)
            {
                for (var x = 4; x < w - 4; x++)
                {
                    if ((y % 9 == 0) || ((x + ((y / 9) % 2 * 6)) % 12 == 0)) { t.SetPixel(x, y, new Color(stone.r * 0.85f, stone.g * 0.85f, stone.b * 0.85f, 1f)); }
                }
            }

            var roof = Color.Lerp(side, Color.black, 0.15f);
            switch (kind)
            {
                case BuildingKind.Base:
                    Rect(t, 18, 18, w - 19, w - 19, roof);
                    Rect(t, 30, 30, w - 31, w - 31, Color.Lerp(side, Color.white, 0.3f));
                    foreach (var (x, y) in new[] { (4, 4), (w - 16, 4), (4, w - 16), (w - 16, w - 16) }) { Rect(t, x, y, x + 11, y + 11, roof); }
                    break;
                case BuildingKind.Barracks:
                    for (var i = 0; i < 4; i++) { Rect(t, 10, 12 + (i * 22), w - 11, 24 + (i * 22), i % 2 == 0 ? roof : Color.Lerp(roof, Color.white, 0.2f)); }
                    Rect(t, (w / 2) - 8, 4, (w / 2) + 7, 18, dark);
                    break;
                default:
                    Rect(t, 10, 10, (w / 2) - 3, (w / 2) - 3, new Color(0.55f, 0.38f, 0.20f, 1f));
                    Rect(t, (w / 2) + 2, 10, w - 11, (w / 2) - 3, new Color(0.55f, 0.38f, 0.20f, 1f));
                    Rect(t, 10, (w / 2) + 2, w - 11, w - 11, roof);
                    break;
            }
        }

        private static void Rect(Texture2D t, int x0, int y0, int x1, int y1, Color c)
        {
            for (var y = Mathf.Max(0, y0); y <= Mathf.Min(t.height - 1, y1); y++)
            {
                for (var x = Mathf.Max(0, x0); x <= Mathf.Min(t.width - 1, x1); x++) { t.SetPixel(x, y, c); }
            }
        }

        private static void Disc(Texture2D t, float cx, float cy, float r, Color c)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    if (((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) <= r * r) { t.SetPixel(x, y, c); }
                }
            }
        }

        private static void Diamond(Texture2D t, float cx, float cy, float r, Color c)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    if (Mathf.Abs(x - cx) + Mathf.Abs(y - cy) <= r) { t.SetPixel(x, y, c); }
                }
            }
        }
    }
}
