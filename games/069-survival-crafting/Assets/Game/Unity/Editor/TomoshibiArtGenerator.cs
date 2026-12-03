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
    /// 灯火の三夜の絵を PNG で作って取り込む：地面（既定の地図の草地と水を 1 マス 32 px で描いたスプライト）と、
    /// タイル帳（<see cref="TomoshibiAtlas"/> の割り付けで採集物・火・プレイヤー・品目のアイコンを描いたテクスチャ）。形は符号付き距離で縁を滑らかにする。
    /// 既にある PNG は上書きしない。
    /// </summary>
    public static class TomoshibiArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string GroundFile = "Ground.png";
        public const string AtlasFile = "Atlas.png";
        public const int GroundPpu = 32;

        private static readonly Color Grass = new(0.40f, 0.58f, 0.30f, 1f);
        private static readonly Color GrassDark = new(0.32f, 0.49f, 0.25f, 1f);
        private static readonly Color Water = new(0.20f, 0.40f, 0.66f, 1f);
        private static readonly Color WaterLight = new(0.46f, 0.66f, 0.88f, 1f);
        private static readonly Color Shore = new(0.66f, 0.60f, 0.42f, 1f);

        private static readonly Color Ink = new(0.12f, 0.10f, 0.08f, 1f);
        private static readonly Color Wood = new(0.66f, 0.44f, 0.24f, 1f);
        private static readonly Color WoodDark = new(0.46f, 0.30f, 0.16f, 1f);
        private static readonly Color Leaf = new(0.20f, 0.46f, 0.20f, 1f);
        private static readonly Color LeafLight = new(0.38f, 0.66f, 0.30f, 1f);
        private static readonly Color Straw = new(0.62f, 0.78f, 0.34f, 1f);
        private static readonly Color Rock = new(0.52f, 0.52f, 0.55f, 1f);
        private static readonly Color RockLight = new(0.72f, 0.72f, 0.74f, 1f);
        private static readonly Color Berry = new(0.86f, 0.18f, 0.26f, 1f);
        private static readonly Color Roast = new(0.56f, 0.22f, 0.14f, 1f);
        private static readonly Color Flame = new(1f, 0.60f, 0.16f, 1f);
        private static readonly Color FlameCore = new(1f, 0.92f, 0.50f, 1f);
        private static readonly Color Metal = new(0.40f, 0.42f, 0.46f, 1f);
        private static readonly Color Rope = new(0.80f, 0.68f, 0.44f, 1f);
        private static readonly Color Skin = new(0.96f, 0.78f, 0.62f, 1f);
        private static readonly Color Tunic = new(0.26f, 0.48f, 0.70f, 1f);
        private static readonly Color Hair = new(0.30f, 0.20f, 0.14f, 1f);

        [MenuItem("Game/Rebuild Tomoshibi Art")]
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
            var map = TomoshibiLayout.DefaultMap;
            Write(GroundFile, map.Width * GroundPpu, map.Height * GroundPpu, t => PaintGround(t, map));
            Write(AtlasFile, TomoshibiAtlas.Size, TomoshibiAtlas.Size, PaintAtlas);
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

        private static bool WaterAt(SurvivalMap map, int x, int y) => map.InMap(x, y) && map.Water(map.Cell(x, y));

        private static void PaintGround(Texture2D t, SurvivalMap map)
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
                    Color c;
                    if (WaterAt(map, cx, cy))
                    {
                        c = Mathf.Sin((x * 0.35f) + (Mathf.Sin(y * 0.2f) * 2f)) > 0.92f ? WaterLight : Color.Lerp(Water, Water * 0.9f, n);
                    }
                    else
                    {
                        c = n > 0.94f ? Color.Lerp(Grass, LeafLight, 0.6f) : Color.Lerp(Grass, GrassDark, Noise(x / 3, y / 3, 3) * 0.7f);

                        // 水に接する縁は砂浜にする
                        const int edge = 5;
                        var shore = (lx < edge && WaterAt(map, cx - 1, cy)) || (lx >= GroundPpu - edge && WaterAt(map, cx + 1, cy))
                            || (ly < edge && WaterAt(map, cx, cy - 1)) || (ly >= GroundPpu - edge && WaterAt(map, cx, cy + 1));
                        if (shore) { c = Color.Lerp(Shore, Shore * 0.9f, n); }
                    }

                    c.a = 1f;
                    t.SetPixel(x, y, c);
                }
            }
        }

        // ---- タイル帳 ----

        private static void PaintAtlas(Texture2D t)
        {
            Tile(t, TomoshibiAtlas.Solid, _ => Color.white);
            Tile(t, TomoshibiAtlas.Frame, p => Alpha(Color.white, Mathf.Abs(Box(p, 0.90f)) - 0.07f));
            Tile(t, TomoshibiAtlas.Glow, p => new Color(1f, 1f, 1f, Mathf.Clamp01(1f - p.magnitude)));
            foreach (Facing f in Enum.GetValues(typeof(Facing))) { Tile(t, TomoshibiAtlas.PlayerTile(f), p => PaintPlayer(p, f)); }
            Tile(t, TomoshibiAtlas.HeldTorch, PaintTorch);

            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Twig), PaintTwigs);
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Grass), PaintGrassBundle);
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Stone), PaintStone);
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Log), PaintLog);
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Berry), p => Berries(p, Berry));
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Axe), PaintAxe);
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Pickaxe), PaintPickaxe);
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Rope), PaintRope);
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Torch), PaintTorch);
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.RoastBerry), p => Berries(p, Roast));
            Tile(t, TomoshibiAtlas.ItemTile(ItemKind.Skewer), PaintSkewer);

            Tile(t, TomoshibiAtlas.Flame, p => PaintFlame(p, 1f));
            Tile(t, TomoshibiAtlas.Ember, PaintEmber);
            Tile(t, TomoshibiAtlas.FireTile(FireKind.Campfire), PaintCampfire);
            Tile(t, TomoshibiAtlas.FireTile(FireKind.Hearth), PaintHearth);
            Tile(t, TomoshibiAtlas.FireTile(FireKind.Brazier), PaintBrazier);

            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.TwigBush, true), p => PaintTwigBush(p, true));
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.TwigBush, false), p => PaintTwigBush(p, false));
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.GrassTuft, true), p => PaintTuft(p, true));
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.GrassTuft, false), p => PaintTuft(p, false));
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.Pebble, true), PaintPebbles);
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.Pebble, false), PaintPebbles);
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.Tree, true), PaintTree);
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.Tree, false), PaintTree);
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.Boulder, true), PaintBoulder);
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.Boulder, false), PaintBoulder);
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.BerryBush, true), p => PaintBerryBush(p, true));
            Tile(t, TomoshibiAtlas.NodeTile(NodeKind.BerryBush, false), p => PaintBerryBush(p, false));
            Tile(t, TomoshibiAtlas.Stump, PaintStump);
            Tile(t, TomoshibiAtlas.Backpack, PaintBackpack);
        }

        /// <summary>タイル 1 枚を [-1, 1] の座標の関数で描く（上が y の正）。</summary>
        private static void Tile(Texture2D t, int tile, Func<Vector2, Color> paint)
        {
            var o = TomoshibiAtlas.Origin(tile);
            const int n = TomoshibiAtlas.Tile;
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < n; x++)
                {
                    var p = new Vector2(((x + 0.5f) / n * 2f) - 1f, ((y + 0.5f) / n * 2f) - 1f);
                    t.SetPixel(o.x + x, o.y + y, paint(p));
                }
            }
        }

        private static float Soft(float d) => Mathf.Clamp01(0.5f - (d * TomoshibiAtlas.Tile / 2f));

        /// <summary>距離 <paramref name="d"/>（[-1, 1] の座標、内側が負）から縁を滑らかにした色。</summary>
        private static Color Alpha(Color c, float d)
        {
            c.a *= Soft(d);
            return c;
        }

        /// <summary>縁を濃く描いた形（内側 <paramref name="fill"/>、縁の太さ 0.07）。</summary>
        private static Color Outlined(Color fill, float d)
        {
            var c = Color.Lerp(Ink, fill, Soft(d + 0.07f));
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

        private static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        private static float Ellipse(Vector2 p, Vector2 c, Vector2 r) => (((p - c) / r).magnitude - 1f) * Mathf.Min(r.x, r.y);

        /// <summary>線分 a–b からの距離から太さ <paramref name="w"/> を引いた値。</summary>
        private static float Segment(Vector2 p, Vector2 a, Vector2 b, float w)
        {
            var ab = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (p - (a + (ab * t))).magnitude - w;
        }

        // ---- プレイヤー ----

        /// <summary>プレイヤー：頭と胴。向きで目・髪の位置を変える。</summary>
        private static Color PaintPlayer(Vector2 p, Facing f)
        {
            var body = Outlined(Tunic, Ellipse(p, new Vector2(0f, -0.40f), new Vector2(0.46f, 0.42f)));
            var head = Outlined(Skin, Circle(p, new Vector2(0f, 0.28f), 0.40f));
            var c = Over(body, head);
            var hairShape = f switch
            {
                Facing.Up => Circle(p, new Vector2(0f, 0.28f), 0.36f),
                Facing.Left => Mathf.Max(Circle(p, new Vector2(0f, 0.28f), 0.36f), -p.x - 0.10f + Mathf.Max(0f, 0.44f - p.y)),
                Facing.Right => Mathf.Max(Circle(p, new Vector2(0f, 0.28f), 0.36f), p.x - 0.10f + Mathf.Max(0f, 0.44f - p.y)),
                _ => Mathf.Max(Circle(p, new Vector2(0f, 0.28f), 0.36f), 0.46f - p.y),
            };
            c = Over(c, new Color(Hair.r, Hair.g, Hair.b, Soft(hairShape)));
            var eyes = f switch
            {
                Facing.Up => 1f,
                Facing.Left => Circle(p, new Vector2(-0.18f, 0.24f), 0.06f),
                Facing.Right => Circle(p, new Vector2(0.18f, 0.24f), 0.06f),
                _ => Mathf.Min(Circle(p, new Vector2(-0.14f, 0.24f), 0.06f), Circle(p, new Vector2(0.14f, 0.24f), 0.06f)),
            };
            return Over(c, new Color(Ink.r, Ink.g, Ink.b, Soft(eyes)));
        }

        // ---- 品目 ----

        private static Color PaintTwigs(Vector2 p)
        {
            var d = Mathf.Min(Segment(p, new Vector2(-0.70f, -0.50f), new Vector2(0.70f, 0.40f), 0.09f), Segment(p, new Vector2(-0.60f, 0.30f), new Vector2(0.65f, -0.45f), 0.08f));
            d = Mathf.Min(d, Segment(p, new Vector2(0.10f, 0.05f), new Vector2(0.30f, 0.55f), 0.06f));
            return Outlined(Wood, d);
        }

        private static Color PaintGrassBundle(Vector2 p)
        {
            var d = 1f;
            for (var i = -3; i <= 3; i++) { d = Mathf.Min(d, Segment(p, new Vector2(i * 0.05f, -0.70f), new Vector2(i * 0.20f, 0.70f), 0.06f)); }
            var band = Outlined(Rope, Rect2(p, new Vector2(0f, -0.25f), new Vector2(0.24f, 0.08f)));
            return Over(Outlined(Straw, d), band);
        }

        private static Color PaintStone(Vector2 p)
        {
            var d = Ellipse(p, new Vector2(0f, -0.05f), new Vector2(0.70f, 0.52f));
            return Outlined(Color.Lerp(Rock, RockLight, Mathf.Clamp01(0.5f + (p.y * 0.6f) - (p.x * 0.3f))), d);
        }

        private static Color PaintLog(Vector2 p)
        {
            var body = Outlined(Wood, Rect2(p, new Vector2(-0.10f, 0f), new Vector2(0.60f, 0.34f)));
            var end = Outlined(new Color(0.86f, 0.70f, 0.46f, 1f), Ellipse(p, new Vector2(0.52f, 0f), new Vector2(0.22f, 0.36f)));
            var ring = new Color(WoodDark.r, WoodDark.g, WoodDark.b, Soft(Mathf.Abs(Circle(p, new Vector2(0.52f, 0f), 0.14f)) - 0.025f));
            return Over(Over(body, end), ring);
        }

        private static Color Berries(Vector2 p, Color color)
        {
            var c = Color.clear;
            foreach (var at in new[] { new Vector2(-0.30f, -0.20f), new Vector2(0.30f, -0.20f), new Vector2(0f, 0.30f) })
            {
                c = Over(c, Outlined(color, Circle(p, at, 0.32f)));
                c = Over(c, new Color(1f, 1f, 1f, 0.7f * Soft(Circle(p, at + new Vector2(-0.10f, 0.10f), 0.07f))));
            }

            return c;
        }

        private static Color PaintAxe(Vector2 p)
        {
            var handle = Outlined(Wood, Segment(p, new Vector2(-0.55f, -0.70f), new Vector2(0.35f, 0.60f), 0.09f));
            var blade = Outlined(RockLight, Mathf.Max(Circle(p, new Vector2(0.35f, 0.45f), 0.42f), -Circle(p, new Vector2(-0.15f, 0.10f), 0.42f)));
            return Over(handle, blade);
        }

        private static Color PaintPickaxe(Vector2 p)
        {
            var handle = Outlined(Wood, Segment(p, new Vector2(0f, -0.75f), new Vector2(0f, 0.45f), 0.09f));
            var head = Mathf.Max(Mathf.Abs(Circle(p, new Vector2(0f, -0.20f), 0.75f)) - 0.12f, -(p.y - 0.30f));
            return Over(handle, Outlined(RockLight, head));
        }

        private static Color PaintRope(Vector2 p)
        {
            var d = Mathf.Min(Mathf.Abs(Circle(p, Vector2.zero, 0.55f)) - 0.12f, Mathf.Abs(Circle(p, Vector2.zero, 0.28f)) - 0.10f);
            return Outlined(Rope, d);
        }

        private static Color PaintTorch(Vector2 p)
        {
            var stick = Outlined(Wood, Segment(p, new Vector2(0f, -0.85f), new Vector2(0f, 0.15f), 0.10f));
            return Over(stick, PaintFlame((p - new Vector2(0f, 0.40f)) * 1.8f, 1f));
        }

        private static Color PaintSkewer(Vector2 p)
        {
            var stick = Outlined(WoodDark, Segment(p, new Vector2(-0.80f, -0.80f), new Vector2(0.80f, 0.80f), 0.06f));
            var c = stick;
            for (var i = -1; i <= 1; i++) { c = Over(c, Outlined(Roast, Circle(p, new Vector2(i * 0.36f, i * 0.36f), 0.24f))); }
            return c;
        }

        private static Color PaintBackpack(Vector2 p)
        {
            var bag = Outlined(new Color(0.58f, 0.40f, 0.22f, 1f), Mathf.Max(Box(p - new Vector2(0f, -0.10f), 0.62f), -(0.9f - Mathf.Abs(p.x)) + 0.1f));
            var flap = Outlined(new Color(0.46f, 0.30f, 0.16f, 1f), Rect2(p, new Vector2(0f, 0.30f), new Vector2(0.62f, 0.22f)));
            var strap = Outlined(Rope, Mathf.Abs(Circle(p, new Vector2(0f, 0.55f), 0.30f)) - 0.06f);
            return Over(Over(strap, bag), flap);
        }

        // ---- 火 ----

        /// <summary>炎：芯の明るいしずく形。<paramref name="scale"/> で大きさを変える。</summary>
        private static Color PaintFlame(Vector2 p, float scale)
        {
            p /= scale;
            // 下の丸と、上へとがる三角（(±0.45, −0.1)・(0, 0.85)）を合わせたしずく
            var tip = Mathf.Max((0.904f * Mathf.Abs(p.x)) + (0.428f * p.y) - 0.364f, -(p.y + 0.1f));
            var outer = Mathf.Min(Circle(p, new Vector2(0f, -0.30f), 0.50f), tip);
            var inner = Mathf.Min(Circle(p, new Vector2(0f, -0.35f), 0.28f), Mathf.Max((0.904f * Mathf.Abs(p.x) * 1.8f) + (0.428f * p.y) - 0.15f, -(p.y + 0.2f)));
            return Over(Alpha(Flame, outer), Alpha(FlameCore, inner));
        }

        private static Color PaintEmber(Vector2 p)
        {
            var d = Ellipse(p, new Vector2(0f, -0.35f), new Vector2(0.45f, 0.18f));
            return Alpha(new Color(0.42f, 0.16f, 0.10f, 0.9f), d);
        }

        private static Color PaintCampfire(Vector2 p)
        {
            var c = Color.clear;
            for (var i = 0; i < 8; i++)
            {
                var a = i * Mathf.PI / 4f;
                c = Over(c, Outlined(Rock, Circle(p, new Vector2(Mathf.Cos(a) * 0.62f, (Mathf.Sin(a) * 0.40f) - 0.30f), 0.17f)));
            }

            c = Over(c, Outlined(Wood, Segment(p, new Vector2(-0.45f, -0.45f), new Vector2(0.45f, -0.15f), 0.10f)));
            return Over(c, Outlined(WoodDark, Segment(p, new Vector2(-0.45f, -0.15f), new Vector2(0.45f, -0.45f), 0.10f)));
        }

        private static Color PaintHearth(Vector2 p)
        {
            var block = Outlined(Rock, Rect2(p, new Vector2(0f, -0.25f), new Vector2(0.80f, 0.55f)));
            var bricks = new Color(Ink.r, Ink.g, Ink.b, 0.5f * Soft(Mathf.Min(Mathf.Abs(Mathf.Repeat(p.y + 0.80f, 0.36f) - 0.18f), 1f) - 0.015f));
            var mouth = Alpha(new Color(0.16f, 0.08f, 0.06f, 1f), Mathf.Max(Ellipse(p, new Vector2(0f, -0.30f), new Vector2(0.42f, 0.40f)), -(p.y + 0.70f)));
            return Over(Over(block, Rect2(p, new Vector2(0f, -0.25f), new Vector2(0.80f, 0.55f)) < 0f ? bricks : Color.clear), mouth);
        }

        private static Color PaintBrazier(Vector2 p)
        {
            var legs = Outlined(Metal, Mathf.Min(Segment(p, new Vector2(-0.40f, -0.90f), new Vector2(-0.20f, -0.30f), 0.06f), Segment(p, new Vector2(0.40f, -0.90f), new Vector2(0.20f, -0.30f), 0.06f)));
            var bowl = Outlined(Metal, Mathf.Max(Ellipse(p, new Vector2(0f, -0.10f), new Vector2(0.70f, 0.40f)), p.y + 0.05f));
            return Over(legs, bowl);
        }

        // ---- 採集物 ----

        private static Color PaintTwigBush(Vector2 p, bool ready)
        {
            var bush = Outlined(new Color(0.42f, 0.46f, 0.24f, 1f), Ellipse(p, new Vector2(0f, -0.30f), ready ? new Vector2(0.75f, 0.50f) : new Vector2(0.55f, 0.32f)));
            if (!ready) { return bush; }
            var twigs = Mathf.Min(Segment(p, new Vector2(-0.40f, -0.30f), new Vector2(-0.55f, 0.55f), 0.05f), Segment(p, new Vector2(0.10f, -0.30f), new Vector2(0.20f, 0.70f), 0.05f));
            twigs = Mathf.Min(twigs, Segment(p, new Vector2(0.45f, -0.30f), new Vector2(0.65f, 0.45f), 0.05f));
            return Over(Outlined(WoodDark, twigs), bush);
        }

        private static Color PaintTuft(Vector2 p, bool ready)
        {
            var d = 1f;
            var h = ready ? 0.75f : 0.05f;
            for (var i = -3; i <= 3; i++) { d = Mathf.Min(d, Segment(p, new Vector2(i * 0.12f, -0.60f), new Vector2(i * 0.24f, h - (Mathf.Abs(i) * 0.12f)), 0.05f)); }
            return Outlined(ready ? Straw : new Color(0.56f, 0.56f, 0.30f, 1f), d);
        }

        private static Color PaintPebbles(Vector2 p)
        {
            var c = Outlined(Rock, Ellipse(p, new Vector2(-0.25f, -0.25f), new Vector2(0.32f, 0.22f)));
            c = Over(c, Outlined(RockLight, Ellipse(p, new Vector2(0.28f, -0.10f), new Vector2(0.26f, 0.20f))));
            return Over(c, Outlined(Rock, Ellipse(p, new Vector2(0.05f, 0.25f), new Vector2(0.20f, 0.15f))));
        }

        private static Color PaintTree(Vector2 p)
        {
            var trunk = Outlined(WoodDark, Rect2(p, new Vector2(0f, -0.65f), new Vector2(0.13f, 0.28f)));
            var crown = Mathf.Min(Circle(p, new Vector2(0f, 0.15f), 0.60f), Mathf.Min(Circle(p, new Vector2(-0.38f, -0.12f), 0.40f), Circle(p, new Vector2(0.38f, -0.12f), 0.40f)));
            var shade = Color.Lerp(Leaf, LeafLight, Mathf.Clamp01(0.5f + (p.y * 0.5f) - (p.x * 0.3f)));
            return Over(trunk, Outlined(shade, crown));
        }

        private static Color PaintBoulder(Vector2 p)
        {
            var d = Mathf.Min(Ellipse(p, new Vector2(-0.10f, -0.10f), new Vector2(0.80f, 0.70f)), Ellipse(p, new Vector2(0.35f, -0.35f), new Vector2(0.50f, 0.45f)));
            var crack = new Color(Ink.r, Ink.g, Ink.b, 0.6f * Soft(Segment(p, new Vector2(-0.20f, 0.40f), new Vector2(0.05f, -0.10f), 0.025f)));
            return Over(Outlined(Color.Lerp(Rock, RockLight, Mathf.Clamp01(0.4f + (p.y * 0.5f))), d), crack);
        }

        private static Color PaintBerryBush(Vector2 p, bool ready)
        {
            var bush = Mathf.Min(Circle(p, new Vector2(-0.30f, -0.20f), 0.45f), Mathf.Min(Circle(p, new Vector2(0.30f, -0.20f), 0.45f), Circle(p, new Vector2(0f, 0.20f), 0.48f)));
            var c = Outlined(Color.Lerp(Leaf, LeafLight, 0.4f), bush);
            if (!ready) { return c; }
            foreach (var at in new[] { new Vector2(-0.35f, -0.10f), new Vector2(0.25f, 0.25f), new Vector2(0.35f, -0.35f), new Vector2(-0.05f, -0.40f), new Vector2(-0.15f, 0.40f) })
            {
                c = Over(c, Outlined(Berry, Circle(p, at, 0.13f)));
            }

            return c;
        }

        private static Color PaintStump(Vector2 p)
        {
            var side = Outlined(WoodDark, Rect2(p, new Vector2(0f, -0.35f), new Vector2(0.45f, 0.30f)));
            var top = Outlined(new Color(0.86f, 0.70f, 0.46f, 1f), Ellipse(p, new Vector2(0f, -0.05f), new Vector2(0.45f, 0.20f)));
            return Over(side, top);
        }
    }
}
