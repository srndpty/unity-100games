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
    /// ゆらぎの野の絵を PNG で作って取り込む：地面（既定の地図のむき出しの土・岩・水を 1 マス 32 px で描いたスプライト。草は草の層が上に重ねる）と、
    /// タイル帳（<see cref="YuragiAtlas"/> の割り付けで草の房・草食・肉食・燃えさし・印を描いたテクスチャ）。形は符号付き距離で縁を滑らかにする。
    /// 草の房・枠・点は白で描き、描画で色を掛ける。既にある PNG は上書きしない。
    /// </summary>
    public static class YuragiArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string GroundFile = "Ground.png";
        public const string AtlasFile = "Atlas.png";
        public const int GroundPpu = 32;

        private static readonly Color Soil = new(0.50f, 0.40f, 0.27f, 1f);
        private static readonly Color SoilDark = new(0.42f, 0.33f, 0.22f, 1f);
        private static readonly Color Rock = new(0.46f, 0.46f, 0.48f, 1f);
        private static readonly Color RockLight = new(0.64f, 0.64f, 0.66f, 1f);
        private static readonly Color Water = new(0.20f, 0.42f, 0.68f, 1f);
        private static readonly Color WaterLight = new(0.48f, 0.68f, 0.90f, 1f);

        private static readonly Color Ink = new(0.12f, 0.10f, 0.08f, 1f);
        private static readonly Color Fur = new(0.96f, 0.90f, 0.74f, 1f);
        private static readonly Color FurShade = new(0.84f, 0.74f, 0.56f, 1f);
        private static readonly Color Pink = new(0.95f, 0.62f, 0.62f, 1f);
        private static readonly Color Fox = new(0.90f, 0.42f, 0.18f, 1f);
        private static readonly Color FoxDark = new(0.62f, 0.26f, 0.10f, 1f);
        private static readonly Color Cream = new(0.98f, 0.94f, 0.86f, 1f);

        [MenuItem("Game/Rebuild Yuragi Art")]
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
            var map = YuragiLayout.DefaultMap;
            Write(GroundFile, map.Width * GroundPpu, map.Height * GroundPpu, t => PaintGround(t, map));
            Write(AtlasFile, YuragiAtlas.Size, YuragiAtlas.Size, PaintAtlas);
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

        private static void PaintGround(Texture2D t, EcoMap map)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var cell = map.IndexOf(new IntGeometry.Vec2i(x / GroundPpu, y / GroundPpu));
                    var n = Noise(x, y, 1);
                    var ground = map.GroundAt(cell);
                    var c = ground switch
                    {
                        Ground.Rock => Color.Lerp(Rock, RockLight, Noise(x / 4, y / 4, 2) * 0.8f),
                        Ground.Water => Mathf.Sin((x * 0.35f) + (Mathf.Sin(y * 0.2f) * 2f)) > 0.92f ? WaterLight : Color.Lerp(Water, Water * 0.9f, n),
                        _ => Color.Lerp(Soil, SoilDark, Noise(x / 3, y / 3, 3) * 0.8f),
                    };
                    if (ground == Ground.Meadow && map.IsWaterside(cell)) { c = Color.Lerp(c, SoilDark * 0.85f, 0.35f); }
                    c.a = 1f;
                    t.SetPixel(x, y, c);
                }
            }
        }

        // ---- タイル帳 ----

        private static void PaintAtlas(Texture2D t)
        {
            Tile(t, YuragiAtlas.Solid, _ => Color.white);
            Tile(t, YuragiAtlas.Frame, p => Alpha(Color.white, Mathf.Abs(Box(p, 0.92f)) - 0.06f));
            Tile(t, YuragiAtlas.Herbivore, PaintHerbivore);
            Tile(t, YuragiAtlas.Carnivore, PaintCarnivore);
            Tile(t, YuragiAtlas.Tuft, PaintTuft);
            Tile(t, YuragiAtlas.Ember, PaintEmber);
            Tile(t, YuragiAtlas.Dot, p => Alpha(Color.white, Mathf.Abs(p.magnitude - 0.62f) - 0.16f));
            Tile(t, YuragiAtlas.Cross, p => Alpha(Color.white, Mathf.Min(Segment(p, new Vector2(-0.6f, -0.6f), new Vector2(0.6f, 0.6f), 0.12f), Segment(p, new Vector2(-0.6f, 0.6f), new Vector2(0.6f, -0.6f), 0.12f))));
        }

        /// <summary>タイル 1 枚を [-1, 1] の座標の関数で描く（上が y の正）。</summary>
        private static void Tile(Texture2D t, int tile, Func<Vector2, Color> paint)
        {
            var o = YuragiAtlas.Origin(tile);
            const int n = YuragiAtlas.Tile;
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < n; x++)
                {
                    var p = new Vector2(((x + 0.5f) / n * 2f) - 1f, ((y + 0.5f) / n * 2f) - 1f);
                    t.SetPixel(o.x + x, o.y + y, paint(p));
                }
            }
        }

        private static float Soft(float d) => Mathf.Clamp01(0.5f - (d * YuragiAtlas.Tile / 2f));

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

        private static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        private static float Ellipse(Vector2 p, Vector2 c, Vector2 r)
        {
            var q = new Vector2((p.x - c.x) / r.x, (p.y - c.y) / r.y);
            return (q.magnitude - 1f) * Mathf.Min(r.x, r.y);
        }

        /// <summary>線分 a–b からの距離から太さ <paramref name="w"/> を引いた値。</summary>
        private static float Segment(Vector2 p, Vector2 a, Vector2 b, float w)
        {
            var ab = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return (p - (a + (ab * t))).magnitude - w;
        }

        /// <summary>三角形 a–b–c の内側で負の距離（近似：3 辺の外向きの半平面の距離の最大）。</summary>
        private static float Triangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            // 反時計回りにそろえると、辺の右手の法線が外向きになる
            if ((((b.x - a.x) * (c.y - a.y)) - ((b.y - a.y) * (c.x - a.x))) < 0f) { (b, c) = (c, b); }
            static float Edge(Vector2 p, Vector2 u, Vector2 v)
            {
                var e = v - u;
                return Vector2.Dot(p - u, new Vector2(e.y, -e.x).normalized);
            }

            return Mathf.Max(Mathf.Max(Edge(p, a, b), Edge(p, b, c)), Edge(p, c, a));
        }

        /// <summary>草食：丸い体・長い耳・白い尾（ウサギに似た小動物）。</summary>
        private static Color PaintHerbivore(Vector2 p)
        {
            var body = Ellipse(p, new Vector2(0f, -0.25f), new Vector2(0.62f, 0.50f));
            var head = Circle(p, new Vector2(0.30f, 0.18f), 0.34f);
            var earL = Ellipse(p, new Vector2(0.12f, 0.66f), new Vector2(0.11f, 0.30f));
            var earR = Ellipse(p, new Vector2(0.40f, 0.64f), new Vector2(0.11f, 0.28f));
            var shape = Mathf.Min(Mathf.Min(body, head), Mathf.Min(earL, earR));
            var shade = Color.Lerp(FurShade, Fur, Mathf.Clamp01(0.6f + (p.y * 0.5f)));
            var c = Outlined(shade, shape);
            var tail = Outlined(Cream, Circle(p, new Vector2(-0.62f, -0.18f), 0.16f));
            c = Over(tail, c);
            var inner = Alpha(Pink, Mathf.Min(Ellipse(p, new Vector2(0.12f, 0.66f), new Vector2(0.04f, 0.18f)), Ellipse(p, new Vector2(0.40f, 0.64f), new Vector2(0.04f, 0.16f))));
            c = Over(c, inner);
            var eye = Alpha(Ink, Circle(p, new Vector2(0.40f, 0.22f), 0.06f));
            return Over(c, eye);
        }

        /// <summary>肉食：とがった耳・細い顔・ふさふさの尾（キツネに似た小動物）。</summary>
        private static Color PaintCarnivore(Vector2 p)
        {
            var body = Ellipse(p, new Vector2(-0.08f, -0.28f), new Vector2(0.56f, 0.38f));
            var head = Circle(p, new Vector2(0.38f, 0.14f), 0.30f);
            var snout = Ellipse(p, new Vector2(0.68f, 0.04f), new Vector2(0.24f, 0.12f));
            var earL = Triangle(p, new Vector2(0.16f, 0.30f), new Vector2(0.32f, 0.30f), new Vector2(0.20f, 0.74f));
            var earR = Triangle(p, new Vector2(0.40f, 0.32f), new Vector2(0.58f, 0.30f), new Vector2(0.52f, 0.74f));
            var tail = Ellipse(p, new Vector2(-0.66f, -0.02f), new Vector2(0.26f, 0.44f));
            var shape = Mathf.Min(Mathf.Min(Mathf.Min(body, head), Mathf.Min(snout, tail)), Mathf.Min(earL, earR));
            var c = Outlined(Color.Lerp(FoxDark, Fox, Mathf.Clamp01(0.55f + (p.y * 0.6f))), shape);
            var tip = Alpha(Cream, Mathf.Max(tail, -Circle(p, new Vector2(-0.66f, -0.18f), 0.40f)));
            var chest = Alpha(Cream, Mathf.Max(Ellipse(p, new Vector2(0.30f, -0.18f), new Vector2(0.22f, 0.18f)), body));
            c = Over(Over(c, tip), chest);
            var eye = Alpha(Ink, Circle(p, new Vector2(0.46f, 0.20f), 0.055f));
            var nose = Alpha(Ink, Circle(p, new Vector2(0.90f, 0.06f), 0.06f));
            return Over(Over(c, eye), nose);
        }

        /// <summary>草の房：マスいっぱいの細い葉（白で描き、描画で緑と濃さを掛ける）。下地は薄く塗ってマスを覆う。</summary>
        private static Color PaintTuft(Vector2 p)
        {
            var under = new Color(1f, 1f, 1f, 0.55f);
            var blades = 10f;
            for (var i = 0; i < 9; i++)
            {
                var x0 = -0.85f + (i * 0.21f);
                var lean = ((i % 3) - 1) * 0.12f;
                var top = 0.55f + ((i * 37 % 5) * 0.08f);
                blades = Mathf.Min(blades, Segment(p, new Vector2(x0, -0.95f), new Vector2(x0 + lean, top), 0.045f));
            }

            var c = Over(under, new Color(0.80f, 0.86f, 0.80f, Soft(blades)));
            return c;
        }

        /// <summary>燃えさし：黒い焦げに橙の火の粉。</summary>
        private static Color PaintEmber(Vector2 p)
        {
            var scorch = Alpha(new Color(0.12f, 0.08f, 0.06f, 0.85f), Circle(p, Vector2.zero, 0.85f));
            var sparks = Mathf.Min(Mathf.Min(Circle(p, new Vector2(-0.30f, 0.10f), 0.13f), Circle(p, new Vector2(0.25f, -0.20f), 0.11f)), Circle(p, new Vector2(0.10f, 0.35f), 0.09f));
            return Over(scorch, new Color(1f, 0.70f, 0.30f, Soft(sparks)));
        }
    }
}
