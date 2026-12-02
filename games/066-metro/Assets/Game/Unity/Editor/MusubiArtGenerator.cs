#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// むすび線の絵を PNG で作ってスプライト（双線形補間）として取り込む：地面（紙の色と川、16 × 9 単位）、駅の形（白い面と濃い縁）、
    /// 乗客の形（白、描画で色を付ける）、列車（角の丸い箱、路線の色を付ける）。形は符号付き距離で縁を滑らかにする。既にある PNG は上書きしない。
    /// </summary>
    public static class MusubiArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string GroundFile = "Ground.png";
        public const string TrainFile = "Train.png";
        public const int GroundPpu = 50;
        public const int PiecePpu = 200;
        public const int RiderPpu = 130;

        private static readonly string[] ShapeNames = { "Circle", "Triangle", "Square" };
        private static readonly Color Paper = new(0.955f, 0.945f, 0.910f, 1f);
        private static readonly Color River = new(0.780f, 0.865f, 0.925f, 1f);
        private static readonly Color Ink = new(0.15f, 0.16f, 0.19f, 1f);

        public static string StationFile(int shape) => $"Station_{ShapeNames[shape]}.png";

        public static string RiderFile(int shape) => $"Rider_{ShapeNames[shape]}.png";

        [MenuItem("Game/Rebuild Musubi Art")]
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
            for (var k = 0; k < ShapeNames.Length; k++)
            {
                var shape = k;
                Write(StationFile(k), 124, 124, t => PaintShape(t, shape, outline: 0.16f));
                Write(RiderFile(k), 36, 36, t => PaintShape(t, shape, outline: 0f));
            }

            Write(TrainFile, 180, 90, PaintTrain);
            AssetDatabase.Refresh();
            Configure(ArtDir + GroundFile, Vector2.zero, GroundPpu);
            for (var k = 0; k < ShapeNames.Length; k++)
            {
                Configure(ArtDir + StationFile(k), new Vector2(0.5f, 0.5f), PiecePpu);
                Configure(ArtDir + RiderFile(k), new Vector2(0.5f, 0.5f), RiderPpu);
            }

            Configure(ArtDir + TrainFile, new Vector2(0.5f, 0.5f), PiecePpu);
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

        /// <summary>紙の色の地面に、左から右へゆるく曲がる川。</summary>
        private static void PaintGround(Texture2D t)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    // 地図の座標（1 単位 = 50 px）
                    var wx = (x + 0.5f) / GroundPpu;
                    var wy = (y + 0.5f) / GroundPpu;
                    var center = 4.45f + (0.55f * Mathf.Sin((wx * 0.42f) + 0.6f));
                    var d = (Mathf.Abs(wy - center) - 0.38f) * GroundPpu;
                    t.SetPixel(x, y, Color.Lerp(River, Paper, Mathf.Clamp01(0.5f + d)));
                }
            }
        }

        /// <summary>形（0 ○・1 △・2 □）を白で描く。<paramref name="outline"/> が正なら、その太さ（半径に対する割合）の濃い縁を付ける。</summary>
        private static void PaintShape(Texture2D t, int shape, float outline)
        {
            var half = t.width / 2f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var p = new Vector2(((x + 0.5f) / half) - 1f, ((y + 0.5f) / half) - 1f);
                    var d = Distance(shape, p) * half;
                    var alpha = Mathf.Clamp01(0.5f - d);
                    var inner = Mathf.Clamp01(0.5f - (d + (outline * half)));
                    var c = outline > 0f ? Color.Lerp(Ink, Color.white, inner) : Color.white;
                    c.a = alpha;
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>形の符号付き距離（内側が負、[-1, 1] の座標）。</summary>
        private static float Distance(int shape, Vector2 p) => shape switch
        {
            0 => p.magnitude - 0.86f,
            1 => Triangle(new Vector2(p.x, p.y + 0.16f), 0.92f),
            _ => RoundBox(p, 0.76f, 0.08f),
        };

        private static float RoundBox(Vector2 p, float half, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x) - half + radius, Mathf.Abs(p.y) - half + radius);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        /// <summary>上を向いた正三角形（重心が原点、辺の半分が <paramref name="r"/>）。</summary>
        private static float Triangle(Vector2 p, float r)
        {
            const float k = 1.7320508f;
            p.x = Mathf.Abs(p.x) - r;
            p.y += r / k;
            if (p.x + (k * p.y) > 0f) { p = new Vector2(p.x - (k * p.y), (-k * p.x) - p.y) / 2f; }
            p.x -= Mathf.Clamp(p.x, -2f * r, 0f);
            return -p.magnitude * Mathf.Sign(p.y);
        }

        /// <summary>角の丸い白い箱（列車。描画で路線の色を付ける）。</summary>
        private static void PaintTrain(Texture2D t)
        {
            var hx = t.width / 2f;
            var hy = t.height / 2f;
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var p = new Vector2(x + 0.5f - hx, y + 0.5f - hy);
                    var q = new Vector2(Mathf.Abs(p.x) - hx + 16f, Mathf.Abs(p.y) - hy + 16f);
                    var d = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - 14f;
                    var c = Color.white;
                    c.a = Mathf.Clamp01(0.5f - d);
                    t.SetPixel(x, y, c);
                }
            }
        }
    }
}
