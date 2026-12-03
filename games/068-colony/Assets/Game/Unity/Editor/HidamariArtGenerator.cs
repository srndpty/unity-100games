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
    /// ひだまり開拓地の絵を PNG で作って取り込む：地面（既定の地図の草地・肥沃な土・岩・水を 1 マス 32 px で描いたスプライト）と、
    /// タイル帳（<see cref="HidamariAtlas"/> の割り付けで木・作物・物・住民・設備・印を描いたテクスチャ）。形は符号付き距離で縁を滑らかにする。
    /// 住民と印の一部は白で描き、描画で色を掛ける。既にある PNG は上書きしない。
    /// </summary>
    public static class HidamariArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string GroundFile = "Ground.png";
        public const string AtlasFile = "Atlas.png";
        public const int GroundPpu = 32;

        private static readonly Color Grass = new(0.42f, 0.62f, 0.32f, 1f);
        private static readonly Color GrassDark = new(0.34f, 0.53f, 0.27f, 1f);
        private static readonly Color Soil = new(0.40f, 0.27f, 0.17f, 1f);
        private static readonly Color SoilDark = new(0.30f, 0.20f, 0.12f, 1f);
        private static readonly Color Rock = new(0.46f, 0.46f, 0.48f, 1f);
        private static readonly Color RockLight = new(0.62f, 0.62f, 0.64f, 1f);
        private static readonly Color Water = new(0.22f, 0.44f, 0.70f, 1f);
        private static readonly Color WaterLight = new(0.48f, 0.68f, 0.90f, 1f);

        private static readonly Color Ink = new(0.12f, 0.10f, 0.08f, 1f);
        private static readonly Color Wood = new(0.66f, 0.44f, 0.24f, 1f);
        private static readonly Color WoodDark = new(0.46f, 0.30f, 0.16f, 1f);
        private static readonly Color Leaf = new(0.22f, 0.50f, 0.22f, 1f);
        private static readonly Color LeafLight = new(0.38f, 0.68f, 0.30f, 1f);
        private static readonly Color Gold = new(0.96f, 0.80f, 0.30f, 1f);
        private static readonly Color Flame = new(1f, 0.62f, 0.18f, 1f);

        [MenuItem("Game/Rebuild Hidamari Art")]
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
            var map = ColonyRules.Default.Map;
            Write(GroundFile, map.Width * GroundPpu, map.Height * GroundPpu, t => PaintGround(t, map));
            Write(AtlasFile, HidamariAtlas.Size, HidamariAtlas.Size, PaintAtlas);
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
            var clear = new Color32[width * height];
            tex.SetPixels32(clear);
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

        private static void PaintGround(Texture2D t, ColonyMap map)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var cx = x / GroundPpu;
                    var cy = y / GroundPpu;
                    var lx = x % GroundPpu;
                    var ly = y % GroundPpu;
                    var n = Noise(x, y, 1);
                    var c = map.GroundAt(map.CellOf(cx, cy)) switch
                    {
                        Ground.Soil => ly % 8 < 2 ? SoilDark : Color.Lerp(Soil, SoilDark, n * 0.5f),
                        Ground.Rock => Color.Lerp(Rock, RockLight, Noise(x / 4, y / 4, 2) * 0.8f),
                        Ground.Water => Mathf.Sin((x * 0.35f) + (Mathf.Sin(y * 0.2f) * 2f)) > 0.92f ? WaterLight : Color.Lerp(Water, Water * 0.9f, n),
                        _ => n > 0.93f ? Color.Lerp(Grass, LeafLight, 0.6f) : Color.Lerp(Grass, GrassDark, Noise(x / 3, y / 3, 3) * 0.7f),
                    };
                    if ((lx == 0 || ly == 0) && map.GroundAt(map.CellOf(cx, cy)) is Ground.Grass or Ground.Soil) { c = Color.Lerp(c, Ink, 0.08f); }
                    c.a = 1f;
                    t.SetPixel(x, y, c);
                }
            }
        }

        // ---- タイル帳 ----

        private static void PaintAtlas(Texture2D t)
        {
            Tile(t, HidamariAtlas.Solid, _ => Color.white);
            Tile(t, HidamariAtlas.Frame, p => Alpha(Color.white, Mathf.Abs(Box(p, 0.92f)) - 0.06f));
            Tile(t, HidamariAtlas.Dot, p => Alpha(Color.white, p.magnitude - 0.8f));
            Tile(t, HidamariAtlas.Tree, PaintTree);
            Tile(t, HidamariAtlas.ChopMark, PaintChopMark);
            Tile(t, HidamariAtlas.Colonist, PaintColonist);
            Tile(t, HidamariAtlas.Sleep, PaintSleep);
            Tile(t, HidamariAtlas.Ring, p => Alpha(Color.white, Mathf.Abs(p.magnitude - 0.86f) - 0.07f));
            Tile(t, HidamariAtlas.ItemTile(ItemKind.Wood), PaintWood);
            Tile(t, HidamariAtlas.ItemTile(ItemKind.Crop), PaintCrop);
            Tile(t, HidamariAtlas.ItemTile(ItemKind.Meal), PaintMeal);
            Tile(t, HidamariAtlas.Sprout, p => Plant(p, 0.35f, false));
            Tile(t, HidamariAtlas.Growing, p => Plant(p, 0.65f, false));
            Tile(t, HidamariAtlas.Ripe, p => Plant(p, 0.80f, true));
            Tile(t, HidamariAtlas.Alert, PaintAlert);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Bed), PaintBed);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Stove), PaintStove);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Shelf), PaintShelf);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Stockpile), PaintStockpile);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Field), PaintField);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Wall), PaintWall);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Door), PaintDoor);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Torch), PaintTorch);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Table), PaintTable);
            Tile(t, HidamariAtlas.StructureTile(StructureKind.Floor), PaintFloor);
            Tile(t, HidamariAtlas.Blueprint, PaintBlueprint);
            Tile(t, HidamariAtlas.Glow, p => new Color(1f, 1f, 1f, Mathf.Clamp01(1f - p.magnitude)));
        }

        /// <summary>タイル 1 枚を [-1, 1] の座標の関数で描く（上が y の正）。</summary>
        private static void Tile(Texture2D t, int tile, Func<Vector2, Color> paint)
        {
            var o = HidamariAtlas.Origin(tile);
            const int n = HidamariAtlas.Tile;
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < n; x++)
                {
                    var p = new Vector2(((x + 0.5f) / n * 2f) - 1f, ((y + 0.5f) / n * 2f) - 1f);
                    t.SetPixel(o.x + x, o.y + y, paint(p));
                }
            }
        }

        private static float Soft(float d) => Mathf.Clamp01(0.5f - (d * HidamariAtlas.Tile / 2f));

        /// <summary>距離 <paramref name="d"/>（[-1, 1] の座標、内側が負）から縁を滑らかにした色。</summary>
        private static Color Alpha(Color c, float d)
        {
            c.a *= Soft(d);
            return c;
        }

        /// <summary>縁を濃く描いた形（内側 <paramref name="fill"/>、縁の太さ 0.08）。</summary>
        private static Color Outlined(Color fill, float d)
        {
            var c = Color.Lerp(Ink, fill, Soft(d + 0.08f));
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

        private static float RoundBox(Vector2 p, float half, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x) - half + radius, Mathf.Abs(p.y) - half + radius);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        private static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        /// <summary>線分 a–b からの距離から太さ <paramref name="w"/> を引いた値。</summary>
        private static float Segment(Vector2 p, Vector2 a, Vector2 b, float w)
        {
            var ab = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (p - (a + (ab * t))).magnitude - w;
        }

        /// <summary>木：濃い緑の丸い樹冠と幹。</summary>
        private static Color PaintTree(Vector2 p)
        {
            var trunk = Outlined(WoodDark, Rect2(p, new Vector2(0f, -0.62f), new Vector2(0.12f, 0.26f)));
            var crown = Mathf.Min(Circle(p, new Vector2(0f, 0.12f), 0.62f), Mathf.Min(Circle(p, new Vector2(-0.38f, -0.12f), 0.40f), Circle(p, new Vector2(0.38f, -0.12f), 0.40f)));
            var shade = Color.Lerp(Leaf, LeafLight, Mathf.Clamp01(0.5f + (p.y * 0.5f) - (p.x * 0.3f)));
            return Over(trunk, Outlined(shade, crown));
        }

        /// <summary>伐採の印：赤い丸に白い斧の刃。</summary>
        private static Color PaintChopMark(Vector2 p)
        {
            var disc = Outlined(new Color(0.86f, 0.22f, 0.18f, 1f), p.magnitude - 0.86f);
            var handle = Segment(p, new Vector2(-0.45f, -0.45f), new Vector2(0.35f, 0.35f), 0.08f);
            var blade = Mathf.Max(Circle(p, new Vector2(0.20f, 0.50f), 0.34f), -Circle(p, new Vector2(-0.10f, 0.20f), 0.30f));
            return Over(disc, new Color(1f, 1f, 1f, Soft(Mathf.Min(handle, blade))));
        }

        /// <summary>住民：頭と胴（白で描き、色を掛ける）。縁は濃く残る。</summary>
        private static Color PaintColonist(Vector2 p)
        {
            var body = RoundBox(new Vector2(p.x / 0.62f, (p.y + 0.38f) / 0.52f), 1f, 0.45f) * 0.5f;
            var head = Circle(p, new Vector2(0f, 0.38f), 0.40f);
            var d = Mathf.Min(body, head);
            var face = Mathf.Min(Circle(p, new Vector2(-0.14f, 0.40f), 0.06f), Circle(p, new Vector2(0.14f, 0.40f), 0.06f));
            var c = Outlined(Color.white, d);
            return Over(c, new Color(Ink.r, Ink.g, Ink.b, Soft(face)));
        }

        /// <summary>眠り：青白い Z。</summary>
        private static Color PaintSleep(Vector2 p)
        {
            var z = Mathf.Min(
                Mathf.Min(Segment(p, new Vector2(-0.5f, 0.5f), new Vector2(0.5f, 0.5f), 0.12f), Segment(p, new Vector2(0.5f, 0.5f), new Vector2(-0.5f, -0.5f), 0.12f)),
                Segment(p, new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f), 0.12f));
            var back = Outlined(new Color(0.22f, 0.28f, 0.52f, 1f), p.magnitude - 0.95f);
            return Over(back, new Color(0.86f, 0.92f, 1f, Soft(z)));
        }

        /// <summary>注意：白い丸に「!」（色を掛ける）。</summary>
        private static Color PaintAlert(Vector2 p)
        {
            var disc = Outlined(Color.white, p.magnitude - 0.9f);
            var bang = Mathf.Min(Segment(p, new Vector2(0f, 0.50f), new Vector2(0f, -0.10f), 0.12f), Circle(p, new Vector2(0f, -0.46f), 0.13f));
            return Over(disc, new Color(Ink.r, Ink.g, Ink.b, Soft(bang)));
        }

        /// <summary>木材：丸太を 3 本積んだ山。</summary>
        private static Color PaintWood(Vector2 p)
        {
            var c = Color.clear;
            var logs = new[] { new Vector2(-0.38f, -0.40f), new Vector2(0.38f, -0.40f), new Vector2(0f, 0.25f) };
            foreach (var l in logs)
            {
                var d = Circle(p, l, 0.40f);
                var rings = Mathf.Abs(Circle(p, l, 0.20f)) - 0.04f;
                var face = Color.Lerp(Wood, WoodDark, Soft(rings));
                c = Over(c, Outlined(face, d));
            }

            return c;
        }

        /// <summary>作物：金色の穂の束。</summary>
        private static Color PaintCrop(Vector2 p)
        {
            var c = Color.clear;
            for (var i = -1; i <= 1; i++)
            {
                var stem = Segment(p, new Vector2(i * 0.10f, -0.80f), new Vector2(i * 0.36f, 0.20f), 0.05f);
                c = Over(c, new Color(0.56f, 0.62f, 0.24f, Soft(stem)));
                var ear = Circle(new Vector2((p.x - (i * 0.40f)) / 0.55f, p.y - 0.42f), Vector2.zero, 0.42f) * 0.55f;
                c = Over(c, Outlined(Gold, ear));
            }

            var tie = Rect2(p, new Vector2(0f, -0.35f), new Vector2(0.20f, 0.07f));
            return Over(c, Outlined(new Color(0.72f, 0.30f, 0.22f, 1f), tie));
        }

        /// <summary>食事：湯気の立つ椀。</summary>
        private static Color PaintMeal(Vector2 p)
        {
            var bowl = Mathf.Max(Circle(p, new Vector2(0f, 0.05f), 0.78f), p.y - 0.05f);
            var c = Outlined(new Color(0.86f, 0.42f, 0.30f, 1f), bowl);
            var soup = Rect2(p, new Vector2(0f, 0.05f), new Vector2(0.70f, 0.08f));
            c = Over(c, Outlined(new Color(0.98f, 0.84f, 0.52f, 1f), soup));
            var steam = Mathf.Min(Segment(p, new Vector2(-0.25f, 0.25f), new Vector2(-0.15f, 0.80f), 0.05f), Segment(p, new Vector2(0.20f, 0.25f), new Vector2(0.30f, 0.80f), 0.05f));
            return Over(c, new Color(1f, 1f, 1f, 0.8f * Soft(steam)));
        }

        /// <summary>畑の作物：高さ <paramref name="height"/> の茎と葉。実ると金色の穂。</summary>
        private static Color Plant(Vector2 p, float height, bool ripe)
        {
            var top = -0.7f + (height * 1.5f);
            var stem = Segment(p, new Vector2(0f, -0.7f), new Vector2(0f, top), 0.07f);
            var leafL = Circle(new Vector2((p.x + 0.25f) / 1.6f, p.y - (top * 0.4f) + 0.2f), Vector2.zero, 0.16f);
            var leafR = Circle(new Vector2((p.x - 0.25f) / 1.6f, p.y - (top * 0.6f) + 0.1f), Vector2.zero, 0.16f);
            var c = Outlined(LeafLight, Mathf.Min(stem, Mathf.Min(leafL, leafR)));
            if (!ripe) { return c; }
            var ear = Circle(new Vector2(p.x / 0.6f, p.y - top), Vector2.zero, 0.30f) * 0.6f;
            return Over(c, Outlined(Gold, ear));
        }

        /// <summary>ベッド：木の枠・白い枕・青い掛け布団。</summary>
        private static Color PaintBed(Vector2 p)
        {
            var frame = Outlined(Wood, RoundBox(new Vector2(p.x / 0.80f, p.y), 0.94f, 0.10f));
            var blanket = Outlined(new Color(0.36f, 0.52f, 0.82f, 1f), Rect2(p, new Vector2(0f, -0.25f), new Vector2(0.62f, 0.55f)));
            var pillow = Outlined(new Color(0.95f, 0.95f, 0.92f, 1f), RoundBox(new Vector2(p.x / 0.55f, (p.y - 0.58f) / 0.22f), 1f, 0.4f) * 0.2f);
            return Over(Over(frame, blanket), pillow);
        }

        /// <summary>調理台：黒い台と赤い炎、上に鍋。</summary>
        private static Color PaintStove(Vector2 p)
        {
            var body = Outlined(new Color(0.24f, 0.22f, 0.22f, 1f), RoundBox(p, 0.90f, 0.12f));
            var fire = Mathf.Max(Circle(p, new Vector2(0f, -0.35f), 0.38f), -(p.y + 0.62f));
            var c = Over(body, new Color(Flame.r, Flame.g, Flame.b, Soft(fire)));
            var pot = Outlined(new Color(0.62f, 0.64f, 0.70f, 1f), Rect2(p, new Vector2(0f, 0.42f), new Vector2(0.46f, 0.26f)));
            return Over(c, pot);
        }

        /// <summary>食料棚：木の棚板 3 段。</summary>
        private static Color PaintShelf(Vector2 p)
        {
            var frame = Outlined(WoodDark, Box(p, 0.90f));
            var inner = Box(p, 0.72f) < 0f ? new Color(0.22f, 0.15f, 0.10f, 1f) : Color.clear;
            var c = Over(frame, inner);
            for (var i = 0; i < 3; i++)
            {
                var board = Rect2(p, new Vector2(0f, -0.55f + (i * 0.50f)), new Vector2(0.80f, 0.07f));
                c = Over(c, Outlined(Wood, board));
            }

            return c;
        }

        /// <summary>資材置き場（区画）：薄い黄土色の地に点線の枠。</summary>
        private static Color PaintStockpile(Vector2 p)
        {
            var fill = new Color(0.86f, 0.74f, 0.46f, 0.30f);
            var edge = Mathf.Abs(Box(p, 0.88f)) < 0.06f && ((Mathf.FloorToInt((p.x + p.y + 2f) * 4f) % 2) == 0);
            return edge ? new Color(0.98f, 0.88f, 0.56f, 0.9f) : fill;
        }

        /// <summary>畑（区画）：耕した畝。</summary>
        private static Color PaintField(Vector2 p)
        {
            var furrow = Mathf.Abs(Mathf.Sin((p.y + 1f) * Mathf.PI * 2f)) > 0.7f;
            var c = furrow ? new Color(0.26f, 0.16f, 0.09f, 0.85f) : new Color(0.46f, 0.30f, 0.18f, 0.80f);
            return Box(p, 0.96f) < 0f ? c : Color.clear;
        }

        /// <summary>壁：石積み。</summary>
        private static Color PaintWall(Vector2 p)
        {
            var row = Mathf.FloorToInt((p.y + 1f) * 2f);
            var x = p.x + (row % 2 == 0 ? 0f : 0.5f);
            var mortar = Mathf.Abs(((p.y + 1f) * 2f % 1f) - 0.5f) > 0.43f || Mathf.Abs(((x + 2f) % 1f) - 0.5f) > 0.45f;
            return mortar ? new Color(0.30f, 0.29f, 0.28f, 1f) : Color.Lerp(new Color(0.58f, 0.56f, 0.52f, 1f), new Color(0.68f, 0.66f, 0.62f, 1f), Noise(row, Mathf.FloorToInt(x + 2f), 9));
        }

        /// <summary>扉：板の扉と取っ手。</summary>
        private static Color PaintDoor(Vector2 p)
        {
            var door = Outlined(Wood, RoundBox(p, 0.86f, 0.10f));
            var c = door;
            if (Mathf.Abs(((p.x + 1f) * 2.5f % 1f) - 0.5f) > 0.45f && Box(p, 0.78f) < 0f) { c = Color.Lerp(c, WoodDark, 0.8f); }
            return Over(c, Outlined(Gold, Circle(p, new Vector2(0.52f, 0f), 0.10f)));
        }

        /// <summary>たいまつ：棒と炎、周りの明るさ。</summary>
        private static Color PaintTorch(Vector2 p)
        {
            var glow = new Color(1f, 0.86f, 0.50f, 0.35f * Mathf.Clamp01(1f - p.magnitude));
            var stick = Outlined(WoodDark, Rect2(p, new Vector2(0f, -0.35f), new Vector2(0.10f, 0.50f)));
            var flame = Mathf.Max(Circle(p, new Vector2(0f, 0.30f), 0.30f), Segment(p, new Vector2(0f, 0.30f), new Vector2(0f, 0.80f), 0.05f) - 0.25f);
            var f = Color.Lerp(Flame, new Color(1f, 0.95f, 0.55f, 1f), Soft(Circle(p, new Vector2(0f, 0.25f), 0.14f)));
            return Over(Over(glow, stick), Outlined(f, flame));
        }

        /// <summary>テーブル：丸い天板。</summary>
        private static Color PaintTable(Vector2 p)
        {
            var top = Outlined(Wood, p.magnitude - 0.80f);
            var grain = Mathf.Abs(p.magnitude - 0.45f) < 0.03f;
            return grain ? Over(top, new Color(WoodDark.r, WoodDark.g, WoodDark.b, 0.7f)) : top;
        }

        /// <summary>床：木の板張り。</summary>
        private static Color PaintFloor(Vector2 p)
        {
            var plank = Mathf.FloorToInt((p.x + 1f) * 2f);
            var seam = Mathf.Abs(((p.x + 1f) * 2f % 1f) - 0.5f) > 0.46f;
            var c = Color.Lerp(new Color(0.72f, 0.56f, 0.36f, 1f), new Color(0.80f, 0.64f, 0.42f, 1f), Noise(plank, 0, 5));
            return seam ? Color.Lerp(c, WoodDark, 0.7f) : c;
        }

        /// <summary>設計図：白い格子と枠（青を掛ける）。</summary>
        private static Color PaintBlueprint(Vector2 p)
        {
            var frame = Mathf.Abs(Box(p, 0.90f)) < 0.05f;
            var grid = Mathf.Abs(((p.x + 1f) * 3f % 1f) - 0.5f) > 0.46f || Mathf.Abs(((p.y + 1f) * 3f % 1f) - 0.5f) > 0.46f;
            return frame ? new Color(1f, 1f, 1f, 0.95f) : grid && Box(p, 0.90f) < 0f ? new Color(1f, 1f, 1f, 0.35f) : new Color(1f, 1f, 1f, 0.12f);
        }
    }
}
