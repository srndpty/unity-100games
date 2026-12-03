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
    /// 間取り工房の絵を PNG で作って取り込む：地面（敷地の芝と 1 マスの目地を 1 マス 32 px で描いたスプライト）と、
    /// タイル帳（<see cref="MadoriAtlas"/> の割り付けで床・扉・窓・印・家具 20 種の絵を描いたテクスチャ）。形は符号付き距離で縁を滑らかにする。
    /// 家具の絵は正面を下に向けて描く（描画で向きの数だけ回す）。既にある PNG は上書きしない。
    /// </summary>
    public static class MadoriArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string GroundFile = "Ground.png";
        public const string AtlasFile = "Atlas.png";
        public const int GroundPpu = 32;

        private static readonly Color Grass = new(0.42f, 0.56f, 0.34f, 1f);
        private static readonly Color GrassDark = new(0.36f, 0.50f, 0.29f, 1f);
        private static readonly Color GridLine = new(0.50f, 0.64f, 0.42f, 1f);

        private static readonly Color Ink = new(0.16f, 0.14f, 0.13f, 1f);
        private static readonly Color Wood = new(0.78f, 0.60f, 0.40f, 1f);
        private static readonly Color WoodDark = new(0.62f, 0.45f, 0.28f, 1f);
        private static readonly Color TileLight = new(0.86f, 0.89f, 0.92f, 1f);
        private static readonly Color TileGrout = new(0.62f, 0.66f, 0.70f, 1f);
        private static readonly Color Tatami = new(0.78f, 0.80f, 0.52f, 1f);
        private static readonly Color TatamiDark = new(0.66f, 0.70f, 0.42f, 1f);
        private static readonly Color TatamiEdge = new(0.30f, 0.34f, 0.24f, 1f);
        private static readonly Color Linen = new(0.97f, 0.96f, 0.93f, 1f);
        private static readonly Color Blanket = new(0.36f, 0.50f, 0.80f, 1f);
        private static readonly Color Cushion = new(0.40f, 0.62f, 0.40f, 1f);
        private static readonly Color Screen = new(0.14f, 0.16f, 0.20f, 1f);
        private static readonly Color Metal = new(0.70f, 0.72f, 0.76f, 1f);
        private static readonly Color Fire = new(0.95f, 0.45f, 0.18f, 1f);
        private static readonly Color Water = new(0.50f, 0.76f, 0.96f, 1f);
        private static readonly Color Leaf = new(0.26f, 0.58f, 0.28f, 1f);
        private static readonly Color Pot = new(0.72f, 0.42f, 0.28f, 1f);
        private static readonly Color Lamp = new(1f, 0.90f, 0.52f, 1f);
        private static readonly Color Glass = new(0.70f, 0.88f, 1f, 1f);

        [MenuItem("Game/Rebuild Madori Art")]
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
            Write(GroundFile, Lot.Width * GroundPpu, Lot.Height * GroundPpu, PaintGround);
            Write(AtlasFile, MadoriAtlas.Size, MadoriAtlas.Size, PaintAtlas);
            AssetDatabase.Refresh();
            ConfigureSprite(ArtDir + GroundFile);
            ConfigureTexture(ArtDir + AtlasFile);
        }

        public static Sprite LoadGround()
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(ArtDir + GroundFile);
            return sprite != null ? sprite : throw new InvalidOperationException($"スプライトがありません: {ArtDir + GroundFile}");
        }

        public static Texture2D LoadAtlas()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtDir + AtlasFile);
            return tex != null ? tex : throw new InvalidOperationException($"テクスチャがありません: {ArtDir + AtlasFile}");
        }

        private static void Write(string file, int width, int height, Action<Texture2D> paint)
        {
            var path = ArtDir + file;
            if (File.Exists(path)) { return; }
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.SetPixels32(new Color32[width * height]);
            paint(tex);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static TextureImporter Importer(string path) =>
            AssetImporter.GetAtPath(path) as TextureImporter ?? throw new InvalidOperationException($"取り込めません: {path}");

        private static bool Common(TextureImporter importer)
        {
            var dirty = false;
            if (importer.filterMode != FilterMode.Bilinear) { importer.filterMode = FilterMode.Bilinear; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
            if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; dirty = true; }
            return dirty;
        }

        private static void ConfigureSprite(string path)
        {
            var importer = Importer(path);
            var dirty = Common(importer);
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, GroundPpu)) { importer.spritePixelsPerUnit = GroundPpu; dirty = true; }
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (settings.spriteAlignment != (int)SpriteAlignment.Custom || settings.spritePivot != Vector2.zero || settings.spriteMeshType != SpriteMeshType.FullRect)
            {
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                settings.spritePivot = Vector2.zero;
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                dirty = true;
            }

            if (dirty) { importer.SaveAndReimport(); }
        }

        private static void ConfigureTexture(string path)
        {
            var importer = Importer(path);
            var dirty = Common(importer);
            if (importer.textureType != TextureImporterType.Default) { importer.textureType = TextureImporterType.Default; dirty = true; }
            if (importer.npotScale != TextureImporterNPOTScale.None) { importer.npotScale = TextureImporterNPOTScale.None; dirty = true; }
            if (dirty) { importer.SaveAndReimport(); }
        }

        // ---- 地面 ----

        /// <summary>決まった値の擬似乱数（画素の座標から、0〜1）。</summary>
        private static float Noise(int x, int y, int salt)
        {
            var h = (uint)((x * 73856093) ^ (y * 19349663) ^ (salt * 83492791));
            h ^= h >> 13;
            h *= 0x5bd1e995;
            h ^= h >> 15;
            return (h & 0xFFFF) / 65535f;
        }

        private static void PaintGround(Texture2D t)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var lx = x % GroundPpu;
                    var ly = y % GroundPpu;
                    var c = Color.Lerp(Grass, GrassDark, Noise(x / 2, y / 2, 3) * 0.8f);
                    if (lx == 0 || ly == 0) { c = Color.Lerp(c, GridLine, 0.7f); }
                    c.a = 1f;
                    t.SetPixel(x, y, c);
                }
            }
        }

        // ---- タイル帳 ----

        private static void PaintAtlas(Texture2D t)
        {
            Tile(t, MadoriAtlas.Solid, _ => Color.white);
            Tile(t, MadoriAtlas.Frame, p => Alpha(Color.white, Mathf.Abs(Box(p, 0.88f)) - 0.08f));
            Tile(t, MadoriAtlas.FloorTile(FloorKind.Wood), PaintWood);
            Tile(t, MadoriAtlas.FloorTile(FloorKind.Tile), PaintTileFloor);
            Tile(t, MadoriAtlas.FloorTile(FloorKind.Tatami), PaintTatami);
            Tile(t, MadoriAtlas.Door, PaintDoor);
            Tile(t, MadoriAtlas.Window, PaintWindow);
            Tile(t, MadoriAtlas.Arrow, p => Alpha(Color.white, Triangle(p)));
            Tile(t, MadoriAtlas.Cross, p => Alpha(Color.white, Mathf.Min(Segment(p, new Vector2(-0.6f, -0.6f), new Vector2(0.6f, 0.6f), 0.16f), Segment(p, new Vector2(-0.6f, 0.6f), new Vector2(0.6f, -0.6f), 0.16f))));
            Tile(t, MadoriAtlas.Entrance, PaintEntrance);
            Tile(t, MadoriAtlas.Body, p => Alpha(Color.white, Rounded(p, new Vector2(0.94f, 0.94f), 0.22f)));
            Tile(t, MadoriAtlas.Wall, p => Color.Lerp(Color.white, new Color(0.82f, 0.82f, 0.82f, 1f), Noise((int)((p.x + 1f) * 16f), (int)((p.y + 1f) * 16f), 9) * 0.5f));
            Func<Vector2, Color>[] furniture =
            {
                PaintSingleBed, PaintDoubleBed, PaintChest, PaintDesk, PaintChair, PaintSofa, PaintLowTable, PaintDining, PaintDiningChair, PaintTv,
                PaintShelf, PaintStove, PaintFridge, PaintSink, PaintCounter, PaintToilet, PaintBath, PaintBasin, PaintPlant, PaintLamp,
            };
            for (var i = 0; i < furniture.Length; i++) { Tile(t, MadoriAtlas.FurnitureTile(i), furniture[i]); }
        }

        /// <summary>タイル 1 枚を [-1, 1] の座標の関数で描く（上が y の正）。</summary>
        private static void Tile(Texture2D t, int tile, Func<Vector2, Color> paint)
        {
            var o = MadoriAtlas.Origin(tile);
            const int n = MadoriAtlas.Tile;
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < n; x++)
                {
                    var p = new Vector2(((x + 0.5f) / n * 2f) - 1f, ((y + 0.5f) / n * 2f) - 1f);
                    t.SetPixel(o.x + x, o.y + y, paint(p));
                }
            }
        }

        private static float Soft(float d) => Mathf.Clamp01(0.5f - (d * MadoriAtlas.Tile / 2f));

        /// <summary>距離 <paramref name="d"/>（[-1, 1] の座標、内側が負）から縁を滑らかにした色。</summary>
        private static Color Alpha(Color c, float d)
        {
            c.a *= Soft(d);
            return c;
        }

        /// <summary>縁を濃く描いた形（内側 <paramref name="fill"/>、縁の太さ 0.06）。</summary>
        private static Color Outlined(Color fill, float d)
        {
            var c = Color.Lerp(Ink, fill, Soft(d + 0.06f));
            return Alpha(c, d);
        }

        /// <summary><paramref name="top"/> を <paramref name="under"/> の上に重ねる。</summary>
        private static Color Over(Color under, Color top)
        {
            var a = top.a + (under.a * (1f - top.a));
            if (a <= 0f) { return Color.clear; }
            var c = ((top * top.a) + (under * under.a * (1f - top.a))) / a;
            c.a = a;
            return c;
        }

        private static float Box(Vector2 p, float half) => Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y)) - half;

        private static float Rect2(Vector2 p, Vector2 center, Vector2 half) => Mathf.Max(Mathf.Abs(p.x - center.x) - half.x, Mathf.Abs(p.y - center.y) - half.y);

        private static float Rounded(Vector2 p, Vector2 half, float r)
        {
            var q = new Vector2(Mathf.Abs(p.x) - half.x + r, Mathf.Abs(p.y) - half.y + r);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - r;
        }

        private static float RoundedAt(Vector2 p, Vector2 center, Vector2 half, float r) => Rounded(p - center, half, r);

        private static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        private static float Ellipse(Vector2 p, Vector2 c, Vector2 r) => (((p - c) / r).magnitude - 1f) * Mathf.Min(r.x, r.y);

        /// <summary>線分 a–b からの距離から太さ <paramref name="w"/> を引いた値。</summary>
        private static float Segment(Vector2 p, Vector2 a, Vector2 b, float w)
        {
            var ab = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (p - (a + (ab * t))).magnitude - w;
        }

        /// <summary>下を向いた三角形（正面の矢印）。</summary>
        private static float Triangle(Vector2 p)
        {
            var d1 = Segment(p, new Vector2(-0.7f, 0.4f), new Vector2(0f, -0.5f), 0.14f);
            var d2 = Segment(p, new Vector2(0.7f, 0.4f), new Vector2(0f, -0.5f), 0.14f);
            return Mathf.Min(d1, d2);
        }

        // ---- 床・扉・窓 ----

        private static Color PaintWood(Vector2 p)
        {
            var row = Mathf.FloorToInt((p.y + 1f) * 3f);
            var shift = row % 2 == 0 ? 0f : 0.5f;
            var u = ((p.x + 1f) / 2f) + shift;
            var seam = Mathf.Abs(((p.y + 1f) * 3f) - Mathf.Round((p.y + 1f) * 3f)) < 0.06f || Mathf.Abs((u % 1f) - 0.5f) > 0.485f;
            var grain = Mathf.Sin((p.x * 9f) + (row * 1.7f)) * 0.04f;
            var c = seam ? WoodDark : Color.Lerp(Wood, WoodDark, 0.15f + grain + (Noise(row, 0, 5) * 0.2f));
            c.a = 1f;
            return c;
        }

        private static Color PaintTileFloor(Vector2 p)
        {
            var gx = Mathf.Abs(((p.x + 1f) * 1.5f) - Mathf.Round((p.x + 1f) * 1.5f));
            var gy = Mathf.Abs(((p.y + 1f) * 1.5f) - Mathf.Round((p.y + 1f) * 1.5f));
            return gx < 0.05f || gy < 0.05f ? TileGrout : TileLight;
        }

        private static Color PaintTatami(Vector2 p)
        {
            if (Mathf.Abs(p.x) > 0.9f || Mathf.Abs(p.y) > 0.9f) { return TatamiEdge; }
            var weave = Mathf.Sin(p.y * 60f) * 0.5f;
            return Color.Lerp(Tatami, TatamiDark, 0.3f + (weave * 0.3f));
        }

        private static Color PaintDoor(Vector2 p)
        {
            var c = Color.clear;
            c = Over(c, Alpha(new Color(1f, 1f, 1f, 0.5f), Mathf.Abs(Circle(p, new Vector2(-0.7f, -0.6f), 1.3f)) - 0.03f) * (p.x > -0.7f && p.y > -0.6f ? 1f : 0f));
            c = Over(c, Outlined(Wood, Rect2(p, new Vector2(-0.7f, 0.05f), new Vector2(0.1f, 0.65f))));
            c = Over(c, Outlined(new Color(0.3f, 0.3f, 0.3f, 1f), Rect2(p, new Vector2(0f, -0.72f), new Vector2(0.9f, 0.1f))));
            return c;
        }

        private static Color PaintWindow(Vector2 p)
        {
            var c = Outlined(Glass, Rect2(p, Vector2.zero, new Vector2(0.85f, 0.6f)));
            c = Over(c, Alpha(Ink, Mathf.Min(Segment(p, new Vector2(0f, -0.6f), new Vector2(0f, 0.6f), 0.04f), Segment(p, new Vector2(-0.85f, 0f), new Vector2(0.85f, 0f), 0.04f))));
            return c;
        }

        private static Color PaintEntrance(Vector2 p)
        {
            var roof = Mathf.Max(Segment(p, new Vector2(-0.8f, 0.1f), new Vector2(0f, 0.8f), 0.12f), -1f);
            roof = Mathf.Min(roof, Segment(p, new Vector2(0.8f, 0.1f), new Vector2(0f, 0.8f), 0.12f));
            var c = Outlined(Color.white, Rect2(p, new Vector2(0f, -0.35f), new Vector2(0.55f, 0.45f)));
            c = Over(c, Alpha(Color.white, roof));
            return c;
        }

        // ---- 家具（正面が下） ----

        private static Color PaintSingleBed(Vector2 p)
        {
            var c = Outlined(Blanket, RoundedAt(p, new Vector2(0f, -0.15f), new Vector2(0.6f, 0.65f), 0.1f));
            c = Over(c, Outlined(Linen, RoundedAt(p, new Vector2(0f, 0.6f), new Vector2(0.5f, 0.22f), 0.12f)));
            return Over(c, Alpha(Linen, Rect2(p, new Vector2(0f, 0.2f), new Vector2(0.6f, 0.08f))));
        }

        private static Color PaintDoubleBed(Vector2 p)
        {
            var c = Outlined(Blanket, RoundedAt(p, new Vector2(0f, -0.15f), new Vector2(0.85f, 0.65f), 0.1f));
            c = Over(c, Outlined(Linen, RoundedAt(p, new Vector2(-0.42f, 0.6f), new Vector2(0.34f, 0.2f), 0.1f)));
            c = Over(c, Outlined(Linen, RoundedAt(p, new Vector2(0.42f, 0.6f), new Vector2(0.34f, 0.2f), 0.1f)));
            return Over(c, Alpha(Linen, Rect2(p, new Vector2(0f, 0.2f), new Vector2(0.85f, 0.08f))));
        }

        private static Color PaintChest(Vector2 p)
        {
            var c = Outlined(Wood, Rect2(p, Vector2.zero, new Vector2(0.8f, 0.6f)));
            for (var i = -1; i <= 1; i++)
            {
                c = Over(c, Alpha(WoodDark, Segment(p, new Vector2(-0.7f, i * 0.38f), new Vector2(0.7f, i * 0.38f), 0.03f)));
                c = Over(c, Alpha(Ink, Circle(p, new Vector2(0f, (i * 0.38f) - 0.18f), 0.06f)));
            }

            return c;
        }

        private static Color PaintDesk(Vector2 p)
        {
            var c = Outlined(Wood, Rect2(p, new Vector2(0f, 0.1f), new Vector2(0.85f, 0.5f)));
            return Over(c, Outlined(Linen, Rect2(p, new Vector2(0.35f, 0.15f), new Vector2(0.25f, 0.2f))));
        }

        private static Color PaintChair(Vector2 p)
        {
            var c = Outlined(Wood, RoundedAt(p, new Vector2(0f, -0.1f), new Vector2(0.5f, 0.5f), 0.1f));
            return Over(c, Outlined(WoodDark, Rect2(p, new Vector2(0f, 0.55f), new Vector2(0.55f, 0.12f))));
        }

        private static Color PaintSofa(Vector2 p)
        {
            var c = Outlined(Cushion, RoundedAt(p, new Vector2(0f, 0.05f), new Vector2(0.9f, 0.6f), 0.18f));
            c = Over(c, Outlined(Color.Lerp(Cushion, Linen, 0.3f), RoundedAt(p, new Vector2(0f, -0.15f), new Vector2(0.62f, 0.35f), 0.1f)));
            return c;
        }

        private static Color PaintLowTable(Vector2 p) => Outlined(Wood, Ellipse(p, Vector2.zero, new Vector2(0.85f, 0.55f)));

        private static Color PaintDining(Vector2 p)
        {
            var c = Outlined(Wood, Rect2(p, Vector2.zero, new Vector2(0.85f, 0.85f)));
            for (var i = 0; i < 4; i++)
            {
                var at = new Vector2(i % 2 == 0 ? -0.42f : 0.42f, i < 2 ? -0.42f : 0.42f);
                c = Over(c, Outlined(Linen, Circle(p, at, 0.2f)));
            }

            return c;
        }

        private static Color PaintDiningChair(Vector2 p)
        {
            var c = Outlined(Wood, Circle(p, new Vector2(0f, -0.05f), 0.55f));
            return Over(c, Outlined(WoodDark, Rect2(p, new Vector2(0f, 0.6f), new Vector2(0.5f, 0.1f))));
        }

        private static Color PaintTv(Vector2 p)
        {
            var c = Outlined(Wood, Rect2(p, new Vector2(0f, 0.2f), new Vector2(0.9f, 0.4f)));
            return Over(c, Outlined(Screen, Rect2(p, new Vector2(0f, 0.25f), new Vector2(0.7f, 0.12f))));
        }

        private static Color PaintShelf(Vector2 p)
        {
            var c = Outlined(WoodDark, Rect2(p, new Vector2(0f, 0.25f), new Vector2(0.9f, 0.45f)));
            Color[] books = { Blanket, Fire, Cushion, Lamp, Linen, Blanket, Pot };
            for (var i = 0; i < books.Length; i++)
            {
                var x = -0.72f + (i * 0.24f);
                c = Over(c, Alpha(books[i], Rect2(p, new Vector2(x, 0.25f), new Vector2(0.09f, 0.33f))));
            }

            return c;
        }

        private static Color PaintStove(Vector2 p)
        {
            var c = Outlined(Metal, Rect2(p, Vector2.zero, new Vector2(0.85f, 0.85f)));
            c = Over(c, Alpha(Ink, Mathf.Abs(Circle(p, new Vector2(-0.38f, 0.2f), 0.28f)) - 0.06f));
            c = Over(c, Alpha(Ink, Mathf.Abs(Circle(p, new Vector2(0.38f, 0.2f), 0.28f)) - 0.06f));
            return Over(c, Alpha(Fire, Circle(p, new Vector2(0f, -0.6f), 0.12f)));
        }

        private static Color PaintFridge(Vector2 p)
        {
            var c = Outlined(Linen, Rect2(p, Vector2.zero, new Vector2(0.75f, 0.85f)));
            c = Over(c, Alpha(Metal, Segment(p, new Vector2(-0.75f, -0.2f), new Vector2(0.75f, -0.2f), 0.03f)));
            return Over(c, Alpha(Ink, Segment(p, new Vector2(0.5f, -0.75f), new Vector2(0.5f, -0.4f), 0.05f)));
        }

        private static Color PaintSink(Vector2 p)
        {
            var c = Outlined(Metal, Rect2(p, Vector2.zero, new Vector2(0.9f, 0.6f)));
            c = Over(c, Outlined(Water, RoundedAt(p, new Vector2(0f, -0.05f), new Vector2(0.5f, 0.35f), 0.12f)));
            return Over(c, Alpha(Ink, Segment(p, new Vector2(0f, 0.55f), new Vector2(0f, 0.3f), 0.06f)));
        }

        private static Color PaintCounter(Vector2 p)
        {
            var c = Outlined(Metal, Rect2(p, Vector2.zero, new Vector2(0.85f, 0.85f)));
            return Over(c, Outlined(Wood, RoundedAt(p, new Vector2(0f, -0.1f), new Vector2(0.5f, 0.35f), 0.08f)));
        }

        private static Color PaintToilet(Vector2 p)
        {
            var c = Outlined(Linen, Rect2(p, new Vector2(0f, 0.6f), new Vector2(0.55f, 0.22f)));
            c = Over(c, Outlined(Linen, Ellipse(p, new Vector2(0f, -0.15f), new Vector2(0.45f, 0.6f))));
            return Over(c, Alpha(Water, Ellipse(p, new Vector2(0f, -0.2f), new Vector2(0.25f, 0.38f))));
        }

        private static Color PaintBath(Vector2 p)
        {
            var c = Outlined(Linen, RoundedAt(p, Vector2.zero, new Vector2(0.9f, 0.6f), 0.3f));
            c = Over(c, Alpha(Water, RoundedAt(p, Vector2.zero, new Vector2(0.72f, 0.44f), 0.24f)));
            return Over(c, Alpha(Metal, Circle(p, new Vector2(0.72f, 0f), 0.08f)));
        }

        private static Color PaintBasin(Vector2 p)
        {
            var c = Outlined(Linen, RoundedAt(p, Vector2.zero, new Vector2(0.75f, 0.6f), 0.2f));
            c = Over(c, Outlined(Water, Ellipse(p, new Vector2(0f, -0.1f), new Vector2(0.45f, 0.32f))));
            return Over(c, Alpha(Metal, Segment(p, new Vector2(0f, 0.5f), new Vector2(0f, 0.28f), 0.06f)));
        }

        private static Color PaintPlant(Vector2 p)
        {
            var c = Outlined(Pot, Circle(p, Vector2.zero, 0.4f));
            for (var i = 0; i < 5; i++)
            {
                var a = i * Mathf.PI * 2f / 5f;
                var at = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.45f;
                c = Over(c, Outlined(Leaf, Ellipse(p, at, new Vector2(0.32f, 0.32f))));
            }

            return c;
        }

        private static Color PaintLamp(Vector2 p)
        {
            var c = Alpha(new Color(Lamp.r, Lamp.g, Lamp.b, 0.45f), Circle(p, Vector2.zero, 0.9f));
            return Over(c, Outlined(Lamp, Circle(p, Vector2.zero, 0.45f)));
        }
    }
}
