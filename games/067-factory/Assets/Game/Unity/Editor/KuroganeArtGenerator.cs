#nullable enable
using System;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Terrain = Game.Core.Terrain;

namespace Game.Unity.Editor
{
    /// <summary>
    /// くろがね工房の絵を PNG で作って取り込む：地面（既定の地図の床・鉱床・壁・納品口を 1 マス 32 px で描いたスプライト）と、
    /// タイル帳（<see cref="KuroganeAtlas"/> の割り付けで建物・物・印を描いたテクスチャ）。形は符号付き距離で縁を滑らかにする。既にある PNG は上書きしない。
    /// </summary>
    public static class KuroganeArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string GroundFile = "Ground.png";
        public const string AtlasFile = "Atlas.png";
        public const int GroundPpu = 32;

        private static readonly Color Floor = new(0.27f, 0.28f, 0.30f, 1f);
        private static readonly Color FloorLine = new(0.23f, 0.24f, 0.26f, 1f);
        private static readonly Color IronBase = new(0.36f, 0.40f, 0.47f, 1f);
        private static readonly Color IronFleck = new(0.62f, 0.68f, 0.76f, 1f);
        private static readonly Color CopperBase = new(0.45f, 0.31f, 0.22f, 1f);
        private static readonly Color CopperFleck = new(0.86f, 0.52f, 0.28f, 1f);
        private static readonly Color Wall = new(0.13f, 0.13f, 0.15f, 1f);
        private static readonly Color WallLine = new(0.20f, 0.20f, 0.23f, 1f);
        private static readonly Color Pad = new(0.20f, 0.42f, 0.33f, 1f);
        private static readonly Color PadMark = new(0.55f, 0.88f, 0.66f, 1f);

        private static readonly Color Ink = new(0.10f, 0.10f, 0.12f, 1f);
        private static readonly Color BeltBody = new(0.33f, 0.34f, 0.37f, 1f);
        private static readonly Color BeltRail = new(0.20f, 0.20f, 0.23f, 1f);
        private static readonly Color Chevron = new(0.85f, 0.78f, 0.45f, 1f);

        [MenuItem("Game/Rebuild Kurogane Art")]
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
            var map = FactoryRules.Default.Map;
            Write(GroundFile, map.Width * GroundPpu, map.Height * GroundPpu, t => PaintGround(t, map));
            Write(AtlasFile, KuroganeAtlas.Size, KuroganeAtlas.Size, PaintAtlas);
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

