#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// はこびルートの絵を PNG で作ってスプライト（双線形補間）として取り込む：地面（紙の色・川・緑地、16 × 9 単位）、倉庫（四角）、配送先（丸）、
    /// 通行止めの印（×）、トラック（角の丸い箱、車両の色を付ける）、荷物（小さな箱、色を付ける）。形は符号付き距離で縁を滑らかにする。既にある PNG は上書きしない。
    /// </summary>
    public static class HakobiArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string GroundFile = "Ground.png";
        public const string DepotFile = "Depot.png";
        public const string CustomerFile = "Customer.png";
        public const string ClosureFile = "Closure.png";
        public const string TruckFile = "Truck.png";
        public const string ParcelFile = "Parcel.png";
        public const int GroundPpu = 50;
        public const int PiecePpu = 200;

        private static readonly Color Paper = new(0.950f, 0.940f, 0.905f, 1f);
        private static readonly Color Park = new(0.860f, 0.915f, 0.820f, 1f);
        private static readonly Color River = new(0.780f, 0.865f, 0.925f, 1f);
        private static readonly Color Ink = new(0.15f, 0.16f, 0.19f, 1f);
        private static readonly Color DepotFill = new(0.98f, 0.86f, 0.52f, 1f);
        private static readonly Color CustomerFill = new(1f, 1f, 1f, 1f);
        private static readonly Color Stop = new(0.86f, 0.22f, 0.20f, 1f);

        [MenuItem("Game/Rebuild Hakobi Art")]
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
            Write(GroundFile, 800, 450, PaintGround);
            Write(DepotFile, 96, 96, t => PaintBadge(t, square: true, DepotFill));
            Write(CustomerFile, 80, 80, t => PaintBadge(t, square: false, CustomerFill));
            Write(ClosureFile, 64, 64, PaintCross);
            Write(TruckFile, 96, 56, t => PaintBox(t, 12f));
            Write(ParcelFile, 32, 32, t => PaintBox(t, 4f));
            AssetDatabase.Refresh();
            Configure(ArtDir + GroundFile, Vector2.zero, GroundPpu);
            foreach (var f in new[] { DepotFile, CustomerFile, ClosureFile, TruckFile, ParcelFile }) { Configure(ArtDir + f, new Vector2(0.5f, 0.5f), PiecePpu); }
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

        private static void Configure(string path, Vector2 pivot, int ppu)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) { throw new InvalidOperationException($"取り込めません: {path}"); }
            var dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, ppu)) { importer.spritePixelsPerUnit = ppu; dirty = true; }
            if (importer.filterMode != FilterMode.Bilinear) { importer.filterMode = FilterMode.Bilinear; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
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

        /// <summary>紙の色の地面に、緑地の丸と、左上から右下へゆるく曲がる川。</summary>
        private static void PaintGround(Texture2D t)
        {
            var parks = new[] { new Vector3(3.2f, 6.4f, 1.1f), new Vector3(11.0f, 2.2f, 1.3f), new Vector3(14.6f, 5.6f, 0.9f), new Vector3(6.2f, 2.0f, 0.8f) };
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var wx = (x + 0.5f) / GroundPpu;
                    var wy = (y + 0.5f) / GroundPpu;
                    var c = Paper;
                    foreach (var p in parks)
                    {
                        var d = (new Vector2(wx - p.x, wy - p.y).magnitude - p.z) * GroundPpu;
                        c = Color.Lerp(Park, c, Mathf.Clamp01(0.5f + d));
                    }

                    var center = 6.2f - (0.32f * wx) + (0.4f * Mathf.Sin(wx * 0.7f));
                    var r = (Mathf.Abs(wy - center) - 0.26f) * GroundPpu;
                    t.SetPixel(x, y, Color.Lerp(River, c, Mathf.Clamp01(0.5f + r)));
                }
            }
        }

        /// <summary>濃い縁の付いた四角（倉庫）か丸（配送先）。</summary>
        private static void PaintBadge(Texture2D t, bool square, Color fill)
        {
            var half = t.width / 2f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var p = new Vector2(((x + 0.5f) / half) - 1f, ((y + 0.5f) / half) - 1f);
                    var d = (square ? RoundBox(p, 0.86f, 0.14f) : p.magnitude - 0.86f) * half;
                    var inner = Mathf.Clamp01(0.5f - (d + (0.16f * half)));
                    var c = Color.Lerp(Ink, fill, inner);
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>赤い ×（通行止め）。</summary>
        private static void PaintCross(Texture2D t)
        {
            var half = t.width / 2f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var p = new Vector2(((x + 0.5f) / half) - 1f, ((y + 0.5f) / half) - 1f);
                    var a = Mathf.Abs(p.x - p.y) / 1.4142f;
                    var b = Mathf.Abs(p.x + p.y) / 1.4142f;
                    var d = (Mathf.Min(a, b) - 0.14f) * half;
                    if (p.magnitude > 0.8f) { d = Mathf.Max(d, (p.magnitude - 0.8f) * half); }
                    var c = Stop;
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>角の丸い白い箱（描画で色を付ける）。縁を少し濃くする。</summary>
        private static void PaintBox(Texture2D t, float radius)
        {
            var hx = t.width / 2f;
            var hy = t.height / 2f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var p = new Vector2(x + 0.5f - hx, y + 0.5f - hy);
                    var q = new Vector2(Mathf.Abs(p.x) - hx + radius + 1f, Mathf.Abs(p.y) - hy + radius + 1f);
                    var d = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
                    var c = Color.Lerp(new Color(0.55f, 0.55f, 0.55f, 1f), Color.white, Mathf.Clamp01(-d - 2f));
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }

        private static float RoundBox(Vector2 p, float half, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x) - half + radius, Mathf.Abs(p.y) - half + radius);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }
    }
}
