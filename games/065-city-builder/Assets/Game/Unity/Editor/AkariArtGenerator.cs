#nullable enable
using System;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// あかり町のドット絵（1 マス 16 px）を PNG で作ってスプライト（16 px = 1 単位、点補間）として取り込み、
    /// 各スプライトの Tile アセットと、それらを束ねる <see cref="AkariTileSet"/> を作る。既にある PNG・Tile は上書きしない。
    /// </summary>
    public static class AkariArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string TileDir = ArtDir + "Tiles/";
        public const string TileSetPath = "Assets/Game/Unity/AkariTileSet.asset";
        public const int Px = 16;

        private static readonly Color32 Clear = new(0, 0, 0, 0);
        private static readonly Color32 Asphalt = new(66, 70, 82, 255);
        private static readonly Color32 Curb = new(120, 124, 136, 255);
        private static readonly Color32 Dash = new(236, 220, 150, 255);
        private static readonly Color32 Wire = new(36, 28, 22, 255);
        private static readonly Color32 Pole = new(110, 74, 40, 255);
        private static readonly Color32 Lit = new(255, 226, 112, 255);
        private static readonly Color32 Dark = new(52, 60, 82, 255);
        private static readonly Color32 Ink = new(30, 30, 40, 255);
        private static readonly Color32[] ZoneColors = { new(110, 214, 110, 255), new(110, 170, 255, 255), new(255, 196, 76, 255) };

        private static readonly string[] Kinds = { "Res", "Com", "Ind" };

        public static string LandFile(int i) => $"Land_{i}.png";

        public static string RoadFile(int mask) => $"Road_{mask:D2}.png";

        public static string LineFile(int mask) => $"Line_{mask:D2}.png";

        public static string LotFile(int kind) => $"Lot_{Kinds[kind]}.png";

        public static string BuildingFile(int kind, int level, bool lit) => $"Bld_{Kinds[kind]}_{level}{(lit ? "_lit" : "")}.png";

        public const string PlantFile = "Plant.png";
        public const string NoPowerFile = "Icon_NoPower.png";
        public const string NoRoadFile = "Icon_NoRoad.png";
        public const string NoCommuteFile = "Icon_NoCommute.png";
        public const string SquareFile = "Square.png";
        public const string FrameFile = "Frame.png";

        [MenuItem("Game/Rebuild Akari Art")]
        public static void RebuildAll()
        {
            if (Directory.Exists(ArtDir))
            {
                foreach (var f in Directory.GetFiles(ArtDir, "*.png")) { File.Delete(f); }
            }

            if (Directory.Exists(TileDir))
            {
                foreach (var f in Directory.GetFiles(TileDir, "*.asset")) { AssetDatabase.DeleteAsset(f.Replace('\\', '/')); }
            }

            AssetDatabase.DeleteAsset(TileSetPath);
            AssetDatabase.Refresh();
            GenerateIfMissing();
        }

        /// <summary>足りない PNG・Tile・タイルの組を作り、タイルの組を返す。</summary>
        public static AkariTileSet GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            Directory.CreateDirectory(TileDir);
            var created = false;
            for (var i = 0; i < 4; i++)
            {
                var k = i;
                created |= Write(LandFile(k), t => PaintLand(t, k));
            }

            for (var m = 0; m < AkariTileSet.Masks; m++)
            {
                var mask = m;
                created |= Write(RoadFile(mask), t => PaintRoad(t, mask));
                created |= Write(LineFile(mask), t => PaintLine(t, mask));
            }

            for (var k = 0; k < Zones.Count; k++)
            {
                var kind = k;
                created |= Write(LotFile(kind), t => PaintLot(t, kind));
                for (var level = 1; level < CityConfig.Levels; level++)
                {
                    var lv = level;
                    created |= Write(BuildingFile(kind, lv, false), t => PaintBuilding(t, kind, lv, false));
                    created |= Write(BuildingFile(kind, lv, true), t => PaintBuilding(t, kind, lv, true));
                }
            }

            created |= Write(PlantFile, PaintPlant, 2 * Px, 2 * Px);
            created |= Write(NoPowerFile, PaintNoPower);
            created |= Write(NoRoadFile, PaintNoRoad);
            created |= Write(NoCommuteFile, PaintNoCommute);
            created |= Write(SquareFile, t => Rect(t, 0, 0, Px, Px, new Color32(255, 255, 255, 255)));
            created |= Write(FrameFile, PaintFrame);
            if (created) { AssetDatabase.Refresh(); }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ArtDir.TrimEnd('/') }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                Configure(path, Path.GetFileName(path) == PlantFile ? new Vector2(0.25f, 0.25f) : new Vector2(0.5f, 0.5f));
            }

            var set = AssetDatabase.LoadAssetAtPath<AkariTileSet>(TileSetPath);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<AkariTileSet>();
                AssetDatabase.CreateAsset(set, TileSetPath);
            }

            for (var i = 0; i < 4; i++) { set.Land[i] = TileOf(LandFile(i)); }
            for (var m = 0; m < AkariTileSet.Masks; m++)
            {
                set.Road[m] = TileOf(RoadFile(m));
                set.Line[m] = TileOf(LineFile(m));
            }

            for (var k = 0; k < Zones.Count; k++)
            {
                set.Lot[k] = TileOf(LotFile(k));
                for (var level = 1; level < CityConfig.Levels; level++)
                {
                    set.Building[AkariTileSet.BuildingIndex(k, level, false)] = TileOf(BuildingFile(k, level, false));
                    set.Building[AkariTileSet.BuildingIndex(k, level, true)] = TileOf(BuildingFile(k, level, true));
                }
            }

            set.Plant = TileOf(PlantFile);
            set.NoPower = TileOf(NoPowerFile);
            set.NoRoad = TileOf(NoRoadFile);
            set.NoCommute = TileOf(NoCommuteFile);
            set.Square = TileOf(SquareFile, colorable: true);
            set.Frame = TileOf(FrameFile);
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            var missing = set.Missing();
            if (missing != null) { throw new InvalidOperationException("タイルの組を作れません：" + missing); }
            return set;
        }

        private static Tile TileOf(string png, bool colorable = false)
        {
            var path = TileDir + Path.GetFileNameWithoutExtension(png) + ".asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
            if (tile != null) { return tile; }
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(ArtDir + png);
            if (sprite == null) { throw new InvalidOperationException($"スプライトがありません: {ArtDir + png}"); }
            tile = ScriptableObject.CreateInstance<Tile>();
            tile.sprite = sprite;
            tile.colliderType = Tile.ColliderType.None;

            // 色を付けて使う正方形だけ、Tilemap.SetColor を効かせる
            tile.flags = colorable ? TileFlags.None : TileFlags.LockColor | TileFlags.LockTransform;
            AssetDatabase.CreateAsset(tile, path);
            return tile;
        }

        private static bool Write(string file, Action<Texture2D> paint, int width = Px, int height = Px)
        {
            var path = ArtDir + file;
            if (File.Exists(path)) { return false; }
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (var i = 0; i < pixels.Length; i++) { pixels[i] = Clear; }
            tex.SetPixels32(pixels);
            paint(tex);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return true;
        }

        private static void Configure(string path, Vector2 pivot)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) { return; }
            var dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, Px)) { importer.spritePixelsPerUnit = Px; dirty = true; }
            if (importer.filterMode != FilterMode.Point) { importer.filterMode = FilterMode.Point; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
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

        // ---- 描く道具 ----

        private static void Set(Texture2D t, int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= t.width || y >= t.height) { return; }
            t.SetPixel(x, y, c);
        }

        private static void Rect(Texture2D t, int x, int y, int w, int h, Color32 c)
        {
            for (var j = y; j < y + h; j++)
            {
                for (var i = x; i < x + w; i++) { Set(t, i, j, c); }
            }
        }

        private static Color32 Shade(Color32 c, float k) => new((byte)Mathf.Clamp(c.r * k, 0, 255), (byte)Mathf.Clamp(c.g * k, 0, 255), (byte)Mathf.Clamp(c.b * k, 0, 255), c.a);

        private static int Hash(int x, int y, int salt) => (((x * 73856093) ^ (y * 19349663) ^ (salt * 83492791)) & 0x7fffffff) % 100;

        // ---- 地面 ----

        private static void PaintLand(Texture2D t, int kind)
        {
            var water = kind >= 2;
            var baseColor = water ? new Color32(48, 92, 168, 255) : new Color32(78, 140, 74, 255);
            if ((kind & 1) == 1) { baseColor = Shade(baseColor, 0.95f); }
            Rect(t, 0, 0, Px, Px, baseColor);
            for (var y = 0; y < Px; y++)
            {
                for (var x = 0; x < Px; x++)
                {
                    var h = Hash(x, y, kind);
                    if (water)
                    {
                        if ((y + kind) % 5 == 0 && (x + y) % 6 < 3) { Set(t, x, y, new Color32(96, 150, 220, 255)); }
                    }
                    else if (h < 8)
                    {
                        Set(t, x, y, new Color32(98, 164, 86, 255));
                    }
                    else if (h < 13)
                    {
                        Set(t, x, y, new Color32(62, 118, 62, 255));
                    }
                }
            }
        }

        // ---- 道路と電線（上 1・右 2・下 4・左 8） ----

        private static void PaintRoad(Texture2D t, int mask)
        {
            void Arm(int x, int y, int w, int h) => Rect(t, x, y, w, h, Asphalt);
            Arm(3, 3, 10, 10);
            if ((mask & 1) != 0) { Arm(3, 13, 10, 3); }
            if ((mask & 2) != 0) { Arm(13, 3, 3, 10); }
            if ((mask & 4) != 0) { Arm(3, 0, 10, 3); }
            if ((mask & 8) != 0) { Arm(0, 3, 3, 10); }

            // 縁石
            for (var i = 0; i < Px; i++)
            {
                for (var j = 0; j < Px; j++)
                {
                    if (!Same(t, i, j, Asphalt)) { continue; }
                    if (!Same(t, i - 1, j, Asphalt) || !Same(t, i + 1, j, Asphalt) || !Same(t, i, j - 1, Asphalt) || !Same(t, i, j + 1, Asphalt))
                    {
                        if (i > 0 && j > 0 && i < Px - 1 && j < Px - 1) { Set(t, i, j, Curb); }
                    }
                }
            }

            // 中央の破線
            if ((mask & (1 | 4)) != 0 && (mask & (2 | 8)) == 0)
            {
                for (var y = 0; y < Px; y += 4) { Rect(t, 7, y, 2, 2, Dash); }
            }
            else if ((mask & (2 | 8)) != 0 && (mask & (1 | 4)) == 0)
            {
                for (var x = 0; x < Px; x += 4) { Rect(t, x, 7, 2, 2, Dash); }
            }
        }

        private static bool Same(Texture2D t, int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= t.width || y >= t.height) { return true; }
            Color32 p = t.GetPixel(x, y);
            return p.r == c.r && p.g == c.g && p.b == c.b && p.a == c.a;
        }

        private static void PaintLine(Texture2D t, int mask)
        {
            // 電線は少し右上にずらし、道路の破線と重ならないようにする
            const int c = 10;
            if ((mask & 1) != 0) { Rect(t, c, c, 1, Px - c, Wire); }
            if ((mask & 2) != 0) { Rect(t, c, c, Px - c, 1, Wire); }
            if ((mask & 4) != 0) { Rect(t, c, 0, 1, c + 1, Wire); }
            if ((mask & 8) != 0) { Rect(t, 0, c, c + 1, 1, Wire); }
            Rect(t, c - 1, c - 1, 3, 3, Pole);
            Rect(t, c, c, 1, 1, new Color32(240, 210, 120, 255));
        }

        // ---- 区画と建物 ----

        private static void PaintLot(Texture2D t, int kind)
        {
            var z = ZoneColors[kind];
            Rect(t, 1, 1, Px - 2, Px - 2, new Color32(z.r, z.g, z.b, 50));
            for (var i = 1; i < Px - 1; i++)
            {
                if (i % 3 == 0) { continue; }
                Set(t, i, 1, z);
                Set(t, i, Px - 2, z);
                Set(t, 1, i, z);
                Set(t, Px - 2, i, z);
            }
        }

        private static void Windows(Texture2D t, int x0, int y0, int cols, int rows, int dx, int dy, bool lit, int salt)
        {
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var on = lit && Hash(c, r, salt) < 85;
                    Rect(t, x0 + (c * dx), y0 + (r * dy), 1, 1, on ? Lit : Dark);
                }
            }
        }

        private static void PaintBuilding(Texture2D t, int kind, int level, bool lit)
        {
            var z = ZoneColors[kind];

            // 区画の色の敷地
            Rect(t, 0, 0, Px, Px, new Color32(z.r, z.g, z.b, 70));
            Rect(t, 0, 0, Px, 1, z);
            switch (kind)
            {
                case Zones.Residential:
                    PaintHome(t, level, lit);
                    break;
                case Zones.Commercial:
                    PaintShop(t, level, lit);
                    break;
                default:
                    PaintFactory(t, level, lit);
                    break;
            }
        }

        private static void PaintHome(Texture2D t, int level, bool lit)
        {
            var wall = new Color32(236, 222, 190, 255);
            var roof = new Color32(190, 72, 60, 255);
            if (level == 1)
            {
                Rect(t, 4, 2, 8, 6, wall);
                for (var i = 0; i < 5; i++) { Rect(t, 3 + i, 8 + i, 10 - (2 * i), 1, roof); }
                Rect(t, 7, 2, 2, 3, Ink);
                Windows(t, 5, 5, 2, 1, 5, 0, lit, 1);
            }
            else if (level == 2)
            {
                Rect(t, 1, 2, 7, 6, wall);
                Rect(t, 8, 2, 7, 8, Shade(wall, 0.9f));
                for (var i = 0; i < 4; i++) { Rect(t, 0 + i, 8 + i, 9 - (2 * i), 1, roof); }
                for (var i = 0; i < 4; i++) { Rect(t, 7 + i, 10 + i, 9 - (2 * i), 1, Shade(roof, 0.85f)); }
                Windows(t, 3, 4, 2, 1, 3, 0, lit, 2);
                Windows(t, 10, 4, 2, 2, 3, 3, lit, 3);
            }
            else
            {
                Rect(t, 2, 1, 12, 14, new Color32(214, 196, 170, 255));
                Rect(t, 2, 14, 12, 1, Shade(roof, 0.8f));
                Windows(t, 4, 3, 4, 5, 2, 2, lit, 4);
            }
        }

        private static void PaintShop(Texture2D t, int level, bool lit)
        {
            var wall = new Color32(220, 226, 236, 255);
            var awning = new Color32(70, 120, 220, 255);
            if (level == 1)
            {
                Rect(t, 3, 2, 10, 7, wall);
                for (var x = 3; x < 13; x++) { Rect(t, x, 9, 1, 2, (x & 1) == 0 ? awning : new Color32(240, 240, 250, 255)); }
                Rect(t, 4, 3, 8, 3, lit ? Lit : Dark);
            }
            else if (level == 2)
            {
                Rect(t, 1, 2, 14, 10, wall);
                Rect(t, 1, 12, 14, 2, awning);
                Rect(t, 2, 3, 12, 3, lit ? Lit : Dark);
                Windows(t, 3, 8, 5, 1, 2, 0, lit, 5);
            }
            else
            {
                Rect(t, 3, 1, 10, 15, new Color32(90, 140, 200, 255));
                Rect(t, 3, 15, 10, 1, new Color32(60, 90, 150, 255));
                Windows(t, 4, 3, 4, 6, 2, 2, lit, 6);
            }
        }

        private static void PaintFactory(Texture2D t, int level, bool lit)
        {
            var wall = new Color32(150, 146, 138, 255);
            var roof = new Color32(110, 104, 96, 255);
            if (level == 1)
            {
                Rect(t, 2, 2, 12, 6, wall);
                for (var x = 2; x < 14; x += 4) { Rect(t, x, 8, 4, 1, roof); Rect(t, x + 2, 9, 2, 1, roof); }
                Windows(t, 4, 4, 3, 1, 3, 0, lit, 7);
            }
            else if (level == 2)
            {
                Rect(t, 1, 2, 11, 8, wall);
                Rect(t, 12, 2, 2, 12, new Color32(170, 80, 60, 255));
                Rect(t, 12, 14, 2, 1, new Color32(220, 220, 220, 255));
                Windows(t, 3, 4, 4, 2, 2, 3, lit, 8);
            }
            else
            {
                Rect(t, 1, 1, 14, 9, wall);
                Rect(t, 3, 10, 2, 5, new Color32(170, 80, 60, 255));
                Rect(t, 9, 10, 2, 5, new Color32(170, 80, 60, 255));
                Rect(t, 2, 15, 4, 1, new Color32(220, 220, 220, 255));
                Rect(t, 8, 15, 4, 1, new Color32(220, 220, 220, 255));
                Windows(t, 3, 3, 6, 2, 2, 3, lit, 9);
            }
        }

        private static void PaintPlant(Texture2D t)
        {
            var size = 2 * Px;
            Rect(t, 0, 0, size, size, new Color32(120, 120, 130, 120));
            Rect(t, 2, 2, 18, 12, new Color32(176, 172, 160, 255));
            Rect(t, 2, 14, 18, 2, new Color32(120, 116, 108, 255));

            // 冷却塔 2 本
            for (var k = 0; k < 2; k++)
            {
                var x0 = 21 + (k * 5);
                Rect(t, x0, 2, 4, 20, new Color32(206, 206, 212, 255));
                Rect(t, x0, 22, 4, 1, new Color32(160, 160, 170, 255));
                Rect(t, x0 + 1, 24, 2, 3, new Color32(235, 235, 240, 180));
            }

            // 稲妻の看板
            Rect(t, 5, 17, 11, 11, new Color32(40, 40, 52, 255));
            var bolt = new Color32(255, 220, 60, 255);
            Rect(t, 10, 25, 3, 2, bolt);
            Rect(t, 9, 23, 3, 2, bolt);
            Rect(t, 8, 21, 5, 2, bolt);
            Rect(t, 10, 19, 2, 2, bolt);
            Rect(t, 9, 18, 2, 1, bolt);
            Windows(t, 4, 5, 6, 2, 2, 4, true, 10);
        }

        private static void Badge(Texture2D t, Color32 bg)
        {
            for (var y = 8; y < 16; y++)
            {
                for (var x = 8; x < 16; x++)
                {
                    var dx = x - 11.5f;
                    var dy = y - 11.5f;
                    if ((dx * dx) + (dy * dy) <= 15f) { Set(t, x, y, bg); }
                }
            }
        }

        private static void PaintNoPower(Texture2D t)
        {
            Badge(t, new Color32(200, 40, 40, 255));
            var bolt = new Color32(255, 230, 80, 255);
            Rect(t, 12, 14, 2, 1, bolt);
            Rect(t, 11, 12, 2, 2, bolt);
            Rect(t, 10, 11, 4, 1, bolt);
            Rect(t, 11, 9, 2, 2, bolt);
        }

        private static void PaintNoRoad(Texture2D t)
        {
            Badge(t, new Color32(230, 130, 30, 255));
            Rect(t, 10, 10, 4, 1, Ink);
            Rect(t, 10, 13, 4, 1, Ink);
            Rect(t, 11, 11, 2, 2, new Color32(255, 255, 255, 255));
        }

        private static void PaintNoCommute(Texture2D t)
        {
            Badge(t, new Color32(150, 80, 200, 255));
            Rect(t, 10, 10, 4, 3, new Color32(110, 70, 40, 255));
            Rect(t, 11, 13, 2, 1, new Color32(110, 70, 40, 255));
        }

        private static void PaintFrame(Texture2D t)
        {
            var c = new Color32(255, 255, 255, 255);
            for (var i = 0; i < Px; i++)
            {
                Set(t, i, 0, c);
                Set(t, i, Px - 1, c);
                Set(t, 0, i, c);
                Set(t, Px - 1, i, c);
            }
        }
    }
}
