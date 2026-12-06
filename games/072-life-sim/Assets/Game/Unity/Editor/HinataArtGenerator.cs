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
    /// ひなたの家の絵を PNG で作って取り込む：床（既定の間取りの床・壁・玄関を 1 マス 32 px で描いたスプライト）と、
    /// タイル帳（<see cref="HinataAtlas"/> の割り付けで住人・行動のアイコン・家具・印を描いたテクスチャ）。形は符号付き距離で縁を滑らかにする。
    /// 住人と印は白で描き、描画で色を掛ける。家具は横 2 枚続きで、上から見下ろした形。既にある PNG は上書きしない。
    /// </summary>
    public static class HinataArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string GroundFile = "Ground.png";
        public const string AtlasFile = "Atlas.png";
        public const int GroundPpu = 32;

        private static readonly Color Plank = new(0.78f, 0.60f, 0.40f, 1f);
        private static readonly Color PlankDark = new(0.66f, 0.49f, 0.31f, 1f);
        private static readonly Color WallColor = new(0.30f, 0.25f, 0.23f, 1f);
        private static readonly Color WallLight = new(0.46f, 0.39f, 0.35f, 1f);
        private static readonly Color Mat = new(0.52f, 0.30f, 0.26f, 1f);
        private static readonly Color MatLight = new(0.70f, 0.46f, 0.36f, 1f);

        private static readonly Color Ink = new(0.14f, 0.11f, 0.09f, 1f);
        private static readonly Color Wood = new(0.62f, 0.42f, 0.24f, 1f);
        private static readonly Color WoodDark = new(0.44f, 0.29f, 0.16f, 1f);
        private static readonly Color Steel = new(0.86f, 0.86f, 0.84f, 1f);
        private static readonly Color Coal = new(0.20f, 0.20f, 0.22f, 1f);
        private static readonly Color Ember = new(0.95f, 0.36f, 0.20f, 1f);
        private static readonly Color Sheet = new(0.96f, 0.95f, 0.92f, 1f);
        private static readonly Color Blanket = new(0.40f, 0.58f, 0.82f, 1f);
        private static readonly Color Aqua = new(0.66f, 0.86f, 0.94f, 1f);
        private static readonly Color AquaDark = new(0.36f, 0.62f, 0.78f, 1f);
        private static readonly Color Screen = new(0.10f, 0.14f, 0.22f, 1f);
        private static readonly Color ScreenGlow = new(0.36f, 0.56f, 0.86f, 1f);
        private static readonly Color Gold = new(0.96f, 0.80f, 0.30f, 1f);

        private static readonly Color[] Spines =
        {
            new(0.80f, 0.30f, 0.28f, 1f), new(0.30f, 0.52f, 0.78f, 1f), new(0.92f, 0.76f, 0.34f, 1f), new(0.36f, 0.66f, 0.42f, 1f), new(0.64f, 0.42f, 0.72f, 1f),
        };

        [MenuItem("Game/Rebuild Hinata Art")]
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
            var map = LifeRules.Default.Map;
            Write(GroundFile, map.Width * GroundPpu, map.Height * GroundPpu, t => PaintGround(t, map));
            Write(AtlasFile, HinataAtlas.Size, HinataAtlas.Size, PaintAtlas);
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

        // ---- 床と壁 ----

        /// <summary>決まった値の擬似乱数（画素の座標から、0〜1）。</summary>
        private static float Noise(int x, int y, int salt)
        {
            var h = (uint)((x * 73856093) ^ (y * 19349663) ^ (salt * 83492791));
            h ^= h >> 13;
            h *= 0x5bd1e995;
            h ^= h >> 15;
            return (h & 0xFFFF) / 65535f;
        }

        /// <summary>壁か（歩けず、家具でもないマス）。</summary>
        private static bool IsWall(HouseMap map, int cx, int cy) => !map.Contains(cx, cy) || (!map.Walkable(map.CellOf(cx, cy)) && map.FurnitureAt(map.CellOf(cx, cy)) < 0);

        private static void PaintGround(Texture2D t, HouseMap map)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var cx = x / GroundPpu;
                    var cy = y / GroundPpu;
                    var lx = x % GroundPpu;
                    var ly = y % GroundPpu;
                    var cell = map.CellOf(cx, cy);
                    Color c;
                    if (IsWall(map, cx, cy))
                    {
                        // 下が床の壁は、手前の面を明るく描く
                        var face = !IsWall(map, cx, cy - 1) && ly < 10;
                        c = face ? Color.Lerp(WallLight, WallColor, ly / 10f) : Color.Lerp(WallColor, WallColor * 0.85f, Noise(x / 4, y / 4, 4) * 0.6f);
                    }
                    else if (cell == map.Entrance)
                    {
                        var edge = lx < 3 || lx > GroundPpu - 4 || ly < 3 || ly > GroundPpu - 4;
                        c = edge ? Mat * 0.8f : (lx / 3 + ly / 3) % 2 == 0 ? Mat : MatLight;
                    }
                    else
                    {
                        // 板張り：8 px ごとの板の継ぎ目と、板ごとにずらした木口
                        var board = y / 8;
                        var seam = y % 8 == 0 || (x + (board * 37)) % 96 == 0;
                        c = seam ? PlankDark : Color.Lerp(Plank, PlankDark, (Noise(x / 6, board, 5) * 0.35f) + (Noise(x, y, 6) * 0.08f));
                    }

                    c.a = 1f;
                    t.SetPixel(x, y, c);
                }
            }
        }

        // ---- タイル帳 ----

        private static void PaintAtlas(Texture2D t)
        {
            Tile(t, HinataAtlas.Solid, _ => Color.white);
            Tile(t, HinataAtlas.Frame, p => Alpha(Color.white, Mathf.Abs(Box(p, 0.92f)) - 0.06f));
            Tile(t, HinataAtlas.Dot, p => Outlined(Color.white, p.magnitude - 0.8f));
            Tile(t, HinataAtlas.Ring, p => Alpha(Color.white, Mathf.Abs(p.magnitude - 0.86f) - 0.08f));
            Tile(t, HinataAtlas.Resident, PaintResident);
            Tile(t, HinataAtlas.Alert, PaintAlert);
            Tile(t, HinataAtlas.Bubble, PaintBubble);
            Tile(t, HinataAtlas.Seat, p => Alpha(Color.white, Mathf.Abs(RoundBox(p, 0.86f, 0.3f)) - 0.05f));
            Tile(t, HinataAtlas.IconTile(ActionKind.Idle), PaintIdle);
            Tile(t, HinataAtlas.IconTile(ActionKind.Cook), PaintPan);
            Tile(t, HinataAtlas.IconTile(ActionKind.Sleep), PaintSleep);
            Tile(t, HinataAtlas.IconTile(ActionKind.Shower), PaintDrop);
            Tile(t, HinataAtlas.IconTile(ActionKind.Watch), PaintTvIcon);
            Tile(t, HinataAtlas.IconTile(ActionKind.Read), PaintBook);
            Tile(t, HinataAtlas.IconTile(ActionKind.Work), PaintBag);
            Tile(t, HinataAtlas.IconTile(ActionKind.Nap), PaintSleep);
            Wide(t, HinataAtlas.FurnitureTile(FurnitureKind.Stove), PaintStove);
            Wide(t, HinataAtlas.FurnitureTile(FurnitureKind.Bed), PaintBed);
            Wide(t, HinataAtlas.FurnitureTile(FurnitureKind.Shower), PaintShower);
            Wide(t, HinataAtlas.FurnitureTile(FurnitureKind.Tv), PaintTv);
            Wide(t, HinataAtlas.FurnitureTile(FurnitureKind.Bookshelf), PaintShelf);
        }

        /// <summary>横 2 枚続きのタイルを [-2, 2] × [-1, 1] の座標の関数で描く（縦横の比を保つ）。</summary>
        private static void Wide(Texture2D t, int tile, Func<Vector2, Color> paint)
        {
            var o = HinataAtlas.Origin(tile);
            const int n = HinataAtlas.Tile;
            const int w = n * HinataAtlas.FurnitureSpan;
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var p = new Vector2((((x + 0.5f) / w * 2f) - 1f) * HinataAtlas.FurnitureSpan, ((y + 0.5f) / n * 2f) - 1f);
                    t.SetPixel(o.x + x, o.y + y, paint(p));
                }
            }
        }

        /// <summary>タイル 1 枚を [-1, 1] の座標の関数で描く（上が y の正）。</summary>
        private static void Tile(Texture2D t, int tile, Func<Vector2, Color> paint)
        {
            var o = HinataAtlas.Origin(tile);
            const int n = HinataAtlas.Tile;
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < n; x++)
                {
                    var p = new Vector2(((x + 0.5f) / n * 2f) - 1f, ((y + 0.5f) / n * 2f) - 1f);
                    t.SetPixel(o.x + x, o.y + y, paint(p));
                }
            }
        }

        private static float Soft(float d) => Mathf.Clamp01(0.5f - (d * HinataAtlas.Tile / 2f));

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

        /// <summary>色を暗くする（不透明度は変えない）。</summary>
        private static Color Darker(Color c, float k) => new(c.r * k, c.g * k, c.b * k, c.a);

        private static float RoundRect(Vector2 p, Vector2 center, Vector2 half, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x - center.x) - half.x + radius, Mathf.Abs(p.y - center.y) - half.y + radius);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        // ---- 住人と印 ----

        /// <summary>住人（上から見た頭と肩）：白で描き、色を掛ける。縁は濃く残る。</summary>
        private static Color PaintResident(Vector2 p)
        {
            var shoulders = RoundRect(p, new Vector2(0f, -0.30f), new Vector2(0.70f, 0.42f), 0.40f);
            var head = Circle(p, new Vector2(0f, 0.28f), 0.46f);
            var c = Outlined(Color.white, Mathf.Min(shoulders, head));
            var hair = Mathf.Max(Circle(p, new Vector2(0f, 0.28f), 0.46f), -Circle(p, new Vector2(0f, 0.12f), 0.40f));
            c = Over(c, new Color(Ink.r, Ink.g, Ink.b, Soft(hair) * 0.75f));
            var eyes = Mathf.Min(Circle(p, new Vector2(-0.15f, 0.20f), 0.06f), Circle(p, new Vector2(0.15f, 0.20f), 0.06f));
            return Over(c, new Color(Ink.r, Ink.g, Ink.b, Soft(eyes)));
        }

        /// <summary>注意：白い丸に「!」（色を掛ける）。</summary>
        private static Color PaintAlert(Vector2 p)
        {
            var disc = Outlined(Color.white, p.magnitude - 0.9f);
            var bang = Mathf.Min(Segment(p, new Vector2(0f, 0.50f), new Vector2(0f, -0.10f), 0.13f), Circle(p, new Vector2(0f, -0.46f), 0.14f));
            return Over(disc, new Color(Ink.r, Ink.g, Ink.b, Soft(bang)));
        }

        /// <summary>吹き出し：白い丸と左下の尾。</summary>
        private static Color PaintBubble(Vector2 p)
        {
            var body = Circle(p, new Vector2(0.06f, 0.08f), 0.80f);
            var tail = Mathf.Max(Segment(p, new Vector2(-0.45f, -0.45f), new Vector2(-0.85f, -0.90f), 0.16f), -body - 0.2f);
            return Outlined(new Color(1f, 0.99f, 0.95f, 1f), Mathf.Min(body, tail));
        }

        private static Color PaintIdle(Vector2 p)
        {
            var d = Mathf.Min(Circle(p, new Vector2(-0.5f, 0f), 0.16f), Mathf.Min(Circle(p, Vector2.zero, 0.16f), Circle(p, new Vector2(0.5f, 0f), 0.16f)));
            return new Color(Ink.r, Ink.g, Ink.b, Soft(d));
        }

        /// <summary>料理：フライパン。</summary>
        private static Color PaintPan(Vector2 p)
        {
            var handle = Outlined(WoodDark, Segment(p, new Vector2(0.30f, -0.30f), new Vector2(0.90f, -0.80f), 0.13f));
            var pan = Outlined(Coal, Circle(p, new Vector2(-0.18f, 0.18f), 0.66f));
            var egg = Outlined(Sheet, Circle(p, new Vector2(-0.18f, 0.18f), 0.34f));
            var yolk = Outlined(Gold, Circle(p, new Vector2(-0.12f, 0.22f), 0.14f));
            return Over(Over(Over(handle, pan), egg), yolk);
        }

        /// <summary>眠り：青い Z。</summary>
        private static Color PaintSleep(Vector2 p)
        {
            var z = Mathf.Min(
                Mathf.Min(Segment(p, new Vector2(-0.55f, 0.55f), new Vector2(0.55f, 0.55f), 0.14f), Segment(p, new Vector2(0.55f, 0.55f), new Vector2(-0.55f, -0.55f), 0.14f)),
                Segment(p, new Vector2(-0.55f, -0.55f), new Vector2(0.55f, -0.55f), 0.14f));
            return new Color(0.28f, 0.36f, 0.72f, Soft(z));
        }

        /// <summary>シャワー：水色のしずく。</summary>
        private static Color PaintDrop(Vector2 p)
        {
            var round = Circle(p, new Vector2(0f, -0.25f), 0.55f);
            var tip = Mathf.Max(Mathf.Abs(p.x) - ((0.75f - p.y) * 0.42f), Mathf.Max(p.y - 0.85f, -p.y - 0.1f));
            var c = Outlined(AquaDark, Mathf.Min(round, tip));
            return Over(c, new Color(1f, 1f, 1f, Soft(Circle(p, new Vector2(-0.20f, -0.30f), 0.13f)) * 0.8f));
        }

        /// <summary>テレビ：画面と脚。</summary>
        private static Color PaintTvIcon(Vector2 p)
        {
            var legs = Outlined(Coal, Rect2(p, new Vector2(0f, -0.72f), new Vector2(0.40f, 0.08f)));
            var body = Outlined(Coal, RoundRect(p, new Vector2(0f, 0.08f), new Vector2(0.86f, 0.62f), 0.12f));
            var screen = Color.Lerp(ScreenGlow, Screen, Mathf.Clamp01((p.y + 0.4f) * 0.8f));
            return Over(Over(legs, body), Alpha(screen, RoundRect(p, new Vector2(0f, 0.08f), new Vector2(0.70f, 0.46f), 0.08f)));
        }

        /// <summary>読書：開いた本。</summary>
        private static Color PaintBook(Vector2 p)
        {
            var left = RoundRect(p, new Vector2(-0.44f, 0f), new Vector2(0.42f, 0.62f), 0.08f);
            var right = RoundRect(p, new Vector2(0.44f, 0f), new Vector2(0.42f, 0.62f), 0.08f);
            var c = Outlined(new Color(0.62f, 0.26f, 0.24f, 1f), Mathf.Min(left, right) - 0.06f);
            c = Over(c, Outlined(Sheet, Mathf.Min(left, right)));
            var lines = Mathf.Abs(Mathf.Repeat(p.y + 0.06f, 0.24f) - 0.12f) - 0.025f;
            var inside = Mathf.Max(Mathf.Abs(Mathf.Abs(p.x) - 0.44f) - 0.26f, Mathf.Abs(p.y) - 0.40f);
            return Over(c, new Color(Ink.r, Ink.g, Ink.b, Soft(Mathf.Max(lines, inside)) * 0.6f));
        }

        /// <summary>出勤：かばん。</summary>
        private static Color PaintBag(Vector2 p)
        {
            var handle = Alpha(Ink, Mathf.Max(Mathf.Abs(Circle(p, new Vector2(0f, 0.36f), 0.30f)) - 0.08f, 0.30f - p.y));
            var body = Outlined(new Color(0.46f, 0.32f, 0.22f, 1f), RoundRect(p, new Vector2(0f, -0.16f), new Vector2(0.80f, 0.52f), 0.14f));
            var clasp = Outlined(Gold, Rect2(p, new Vector2(0f, 0.02f), new Vector2(0.12f, 0.10f)));
            return Over(Over(handle, body), clasp);
        }

        // ---- 家具（[-2, 2] × [-1, 1]、上から見下ろした形） ----

        /// <summary>コンロ：白い台に五徳 2 つとつまみ。</summary>
        private static Color PaintStove(Vector2 p)
        {
            var c = Outlined(Steel, RoundRect(p, Vector2.zero, new Vector2(1.90f, 0.90f), 0.12f));
            foreach (var x in new[] { -0.95f, 0.95f })
            {
                var d = Circle(p, new Vector2(x, 0.08f), 0.58f);
                c = Over(c, Outlined(Coal, d));
                c = Over(c, Alpha(Ember, Mathf.Abs(Circle(p, new Vector2(x, 0.08f), 0.34f)) - 0.05f));
            }

            for (var k = 0; k < 4; k++) { c = Over(c, Outlined(Coal, Circle(p, new Vector2(-0.75f + (k * 0.5f), -0.74f), 0.09f))); }
            return c;
        }

        /// <summary>ベッド：木の枠・白い敷布・左に枕・右に掛け布団。</summary>
        private static Color PaintBed(Vector2 p)
        {
            var c = Outlined(Wood, RoundRect(p, Vector2.zero, new Vector2(1.94f, 0.94f), 0.10f));
            c = Over(c, Outlined(Sheet, RoundRect(p, new Vector2(0.06f, 0f), new Vector2(1.76f, 0.78f), 0.12f)));
            c = Over(c, Outlined(new Color(1f, 1f, 0.98f, 1f), RoundRect(p, new Vector2(-1.32f, 0f), new Vector2(0.34f, 0.58f), 0.22f)));
            var blanket = RoundRect(p, new Vector2(0.52f, 0f), new Vector2(1.26f, 0.80f), 0.10f);
            var stripe = Mathf.Repeat(p.x * 2.4f, 1f) < 0.12f ? 0.88f : 1f;
            return Over(c, Outlined(Darker(Blanket, stripe), blanket));
        }

        /// <summary>シャワー：水色のタイルの床・排水口・右端のシャワーヘッド。</summary>
        private static Color PaintShower(Vector2 p)
        {
            var tray = RoundRect(p, Vector2.zero, new Vector2(1.92f, 0.92f), 0.18f);
            var grout = Mathf.Min(Mathf.Abs(Mathf.Repeat(p.x, 0.5f) - 0.25f), Mathf.Abs(Mathf.Repeat(p.y, 0.5f) - 0.25f)) > 0.22f;
            var c = Outlined(grout ? AquaDark : Aqua, tray);
            c = Over(c, Outlined(Steel, Circle(p, new Vector2(-0.4f, 0f), 0.16f)));
            c = Over(c, Outlined(Steel, Segment(p, new Vector2(1.80f, 0f), new Vector2(1.45f, 0f), 0.06f)));
            return Over(c, Outlined(Steel, Circle(p, new Vector2(1.35f, 0f), 0.24f)));
        }

        /// <summary>テレビ：木の台に黒い画面（手前の席から見る）。</summary>
        private static Color PaintTv(Vector2 p)
        {
            var c = Outlined(Wood, RoundRect(p, new Vector2(0f, 0.12f), new Vector2(1.90f, 0.70f), 0.08f));
            c = Over(c, Outlined(Coal, RoundRect(p, new Vector2(0f, 0.30f), new Vector2(1.50f, 0.28f), 0.06f)));
            c = Over(c, Alpha(Color.Lerp(ScreenGlow, Screen, Mathf.Clamp01(0.5f + (p.x * 0.3f))), RoundRect(p, new Vector2(0f, 0.30f), new Vector2(1.36f, 0.16f), 0.04f)));
            return Over(c, Outlined(Gold, Circle(p, new Vector2(1.55f, -0.30f), 0.10f)));
        }

        /// <summary>本棚：木の棚に色とりどりの背表紙。</summary>
        private static Color PaintShelf(Vector2 p)
        {
            var c = Outlined(WoodDark, RoundRect(p, Vector2.zero, new Vector2(1.94f, 0.90f), 0.06f));
            var inside = Rect2(p, new Vector2(0f, -0.05f), new Vector2(1.76f, 0.70f));
            if (inside < 0f)
            {
                var slot = Mathf.FloorToInt((p.x + 2f) / 0.22f);
                var h = 0.40f + (Noise(slot, 1, 9) * 0.28f);
                var spine = Spines[slot % Spines.Length];
                var book = Mathf.Max(Mathf.Abs(Mathf.Repeat(p.x + 2f, 0.22f) - 0.11f) - 0.085f, (p.y + 0.75f) - (h * 2f));
                c = Over(Outlined(Darker(Wood, 0.8f), inside), Outlined(spine, book));
            }

            return c;
        }
    }
}
