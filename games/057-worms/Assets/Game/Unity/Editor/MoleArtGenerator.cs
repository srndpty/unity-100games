#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// 空・水・2 色のモグラ・弾 3 種・照準・今の人物の印・爆発の閃光・ゲージの 1 ピクセルを PNG で作り、スプライト（1 単位 = 1 ピクセル）として取り込む。
    /// 既にある PNG は上書きしない（手で描き直した絵を残す）。地形は試合ごとにマスクから実行時に描く。
    /// </summary>
    public static class MoleArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";

        public const string SkyFile = "Sky.png";
        public const string WaterFile = "Water.png";
        public const string ShellFile = "Shell.png";
        public const string GrenadeFile = "Grenade.png";
        public const string DynamiteFile = "Dynamite.png";
        public const string CrosshairFile = "Crosshair.png";
        public const string MarkerFile = "Marker.png";
        public const string BlastFile = "Blast.png";
        public const string DotFile = "Dot.png";

        public static string MoleFile(int team) => $"Mole{team}.png";

        private static readonly Color32 Clear = new(0, 0, 0, 0);

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            created |= Write(SkyFile, 16, 64, PaintSky);
            created |= Write(WaterFile, 16, 16, PaintWater);
            for (var t = 0; t < MoleHud.TeamColors.Length; t++)
            {
                var team = t;
                created |= Write(MoleFile(team), 16, 16, tex => PaintMole(tex, MoleHud.TeamColors[team]));
            }

            created |= Write(ShellFile, 8, 4, PaintShell);
            created |= Write(GrenadeFile, 6, 6, PaintGrenade);
            created |= Write(DynamiteFile, 6, 8, PaintDynamite);
            created |= Write(CrosshairFile, 9, 9, PaintCrosshair);
            created |= Write(MarkerFile, 9, 7, PaintMarker);
            created |= Write(BlastFile, 64, 64, PaintBlast);
            created |= Write(DotFile, 1, 1, t => t.SetPixel(0, 0, Color.white));
            if (created) { AssetDatabase.Refresh(); }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ArtDir.TrimEnd('/') }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var smooth = path.EndsWith(SkyFile, StringComparison.Ordinal) || path.EndsWith(BlastFile, StringComparison.Ordinal);
                Configure(path, smooth);
            }
        }

        private static bool Write(string file, int w, int h, Action<Texture2D> paint)
        {
            var path = ArtDir + file;
            if (File.Exists(path)) { return false; }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color32[w * h];
            for (var i = 0; i < pixels.Length; i++) { pixels[i] = Clear; }
            tex.SetPixels32(pixels);
            paint(tex);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return true;
        }

        private static void Configure(string path, bool smooth)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) { return; }
            var dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, 1f)) { importer.spritePixelsPerUnit = 1f; dirty = true; }
            var filter = smooth ? FilterMode.Bilinear : FilterMode.Point;
            if (importer.filterMode != filter) { importer.filterMode = filter; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
            if (dirty) { importer.SaveAndReimport(); }
        }

        private static void PaintSky(Texture2D t)
        {
            for (var y = 0; y < t.height; y++)
            {
                var k = y / (float)(t.height - 1);
                var c = Color.Lerp(new Color(0.98f, 0.86f, 0.62f), new Color(0.42f, 0.64f, 0.90f), k);
                for (var x = 0; x < t.width; x++) { t.SetPixel(x, y, c); }
            }
        }

        private static void PaintWater(Texture2D t)
        {
            for (var y = 0; y < 16; y++)
            {
                for (var x = 0; x < 16; x++)
                {
                    var c = y >= 14 ? new Color(0.70f, 0.86f, 1f, 0.9f) : new Color(0.16f, 0.36f, 0.66f, 0.82f);
                    if (y < 14 && (x + (y * 3)) % 9 == 0) { c = new Color(0.24f, 0.46f, 0.78f, 0.82f); }
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>モグラ：茶色の丸い体・桃色の鼻と手・チームの色のヘルメット。右向き。</summary>
        private static void PaintMole(Texture2D t, Color team)
        {
            var body = new Color(0.42f, 0.30f, 0.22f, 1f);
            var light = new Color(0.58f, 0.44f, 0.32f, 1f);
            var pink = new Color(0.96f, 0.62f, 0.66f, 1f);
            for (var y = 0; y < 16; y++)
            {
                for (var x = 0; x < 16; x++)
                {
                    float dx = x - 7.5f, dy = y - 6.5f;
                    if ((dx * dx / 42f) + (dy * dy / 36f) <= 1f) { t.SetPixel(x, y, dy < -2f ? light : body); }
                }
            }

            for (var x = 3; x <= 12; x++)
            {
                for (var y = 11; y <= 13; y++) { t.SetPixel(x, y, team); }
            }

            for (var x = 5; x <= 10; x++) { t.SetPixel(x, 14, team); }
            t.SetPixel(10, 8, Color.black);
            t.SetPixel(14, 6, pink);
            t.SetPixel(13, 6, pink);
            t.SetPixel(12, 3, pink);
            t.SetPixel(13, 3, pink);
            t.SetPixel(3, 0, pink);
            t.SetPixel(4, 0, pink);
            t.SetPixel(10, 0, pink);
            t.SetPixel(11, 0, pink);
        }

        private static void PaintShell(Texture2D t)
        {
            var c = new Color(0.30f, 0.32f, 0.30f, 1f);
            for (var x = 0; x < 7; x++)
            {
                for (var y = 0; y < 4; y++) { t.SetPixel(x, y, c); }
            }

            t.SetPixel(7, 1, new Color(0.9f, 0.4f, 0.2f, 1f));
            t.SetPixel(7, 2, new Color(0.9f, 0.4f, 0.2f, 1f));
        }

        private static void PaintGrenade(Texture2D t)
        {
            for (var y = 0; y < 5; y++)
            {
                for (var x = 0; x < 6; x++)
                {
                    float dx = x - 2.5f, dy = y - 2f;
                    if ((dx * dx) + (dy * dy) <= 7f) { t.SetPixel(x, y, new Color(0.30f, 0.46f, 0.24f, 1f)); }
                }
            }

            t.SetPixel(3, 5, Color.gray);
        }

        private static void PaintDynamite(Texture2D t)
        {
            for (var y = 0; y < 6; y++)
            {
                for (var x = 1; x < 5; x++) { t.SetPixel(x, y, new Color(0.86f, 0.18f, 0.16f, 1f)); }
            }

            t.SetPixel(2, 6, Color.white);
            t.SetPixel(3, 7, new Color(1f, 0.8f, 0.2f, 1f));
        }

        private static void PaintCrosshair(Texture2D t)
        {
            var c = new Color(1f, 1f, 1f, 0.95f);
            for (var i = 0; i < 9; i++)
            {
                if (i == 4) { continue; }
                t.SetPixel(i, 4, c);
                t.SetPixel(4, i, c);
            }
        }

        private static void PaintMarker(Texture2D t)
        {
            for (var y = 0; y < 7; y++)
            {
                for (var x = 0; x < 9; x++)
                {
                    if (Math.Abs(x - 4) <= y * 4 / 6) { t.SetPixel(x, y, new Color(1f, 0.9f, 0.3f, 1f)); }
                }
            }
        }

        private static void PaintBlast(Texture2D t)
        {
            for (var y = 0; y < 64; y++)
            {
                for (var x = 0; x < 64; x++)
                {
                    float dx = x - 31.5f, dy = y - 31.5f;
                    var d = Mathf.Sqrt((dx * dx) + (dy * dy)) / 32f;
                    if (d <= 1f) { t.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(1.2f - d))); }
                }
            }
        }
    }
}
