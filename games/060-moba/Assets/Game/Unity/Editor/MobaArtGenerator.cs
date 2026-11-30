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
    /// レーンの地形の 1 枚絵（半分の解像度）、2 陣営の英雄 2 種・ミニオン 2 種・建物 2 種、輪・弾・1 ピクセルを PNG で作り、
    /// スプライト（1 単位 = 1 ピクセル）として取り込む。既にある PNG は上書きしない（手で描き直した絵を残す）。
    /// </summary>
    public static class MobaArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";

        public const string TerrainFile = "Terrain.png";
        public const string RingFile = "Ring.png";
        public const string DotFile = "Dot.png";
        public const string ProjectileFile = "Projectile.png";

        private const int Actor = (int)MobaStage.ActorSpritePixels;
        private const int Structure = (int)MobaStage.StructureSpritePixels;
        private const int Ring = (int)MobaStage.RingPixels;

        /// <summary>地形の絵の 1 マスのピクセル（描くときに <see cref="MobaStage.TerrainScale"/> 倍）。</summary>
        private const int TerrainCell = (int)(MobaLayout.CellPixels / MobaStage.TerrainScale);

        public static string HeroFile(Team t, HeroKind k) => $"Hero{(int)t}_{k}.png";

        public static string MinionFile(Team t, MinionKind k) => $"Minion{(int)t}_{k}.png";

        public static string StructureFile(Team t, bool isBase) => $"Structure{(int)t}_{(isBase ? "Base" : "Tower")}.png";

        /// <summary>8 × 8 の印（X が白）。剣士は剣、術士は杖と星、近接は盾、遠隔は弓。</summary>
        private static readonly string[] _blade = { "......XX", ".....XXX", "....XXX.", "X..XXX..", ".XXXX...", "..XX....", ".X.XX...", "X...X..." };
        private static readonly string[] _mage = { "..X..X..", ".XXXXXX.", "..XXXX..", ".X.XX.X.", "...XX...", "...XX...", "...XX...", "...XX..." };
        private static readonly string[] _melee = { "XXXXXXXX", "X......X", "X..XX..X", "X.XXXX.X", "X..XX..X", ".X....X.", "..X..X..", "...XX..." };
        private static readonly string[] _ranged = { "..XX....", ".X..X...", "X....X..", "X..XXXXX", "X....X..", ".X..X...", "..XX....", "........" };

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            created |= Write(TerrainFile, Lane.WidthCells * TerrainCell, Lane.HeightCells * TerrainCell, PaintTerrain);
            created |= Write(RingFile, Ring, Ring, PaintRing);
            created |= Write(DotFile, 1, 1, t => t.SetPixel(0, 0, Color.white));
            created |= Write(ProjectileFile, 24, 24, PaintProjectile);
            foreach (Team team in Enum.GetValues(typeof(Team)))
            {
                var color = MobaStage.TeamColors[(int)team];
                var t = team;
                created |= Write(HeroFile(t, HeroKind.Blade), Actor, Actor, tex => PaintActor(tex, color, _blade, true));
                created |= Write(HeroFile(t, HeroKind.Mage), Actor, Actor, tex => PaintActor(tex, color, _mage, true));
                created |= Write(MinionFile(t, MinionKind.Melee), Actor, Actor, tex => PaintActor(tex, color, _melee, false));
                created |= Write(MinionFile(t, MinionKind.Ranged), Actor, Actor, tex => PaintActor(tex, color, _ranged, false));
                created |= Write(StructureFile(t, true), Structure, Structure, tex => PaintBase(tex, color));
                created |= Write(StructureFile(t, false), Structure, Structure, tex => PaintTower(tex, color));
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
            if (importer.maxTextureSize < 4096) { importer.maxTextureSize = 4096; dirty = true; }
            if (dirty) { importer.SaveAndReimport(); }
        }

        /// <summary>小さな模様の揺らぎ（4 × 4 ピクセルの塊ごと、4 段階。PNG を小さく保つ）。</summary>
        private static float Grain(int x, int y)
        {
            var h = ((x / 4) * 73856093) ^ ((y / 4) * 19349663);
            return ((h >> 3) & 3) * 0.007f;
        }

        private static void PaintTerrain(Texture2D t)
        {
            var grass = new Color(0.30f, 0.46f, 0.26f, 1f);
            var path = new Color(0.55f, 0.47f, 0.33f, 1f);
            var wall = new Color(0.25f, 0.24f, 0.26f, 1f);
            float cell = TerrainCell;
            var center = Lane.HeightCells / 2f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var cx = x / cell;
                    var cy = y / cell;
                    var g = Grain(x, y);
                    Color c;
                    var edge = Mathf.Min(cy, Lane.HeightCells - cy);
                    if (edge < 0.3f) { c = wall + new Color(g, g, g, 0f); }
                    else
                    {
                        // レーンの中心の道（幅 3 マス、縁は草と混ぜる）。
                        var d = Mathf.Abs(cy - center);
                        var k = Mathf.Clamp01((1.8f - d) / 0.4f);
                        c = Color.Lerp(grass, path, k) + new Color(g * 0.6f, g, g * 0.4f, 0f);
                        if (edge < 0.45f) { c *= 0.8f; }
                    }

                    // 泉（基地の後ろ）。陣営の色を薄く混ぜる。
                    foreach (Team team in Enum.GetValues(typeof(Team)))
                    {
                        var f = Lane.FountainCenter(team);
                        var fx = (f.X / (float)Lane.Cell) - cx;
                        var fy = (f.Y / (float)Lane.Cell) - cy;
                        var r = GameRules.Default.FountainRadius / (float)Lane.Cell;
                        var dist = Mathf.Sqrt((fx * fx) + (fy * fy));
                        if (dist <= r) { c = Color.Lerp(c, MobaStage.TeamColors[(int)team], dist > r - 0.12f ? 0.75f : 0.28f); }
                    }

                    c.a = 1f;
                    t.SetPixel(x, y, c);
                }
            }
        }

        private static void PaintRing(Texture2D t)
        {
            var c = (Ring - 1) / 2f;
            for (var y = 0; y < Ring; y++)
            {
                for (var x = 0; x < Ring; x++)
                {
                    var d = Mathf.Sqrt(((x - c) * (x - c)) + ((y - c) * (y - c)));
                    if (d <= c && d >= c - 4f) { t.SetPixel(x, y, Color.white); }
                }
            }
        }

        private static void PaintProjectile(Texture2D t)
        {
            Disc(t, 11.5f, 11.5f, 11.5f, new Color(1f, 1f, 1f, 0.35f));
            Disc(t, 11.5f, 11.5f, 7f, Color.white);
        }

        private static void PaintActor(Texture2D t, Color team, string[] glyph, bool hero)
        {
            var c = (Actor - 1) / 2f;
            var r = hero ? c : c * 0.82f;
            Disc(t, c, c, r, new Color(0.08f, 0.08f, 0.10f, 1f));
            Disc(t, c, c, r - 3f, hero ? team : Color.Lerp(team, Color.black, 0.25f));
            Disc(t, c - 6f, c + 6f, r * 0.42f, Color.Lerp(team, Color.white, 0.25f));
            if (hero) { Ring2(t, c, c, r - 3f, 2.5f, new Color(1f, 0.9f, 0.5f, 1f)); }
            var cellSize = hero ? 4 : 3;
            var origin = c - (4 * cellSize);
            for (var gy = 0; gy < 8; gy++)
            {
                for (var gx = 0; gx < 8; gx++)
                {
                    if (glyph[gy][gx] != 'X') { continue; }
                    var px = Mathf.RoundToInt(origin + (gx * cellSize));
                    var py = Mathf.RoundToInt(origin + ((7 - gy) * cellSize));
                    Rect(t, px, py, px + cellSize - 1, py + cellSize - 1, Color.white);
                }
            }
        }

        private static void PaintBase(Texture2D t, Color team)
        {
            var c = (Structure - 1) / 2f;
            Disc(t, c, c, c, new Color(0.10f, 0.10f, 0.12f, 1f));
            Disc(t, c, c, c - 4f, new Color(0.62f, 0.60f, 0.56f, 1f));
            for (var i = 0; i < 6; i++)
            {
                var a = i * Mathf.PI / 3f;
                Disc(t, c + (Mathf.Cos(a) * (c - 16f)), c + (Mathf.Sin(a) * (c - 16f)), 11f, Color.Lerp(team, Color.black, 0.2f));
            }

            Disc(t, c, c, c * 0.48f, Color.Lerp(team, Color.black, 0.15f));
            Diamond(t, c, c, c * 0.32f, Color.Lerp(team, Color.white, 0.55f));
        }

        private static void PaintTower(Texture2D t, Color team)
        {
            var c = (Structure - 1) / 2f;
            Disc(t, c, c, c, new Color(0.10f, 0.10f, 0.12f, 1f));
            Disc(t, c, c, c - 5f, new Color(0.55f, 0.54f, 0.52f, 1f));
            for (var i = 0; i < 8; i++)
            {
                var a = (i + 0.5f) * Mathf.PI / 4f;
                Rect(t, Mathf.RoundToInt(c + (Mathf.Cos(a) * (c - 14f))) - 6, Mathf.RoundToInt(c + (Mathf.Sin(a) * (c - 14f))) - 6, Mathf.RoundToInt(c + (Mathf.Cos(a) * (c - 14f))) + 6, Mathf.RoundToInt(c + (Mathf.Sin(a) * (c - 14f))) + 6, new Color(0.40f, 0.39f, 0.38f, 1f));
            }

            Disc(t, c, c, c * 0.42f, Color.Lerp(team, Color.black, 0.1f));
            Disc(t, c, c, c * 0.18f, Color.Lerp(team, Color.white, 0.6f));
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

        private static void Ring2(Texture2D t, float cx, float cy, float r, float width, Color c)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var d = Mathf.Sqrt(((x - cx) * (x - cx)) + ((y - cy) * (y - cy)));
                    if (d <= r && d >= r - width) { t.SetPixel(x, y, c); }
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
