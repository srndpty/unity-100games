#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ころころ双六の絵を PNG で作ってスプライト（双線形補間）として取り込む：マスの板（白い角丸の正方形に縁の陰。描画で種類の色を付ける。土台とサイコロにも使う）、
    /// 駒（白い円に濃い縁）、輪（白い輪。「あなた」の印）。形は符号付き距離で縁を滑らかにする。既にある PNG は上書きしない。
    /// </summary>
    public static class KorokoroArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string TileFile = "Tile.png";
        public const string DiscFile = "Disc.png";
        public const string RingFile = "Ring.png";

        /// <summary>128 画素が 1 マス（ワールドの 1）。</summary>
        public const int Ppu = 128;

        private static readonly Color Rim = new(0.08f, 0.09f, 0.12f, 1f);

        [MenuItem("Game/Rebuild Korokoro Art")]
        public static void RebuildAll()
        {
            if (Directory.Exists(ArtDir))
            {
                foreach (var f in Directory.GetFiles(ArtDir, "*.png")) { File.Delete(f); }
            }

            AssetDatabase.Refresh();
            GenerateIfMissing();
        }

        /// <summary>足りない PNG を作り、全ての取り込み設定をそろえる。</summary>
        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            Write(TileFile, 128, PaintTile);
            Write(DiscFile, 64, PaintDisc);
            Write(RingFile, 96, PaintRing);
            AssetDatabase.Refresh();
            foreach (var f in new[] { TileFile, DiscFile, RingFile }) { Configure(ArtDir + f); }
        }

        public static Sprite Load(string file)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(ArtDir + file);
            return sprite != null ? sprite : throw new InvalidOperationException($"スプライトがありません: {ArtDir + file}");
        }

        private static void Write(string file, int size, Action<Texture2D> paint)
        {
            var path = ArtDir + file;
            if (File.Exists(path)) { return; }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            paint(tex);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static void Configure(string path)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) { throw new InvalidOperationException($"取り込めません: {path}"); }
            var dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, Ppu)) { importer.spritePixelsPerUnit = Ppu; dirty = true; }
            if (importer.filterMode != FilterMode.Bilinear) { importer.filterMode = FilterMode.Bilinear; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            var pivot = new Vector2(0.5f, 0.5f);
            if (settings.spriteAlignment != (int)SpriteAlignment.Custom || settings.spritePivot != pivot || settings.spriteMeshType != SpriteMeshType.FullRect)
            {
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                settings.spritePivot = pivot;
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                dirty = true;
            }

            if (dirty) { importer.SaveAndReimport(); }
        }

        // ---- 描く ----

        /// <summary>マスの板：白い角丸の正方形。縁は少し暗く、左上を明るくして板の厚みを見せる（色は描画で掛ける）。</summary>
        private static void PaintTile(Texture2D t)
        {
            var half = t.width / 2f;
            const float radius = 18f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var px = x + 0.5f - half;
                    var py = y + 0.5f - half;
                    var qx = Mathf.Abs(px) - (half - radius - 2f);
                    var qy = Mathf.Abs(py) - (half - radius - 2f);
                    var d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
                    var edge = Mathf.Clamp01(0.5f - (d + 7f));
                    var light = 0.88f + (0.12f * Mathf.Clamp01(0.5f + ((py - px) / (4f * half))));
                    var c = Color.Lerp(new Color(0.62f, 0.62f, 0.64f, 1f), new Color(light, light, light, 1f), edge);
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>駒：白い円に濃い縁。</summary>
        private static void PaintDisc(Texture2D t)
        {
            var half = t.width / 2f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var d = new Vector2(x + 0.5f - half, y + 0.5f - half).magnitude - (half - 2f);
                    var c = Color.Lerp(Rim, Color.white, Mathf.Clamp01(0.5f - (d + 5f)));
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>輪：白い帯（内側は透明）。</summary>
        private static void PaintRing(Texture2D t)
        {
            var half = t.width / 2f;
            const float band = 7f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var r = new Vector2(x + 0.5f - half, y + 0.5f - half).magnitude;
                    var d = Mathf.Abs(r - (half - 2f - band)) - band;
                    var c = Color.white;
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }
    }
}
