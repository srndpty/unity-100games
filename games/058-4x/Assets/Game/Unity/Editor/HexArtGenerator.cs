#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// 地形 6 種と霧・強調の六角形、2 文明の部隊 6 種と都市、遺跡、1 ピクセルを PNG で作り、スプライト（1 単位 = 1 ピクセル）として取り込む。
    /// 既にある PNG は上書きしない（手で描き直した絵を残す）。
    /// </summary>
    public static class HexArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";

        public const int HexW = 77;
        public const int HexH = 88;

        public static readonly string[] TerrainFiles = { "Plains.png", "Grassland.png", "Forest.png", "Hills.png", "Mountain.png", "Water.png" };

        public const string FogFile = "Fog.png";
        public const string HighlightFile = "Highlight.png";
        public const string RuinFile = "Ruin.png";
        public const string DotFile = "Dot.png";

        public static string UnitFile(int civ, int kind) => $"Unit{civ}_{kind}.png";

        public static string CityFile(int civ) => $"City{civ}.png";

        /// <summary>部隊の種類（開拓者〜投石機）の 8 × 8 の絵（X が白）。</summary>
        private static readonly string[][] Glyphs =
        {
            new[] { "..X.....", "..XXXX..", "..XXXXX.", "..XXXX..", "..X.....", "..X.....", "..X.....", ".XXX...." },
            new[] { "....XX..", "...XXXX.", "...XXXX.", "....XX..", "...X....", "..X.....", ".X......", "X......." },
            new[] { "..XX....", ".X..X...", "X....X..", "X..XXXXX", "X....X..", ".X..X...", "..XX....", "........" },
            new[] { "...XX...", "..XXXX..", ".XXXXXX.", "XXX.XXX.", "....XXX.", "....XXX.", "...XXXX.", "..XXXXX." },
            new[] { ".......X", "......X.", ".....X..", "....X...", "X..X....", ".XX.....", ".XX.....", "X..X...." },
            new[] { "......XX", ".....XX.", "....X...", "...X....", "XXXXXXXX", ".X....X.", "XXX..XXX", ".X....X." },
        };

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            for (var t = 0; t < TerrainFiles.Length; t++)
            {
                var terrain = t;
                created |= Write(TerrainFiles[t], HexW, HexH, tex => PaintTerrain(tex, terrain));
            }

            created |= Write(FogFile, HexW, HexH, tex => FillHex(tex, new Color(0.07f, 0.07f, 0.09f, 1f), 0));
            created |= Write(HighlightFile, HexW, HexH, PaintHighlight);
            created |= Write(RuinFile, 30, 26, PaintRuin);
            created |= Write(DotFile, 1, 1, t => t.SetPixel(0, 0, Color.white));
            for (var civ = 0; civ < HexHud.CivColors.Length; civ++)
            {
                var c = civ;
                created |= Write(CityFile(civ), 60, 56, tex => PaintCity(tex, HexHud.CivColors[c]));
                for (var k = 0; k < Glyphs.Length; k++)
                {
                    var kind = k;
                    created |= Write(UnitFile(civ, kind), 44, 44, tex => PaintUnit(tex, HexHud.CivColors[c], Glyphs[kind]));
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
            var pixels = new Color32[w * h];
            tex.SetPixels32(pixels);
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
            if (dirty) { importer.SaveAndReimport(); }
        }

        /// <summary>とがった上の六角形の内側か（縁から <paramref name="inset"/> ピクセル内側まで）。</summary>
        private static bool InHex(int x, int y, float inset)
        {
            var dx = Mathf.Abs(x + 0.5f - (HexW / 2f));
            var dy = Mathf.Abs(y + 0.5f - (HexH / 2f));
            var half = (HexW / 2f) - inset;
            var s = (HexH / 2f) - inset;
            return dx <= half && dy <= s - (dx / Mathf.Sqrt(3f));
        }

        private static void FillHex(Texture2D t, Color c, int noise)
        {
            for (var y = 0; y < HexH; y++)
            {
                for (var x = 0; x < HexW; x++)
                {
                    if (!InHex(x, y, 1.2f)) { continue; }
                    var n = noise == 0 ? 0f : ((((x * 73856093) ^ (y * 19349663)) & 7) - 3.5f) * 0.006f * noise;
                    t.SetPixel(x, y, new Color(c.r + n, c.g + n, c.b + n, 1f));
                }
            }
        }

        private static void PaintTerrain(Texture2D t, int terrain)
        {
            Color[] bases =
            {
                new(0.80f, 0.73f, 0.44f), new(0.44f, 0.68f, 0.33f), new(0.27f, 0.50f, 0.25f),
                new(0.62f, 0.54f, 0.36f), new(0.55f, 0.55f, 0.58f), new(0.22f, 0.44f, 0.72f),
            };
            FillHex(t, bases[terrain], 2);
            switch (terrain)
            {
                case 2: // 森：木
                    foreach (var (cx, cy) in new[] { (24, 34), (52, 34), (38, 56), (38, 22) }) { Tree(t, cx, cy); }
                    break;
                case 3: // 丘：こぶ
                    Bump(t, 26, 36, 14, new Color(0.52f, 0.45f, 0.30f));
                    Bump(t, 50, 46, 16, new Color(0.50f, 0.43f, 0.28f));
                    break;
                case 4: // 山：白い頂
                    Peak(t, 38, 24, 26, 40);
                    break;
                case 5: // 海：波
                    for (var row = 0; row < 3; row++)
                    {
                        for (var x = 18; x < 60; x++)
                        {
                            var y = 30 + (row * 14) + (int)(2f * Mathf.Sin(x * 0.45f));
                            if (InHex(x, y, 2f)) { t.SetPixel(x, y, new Color(0.55f, 0.72f, 0.92f, 1f)); }
                        }
                    }

                    break;
                case 1: // 草原：草
                    for (var i = 0; i < 18; i++)
                    {
                        int x = 16 + ((i * 37) % 46), y = 18 + ((i * 53) % 52);
                        if (InHex(x, y, 3f)) { t.SetPixel(x, y, new Color(0.62f, 0.84f, 0.42f, 1f)); t.SetPixel(x, y + 1, new Color(0.62f, 0.84f, 0.42f, 1f)); }
                    }

                    break;
                default: // 平地：点
                    for (var i = 0; i < 16; i++)
                    {
                        int x = 14 + ((i * 41) % 50), y = 16 + ((i * 29) % 56);
                        if (InHex(x, y, 3f)) { t.SetPixel(x, y, new Color(0.66f, 0.60f, 0.34f, 1f)); }
                    }

                    break;
            }
        }

        private static void Tree(Texture2D t, int cx, int cy)
        {
            for (var dy = 0; dy < 14; dy++)
            {
                for (var dx = -dy / 2; dx <= dy / 2; dx++) { t.SetPixel(cx + dx, cy + 7 - dy + 4, new Color(0.14f, 0.34f, 0.14f, 1f)); }
            }

            for (var dy = 0; dy < 4; dy++) { t.SetPixel(cx, cy - dy, new Color(0.36f, 0.24f, 0.12f, 1f)); }
        }

        private static void Bump(Texture2D t, int cx, int cy, int r, Color c)
        {
            for (var y = cy; y < cy + r; y++)
            {
                for (var x = cx - r; x <= cx + r; x++)
                {
                    float dx = x - cx, dy = y - cy;
                    if ((dx * dx) + (dy * dy * 2.2f) <= r * r && InHex(x, y, 2f)) { t.SetPixel(x, y, c); }
                }
            }
        }

        private static void Peak(Texture2D t, int cx, int bottom, int half, int height)
        {
            for (var y = 0; y < height; y++)
            {
                var w = half * (height - y) / height;
                for (var x = cx - w; x <= cx + w; x++)
                {
                    var snow = y > height * 2 / 3;
                    t.SetPixel(x, bottom + y, snow ? new Color(0.95f, 0.96f, 0.98f, 1f) : new Color(0.40f, 0.40f, 0.44f, 1f));
                }
            }
        }

        private static void PaintHighlight(Texture2D t)
        {
            for (var y = 0; y < HexH; y++)
            {
                for (var x = 0; x < HexW; x++)
                {
                    if (!InHex(x, y, 1.2f)) { continue; }
                    var ring = !InHex(x, y, 5f);
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, ring ? 0.95f : 0.22f));
                }
            }
        }

        private static void PaintRuin(Texture2D t)
        {
            var stone = new Color(0.70f, 0.66f, 0.58f, 1f);
            var dark = new Color(0.36f, 0.32f, 0.28f, 1f);
            foreach (var (x0, h) in new[] { (3, 18), (11, 24), (19, 14) })
            {
                for (var x = x0; x < x0 + 7; x++)
                {
                    for (var y = 1; y < h; y++) { t.SetPixel(x, y, x == x0 || x == x0 + 6 || y == 1 ? dark : stone); }
                }
            }
        }

        private static void PaintCity(Texture2D t, Color civ)
        {
            var wall = new Color(0.86f, 0.82f, 0.74f, 1f);
            var dark = new Color(0.22f, 0.18f, 0.16f, 1f);
            for (var y = 4; y < 30; y++)
            {
                for (var x = 6; x < 54; x++) { t.SetPixel(x, y, x == 6 || x == 53 || y == 4 || y == 29 ? dark : wall); }
            }

            for (var k = 0; k < 6; k++)
            {
                for (var x = 6 + (k * 8); x < 10 + (k * 8); x++)
                {
                    for (var y = 30; y < 35; y++) { t.SetPixel(x, y, dark); }
                }
            }

            // 屋根（文明の色）
            for (var y = 0; y < 18; y++)
            {
                for (var x = 30 - (18 - y); x <= 30 + (18 - y); x++) { t.SetPixel(x, 35 + y, y == 0 ? dark : civ); }
            }

            for (var y = 6; y < 18; y++)
            {
                for (var x = 26; x < 34; x++) { t.SetPixel(x, y, dark); }
            }
        }

        private static void PaintUnit(Texture2D t, Color civ, string[] glyph)
        {
            var dark = new Color(0.10f, 0.08f, 0.08f, 1f);
            for (var y = 0; y < 44; y++)
            {
                for (var x = 0; x < 44; x++)
                {
                    float dx = x + 0.5f - 22f, dy = y + 0.5f - 22f;
                    var d = Mathf.Sqrt((dx * dx) + (dy * dy));
                    if (d <= 20f) { t.SetPixel(x, y, d >= 17.5f ? dark : civ); }
                }
            }

            for (var gy = 0; gy < 8; gy++)
            {
                for (var gx = 0; gx < 8; gx++)
                {
                    if (glyph[gy][gx] != 'X') { continue; }
                    for (var py = 0; py < 3; py++)
                    {
                        for (var px = 0; px < 3; px++) { t.SetPixel(10 + (gx * 3) + px, 33 - (gy * 3) - py, Color.white); }
                    }
                }
            }
        }
    }
}
