#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// たんせん指令の絵を PNG で作ってスプライト（双線形補間）として取り込む：矢印（東向きの白い三角。単線の向き・列車の先頭・信号の灯に使い、西向きは flipX）、
    /// 信号の台座（濃い角丸の板に明るい縁）、行き先の印（白い◆に濃い縁、描画で色を付ける）。形は符号付き距離で縁を滑らかにする。既にある PNG は上書きしない。
    /// </summary>
    public static class TansenArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string ArrowFile = "Arrow.png";
        public const string PlateFile = "Plate.png";
        public const string MarkerFile = "Marker.png";
        public const int Ppu = 400;

        private static readonly Color Rim = new(0.10f, 0.11f, 0.14f, 1f);

        [MenuItem("Game/Rebuild Tansen Art")]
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
            Write(ArrowFile, 64, 56, PaintArrow);
            Write(PlateFile, 96, 72, PaintPlate);
            Write(MarkerFile, 112, 112, PaintMarker);
            AssetDatabase.Refresh();
            foreach (var f in new[] { ArrowFile, PlateFile, MarkerFile }) { Configure(ArtDir + f); }
        }

        public static Sprite Load(string file)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(ArtDir + file);
            return sprite != null ? sprite : throw new InvalidOperationException($"スプライトがありません: {ArtDir + file}");
        }

        private static void Write(string file, int width, int height, Action<Texture2D> paint)
        {
            var path = ArtDir + file;
            if (File.Exists(path)) { return; }
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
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

        /// <summary>信号の台座：濃い角丸の板に明るい縁（色は掛けない）。</summary>
        private static void PaintPlate(Texture2D t)
        {
            var half = new Vector2(t.width / 2f, t.height / 2f);
            const float radius = 14f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var q = new Vector2(Mathf.Abs(x + 0.5f - half.x), Mathf.Abs(y + 0.5f - half.y)) - (half - new Vector2(radius + 2f, radius + 2f));
                    var d = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
                    var c = Color.Lerp(new Color(0.55f, 0.60f, 0.68f, 1f), new Color(0.06f, 0.07f, 0.09f, 1f), Mathf.Clamp01(0.5f - (d + 4f)));
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>行き先の印：白い◆に濃い縁。</summary>
        private static void PaintMarker(Texture2D t)
        {
            var half = t.width / 2f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    // ◆ の符号付き距離（L1 ノルムを辺の法線の長さで割る）
                    var d = ((Mathf.Abs(x + 0.5f - half) + Mathf.Abs(y + 0.5f - half)) - (half - 3f)) / Mathf.Sqrt(2f);
                    var c = Color.Lerp(Rim, Color.white, Mathf.Clamp01(0.5f - (d + 6f)));
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>東向きの白い三角に濃い縁。</summary>
        private static void PaintArrow(Texture2D t)
        {
            var a = new Vector2(4f, 4f);
            var b = new Vector2(4f, t.height - 4f);
            var c0 = new Vector2(t.width - 4f, t.height / 2f);
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var d = Mathf.Max(Edge(p, a, b), Mathf.Max(Edge(p, b, c0), Edge(p, c0, a)));
                    var c = Color.Lerp(Rim, Color.white, Mathf.Clamp01(0.5f - (d + 4f)));
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>辺 a → b の外側（時計回りの三角で左側）への符号付き距離（内側が負）。</summary>
        private static float Edge(Vector2 p, Vector2 a, Vector2 b)
        {
            var e = b - a;
            var n = new Vector2(-e.y, e.x).normalized;
            return Vector2.Dot(p - a, n);
        }
    }
}