        private static void PaintGround(Texture2D t, FactoryMap map)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var cx = x / GroundPpu;
                    var cy = y / GroundPpu;
                    var lx = x % GroundPpu;
                    var ly = y % GroundPpu;
                    var edge = lx == 0 || ly == 0;
                    var terrain = map.TerrainAt(map.CellOf(cx, cy));
                    var n = Noise(x, y, 1);
                    var c = terrain switch
                    {
                        Terrain.IronOre => n > 0.86f ? IronFleck : Color.Lerp(IronBase, IronBase * 0.85f, Noise(x / 3, y / 3, 2)),
                        Terrain.CopperOre => n > 0.86f ? CopperFleck : Color.Lerp(CopperBase, CopperBase * 0.85f, Noise(x / 3, y / 3, 3)),
                        Terrain.Wall => (ly % 8 == 0 || ((lx + (ly / 8 % 2 * 8)) % 16 == 0)) ? WallLine : Wall,
                        Terrain.Delivery => DeliveryPixel(lx, ly),
                        _ => edge ? FloorLine : Color.Lerp(Floor, Floor * 0.95f, n),
                    };
                    c.a = 1f;
                    t.SetPixel(x, y, c);
                }
            }
        }

        /// <summary>納品口：緑の台に明るい枠と下向きの矢印（受け取る口）。</summary>
        private static Color DeliveryPixel(int lx, int ly)
        {
            var p = new Vector2((lx + 0.5f) / GroundPpu * 2f - 1f, (ly + 0.5f) / GroundPpu * 2f - 1f);
            var frame = Mathf.Abs(Box(p, 0.84f)) < 0.07f;
            var arrow = p.y < 0.35f && Mathf.Abs(p.x) < (p.y + 0.45f) * 0.6f;
            return frame ? PadMark : arrow ? Color.Lerp(Pad, PadMark, 0.55f) : Pad;
        }

        // ---- タイル帳 ----

        private static void PaintAtlas(Texture2D t)
        {
            Tile(t, KuroganeAtlas.Belt, PaintBelt);
            Tile(t, KuroganeAtlas.Splitter, PaintSplitter);
            Tile(t, KuroganeAtlas.Miner, p => Machine(p, new Color(0.78f, 0.62f, 0.20f, 1f), MinerMark(p)));
            Tile(t, KuroganeAtlas.Smelter, p => Machine(p, new Color(0.62f, 0.27f, 0.20f, 1f), SmelterMark(p)));
            Tile(t, KuroganeAtlas.Assembler, p => Machine(p, new Color(0.26f, 0.44f, 0.62f, 1f), AssemblerMark(p)));
            Tile(t, KuroganeAtlas.Solid, _ => Color.white);
            Tile(t, KuroganeAtlas.Dot, p => Alpha(Color.white, p.magnitude - 0.8f));
            Tile(t, KuroganeAtlas.Frame, p => Alpha(Color.white, Mathf.Abs(Box(p, 0.92f)) - 0.07f));
            Tile(t, KuroganeAtlas.ItemTile(ItemKind.IronOre), p => Ore(p, new Color(0.58f, 0.62f, 0.70f, 1f), 11));
            Tile(t, KuroganeAtlas.ItemTile(ItemKind.CopperOre), p => Ore(p, new Color(0.88f, 0.52f, 0.26f, 1f), 12));
            Tile(t, KuroganeAtlas.ItemTile(ItemKind.IronPlate), p => Plate(p, new Color(0.84f, 0.87f, 0.92f, 1f)));
            Tile(t, KuroganeAtlas.ItemTile(ItemKind.CopperPlate), p => Plate(p, new Color(0.95f, 0.60f, 0.34f, 1f)));
            Tile(t, KuroganeAtlas.ItemTile(ItemKind.Product), PaintProduct);
        }

        /// <summary>タイル 1 枚を [-1, 1] の座標の関数で描く（上が y の正）。</summary>
        private static void Tile(Texture2D t, int tile, Func<Vector2, Color> paint)
        {
            var o = KuroganeAtlas.Origin(tile);
            const int n = KuroganeAtlas.Tile;
            for (var y = 0; y < n; y++)
            {
                for (var x = 0; x < n; x++)
                {
                    var p = new Vector2(((x + 0.5f) / n * 2f) - 1f, ((y + 0.5f) / n * 2f) - 1f);
                    t.SetPixel(o.x + x, o.y + y, paint(p));
                }
            }
        }

        /// <summary>距離 <paramref name="d"/>（[-1, 1] の座標、内側が負）から縁を滑らかにした色。</summary>
        private static Color Alpha(Color c, float d)
        {
            c.a *= Mathf.Clamp01(0.5f - (d * KuroganeAtlas.Tile / 2f));
            return c;
        }

        private static float Box(Vector2 p, float half) => Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y)) - half;

        private static float RoundBox(Vector2 p, float half, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x) - half + radius, Mathf.Abs(p.y) - half + radius);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        /// <summary>上を向いた山形（∧）の距離。</summary>
        private static float ChevronDist(Vector2 p, float y0, float width)
        {
            var d = Mathf.Abs(p.y - y0 + (Mathf.Abs(p.x) * 0.9f)) - width;
            return Mathf.Max(d, Mathf.Abs(p.x) - 0.5f);
        }

        /// <summary>コンベヤ：両側の縁と、上（進む向き）を指す山形 2 つ。</summary>
        private static Color PaintBelt(Vector2 p)
        {
            if (Mathf.Abs(p.x) > 0.80f) { return BeltRail; }
            var chevron = Mathf.Min(ChevronDist(p, 0.45f, 0.11f), ChevronDist(p, -0.25f, 0.11f));
            return Color.Lerp(BeltBody, Chevron, Mathf.Clamp01(0.5f - (chevron * KuroganeAtlas.Tile / 2f)));
        }

        /// <summary>分岐：後ろ（下）から入り、左右へ出る矢印。</summary>
        private static Color PaintSplitter(Vector2 p)
        {
            var body = Color.Lerp(BeltBody, new Color(0.42f, 0.36f, 0.48f, 1f), 0.6f);
            var c = Alpha(body, RoundBox(p, 0.94f, 0.12f));
            var stem = Mathf.Max(Mathf.Abs(p.x) - 0.11f, Mathf.Abs(p.y + 0.35f) - 0.45f);
            var bar = Mathf.Max(Mathf.Abs(p.y - 0.05f) - 0.11f, Mathf.Abs(p.x) - 0.55f);
            var leftHead = Mathf.Max(Mathf.Abs(p.y - 0.05f) - (0.32f - ((-p.x - 0.55f) * 1.1f)), Mathf.Abs(p.x + 0.70f) - 0.16f);
            var rightHead = Mathf.Max(Mathf.Abs(p.y - 0.05f) - (0.32f - ((p.x - 0.55f) * 1.1f)), Mathf.Abs(p.x - 0.70f) - 0.16f);
            var mark = Mathf.Min(Mathf.Min(stem, bar), Mathf.Min(leftHead, rightHead));
            var m = Mathf.Clamp01(0.5f - (mark * KuroganeAtlas.Tile / 2f));
            return new Color(Mathf.Lerp(c.r, Chevron.r, m), Mathf.Lerp(c.g, Chevron.g, m), Mathf.Lerp(c.b, Chevron.b, m), Mathf.Max(c.a, m));
        }

        /// <summary>機械の共通の形：角の丸い本体と濃い縁、上（出口）の切り欠き。中の印は <paramref name="mark"/>（0〜1）で明るく描く。</summary>
        private static Color Machine(Vector2 p, Color body, float mark)
        {
            var d = RoundBox(p, 0.92f, 0.16f);
            var inner = RoundBox(p, 0.80f, 0.10f);
            var c = Color.Lerp(Ink, body, Mathf.Clamp01(0.5f - (inner * KuroganeAtlas.Tile / 2f)));
            c = Color.Lerp(c, Color.Lerp(body, Color.white, 0.7f), mark);

            // 出口：上の辺の中央に明るい口
            var mouth = Mathf.Max(Mathf.Abs(p.x) - 0.28f, Mathf.Abs(p.y - 0.86f) - 0.08f);
            c = Color.Lerp(c, Chevron, Mathf.Clamp01(0.5f - (mouth * KuroganeAtlas.Tile / 2f)));
            return Alpha(c, d);
        }

        private static float Soft(float d) => Mathf.Clamp01(0.5f - (d * KuroganeAtlas.Tile / 2f));

        /// <summary>採掘機：ドリルの円と十字。</summary>
        private static float MinerMark(Vector2 p)
        {
            var ring = Mathf.Abs(p.magnitude - 0.40f) - 0.07f;
            var cross = Mathf.Min(Mathf.Max(Mathf.Abs(p.x) - 0.06f, Mathf.Abs(p.y) - 0.32f), Mathf.Max(Mathf.Abs(p.y) - 0.06f, Mathf.Abs(p.x) - 0.32f));
            return Soft(Mathf.Min(ring, cross)) * 0.8f;
        }

        /// <summary>精錬炉：炉の窓（下が光る）。</summary>
        private static float SmelterMark(Vector2 p)
        {
            var window = RoundBox(p - new Vector2(0f, -0.15f), 0.36f, 0.14f);
            return Soft(window) * Mathf.Clamp01(0.55f - (p.y * 0.6f));
        }

        /// <summary>組立機：歯車。</summary>
        private static float AssemblerMark(Vector2 p)
        {
            var angle = Mathf.Atan2(p.y, p.x);
            var r = 0.36f + (0.08f * Mathf.Sign(Mathf.Sin(angle * 8f)));
            var gear = p.magnitude - r;
            var hole = 0.12f - p.magnitude;
            return Soft(Mathf.Max(gear, hole)) * 0.85f;
        }

        /// <summary>鉱石：ごつごつした塊と斑点。</summary>
        private static Color Ore(Vector2 p, Color c, int salt)
        {
            var angle = Mathf.Atan2(p.y, p.x);
            var r = 0.78f + (0.08f * Mathf.Sin(angle * 5f)) + (0.05f * Mathf.Sin((angle * 3f) + 1f));
            var d = p.magnitude - r;
            var fleck = Noise(Mathf.FloorToInt((p.x + 1f) * 10f), Mathf.FloorToInt((p.y + 1f) * 10f), salt) > 0.7f;
            var shade = Color.Lerp(c * 0.6f, c, Mathf.Clamp01(0.6f + (p.y * 0.4f) - (p.x * 0.2f)));
            var col = fleck ? Color.Lerp(shade, Color.white, 0.25f) : shade;
            col.a = 1f;
            var edge = Color.Lerp(Ink, col, Soft(d + 0.10f));
            return Alpha(edge, d);
        }

        /// <summary>板：明るい面と斜めの光。</summary>
        private static Color Plate(Vector2 p, Color c)
        {
            var d = RoundBox(p, 0.80f, 0.12f);
            var shine = Mathf.Abs(p.x + p.y - 0.4f) < 0.14f ? 0.35f : 0f;
            var col = Color.Lerp(c * 0.85f, Color.white, shine);
            col.a = 1f;
            var edge = Color.Lerp(Ink, col, Soft(d + 0.10f));
            return Alpha(edge, d);
        }

        /// <summary>製品：濃い青緑の箱に金の歯車。</summary>
        private static Color PaintProduct(Vector2 p)
        {
            var d = RoundBox(p, 0.86f, 0.18f);
            var body = new Color(0.12f, 0.46f, 0.50f, 1f);
            var gold = new Color(1f, 0.80f, 0.30f, 1f);
            var angle = Mathf.Atan2(p.y, p.x);
            var r = 0.46f + (0.10f * Mathf.Sign(Mathf.Sin(angle * 6f)));
            var gear = Mathf.Max(p.magnitude - r, 0.16f - p.magnitude);
            var col = Color.Lerp(body, gold, Soft(gear));
            var edge = Color.Lerp(Ink, col, Soft(d + 0.10f));
            return Alpha(edge, d);
        }
    }
}
