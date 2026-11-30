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
    /// 床と台の 1 枚絵（既定のキッチンの地図と食材 PNG から）、皿、2 人 × 4 方向の人物、対象の枠、ゲージ、焦げの警告を
    /// 32 × 32 のドット絵の PNG で作り、スプライト（1 単位 = 32 px、点補間）として取り込む。既にある PNG は上書きしない。
    /// </summary>
    public static class FutariArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const int PixelsPerUnit = 32;
        public const int Size = 32;

        public const string FloorFile = "Floor.png";
        public const string PlateFile = "Plate.png";
        public const string CursorFile = "Cursor.png";
        public const string GaugeFile = "Gauge.png";
        public const string WarnFile = "Warn.png";

        public static string FoodFile(string nodeId) => $"Food_{nodeId}.png";

        public static string ChefFile(int chef, int facing) => $"Chef{chef}_{facing}.png";

        private static readonly Color32 Clear = new(0, 0, 0, 0);
        private static readonly Color32 Outline = new(40, 28, 24, 255);

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            var book = FutariStage.Book;
            created |= Write(FloorFile, t => PaintFloor(t, book), StageLayout.Width * Size, StageLayout.Height * Size);
            created |= Write(PlateFile, PaintPlate);
            created |= Write(CursorFile, PaintCursor);
            created |= Write(GaugeFile, t => Rect(t, 0, 0, Size - 1, Size - 1, new Color32(255, 255, 255, 255)));
            created |= Write(WarnFile, PaintWarn);
            for (var c = 0; c < 2; c++)
            {
                for (var f = 0; f < FutariStage.Facings; f++)
                {
                    var chef = c;
                    var facing = f;
                    created |= Write(ChefFile(chef, facing), t => PaintChef(t, chef, facing));
                }
            }

            if (created) { AssetDatabase.Refresh(); }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ArtDir.TrimEnd('/') }))
            {
                Configure(AssetDatabase.GUIDToAssetPath(guid));
            }
        }

        [MenuItem("Game/Rebuild Futari Floor")]
        public static void RebuildFloor()
        {
            var book = FutariStage.Book;
            Write(FloorFile, t => PaintFloor(t, book), StageLayout.Width * Size, StageLayout.Height * Size, overwrite: true);
            AssetDatabase.ImportAsset(ArtDir + FloorFile);
        }

        private static bool Write(string file, Action<Texture2D> paint, int width = Size, int height = Size, bool overwrite = false)
        {
            var path = ArtDir + file;
            if (!overwrite && File.Exists(path)) { return false; }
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

        private static void Configure(string path)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) { return; }
            var dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (!Mathf.Approximately(importer.spritePixelsPerUnit, PixelsPerUnit)) { importer.spritePixelsPerUnit = PixelsPerUnit; dirty = true; }
            if (importer.filterMode != FilterMode.Point) { importer.filterMode = FilterMode.Point; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (dirty) { importer.SaveAndReimport(); }
        }

        // ---- 描く道具（y は下から） ----

        private static void Rect(Texture2D t, int x0, int y0, int x1, int y1, Color32 c)
        {
            for (var y = Math.Max(0, y0); y <= Math.Min(t.height - 1, y1); y++)
            {
                for (var x = Math.Max(0, x0); x <= Math.Min(t.width - 1, x1); x++) { t.SetPixel(x, y, c); }
            }
        }

        private static void Disc(Texture2D t, float cx, float cy, float r, Color32 c)
        {
            for (var y = (int)(cy - r - 1); y <= (int)(cy + r + 1); y++)
            {
                for (var x = (int)(cx - r - 1); x <= (int)(cx + r + 1); x++)
                {
                    if (x < 0 || y < 0 || x >= t.width || y >= t.height) { continue; }
                    var dx = x + 0.5f - cx;
                    var dy = y + 0.5f - cy;
                    if ((dx * dx) + (dy * dy) <= r * r) { t.SetPixel(x, y, c); }
                }
            }
        }

        private static void Ellipse(Texture2D t, float cx, float cy, float rx, float ry, Color32 c)
        {
            for (var y = (int)(cy - ry - 1); y <= (int)(cy + ry + 1); y++)
            {
                for (var x = (int)(cx - rx - 1); x <= (int)(cx + rx + 1); x++)
                {
                    if (x < 0 || y < 0 || x >= t.width || y >= t.height) { continue; }
                    var dx = (x + 0.5f - cx) / rx;
                    var dy = (y + 0.5f - cy) / ry;
                    if ((dx * dx) + (dy * dy) <= 1f) { t.SetPixel(x, y, c); }
                }
            }
        }

        private static void Frame(Texture2D t, int x0, int y0, int x1, int y1, Color32 c)
        {
            Rect(t, x0, y0, x1, y0, c);
            Rect(t, x0, y1, x1, y1, c);
            Rect(t, x0, y0, x0, y1, c);
            Rect(t, x1, y0, x1, y1, c);
        }

        private static int Noise(int x, int y, int salt)
        {
            unchecked
            {
                var h = (uint)((x * 73856093) ^ (y * 19349663) ^ (salt * 83492791));
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return (int)(h & 0xFF);
            }
        }

        // ---- 床と台 ----

        private static void PaintFloor(Texture2D t, RecipeBook book)
        {
            var rows = KitchenLayout.DefaultRows;
            var height = rows.Count;
            for (var top = 0; top < height; top++)
            {
                var row = height - 1 - top;
                for (var column = 0; column < rows[top].Length; column++)
                {
                    var c = rows[top][column];
                    var x0 = column * Size;
                    var y0 = row * Size;
                    switch (c)
                    {
                        case '.':
                        case '1':
                        case '2':
                            FloorTile(t, x0, y0, column, row);
                            break;
                        case '#':
                            Rect(t, x0, y0, x0 + Size - 1, y0 + Size - 1, new Color32(58, 48, 56, 255));
                            Rect(t, x0 + 2, y0 + 2, x0 + Size - 3, y0 + Size - 3, new Color32(72, 60, 70, 255));
                            break;
                        case '=':
                            Counter(t, x0, y0);
                            break;
                        case 'B':
                            Counter(t, x0, y0);
                            Rect(t, x0 + 5, y0 + 6, x0 + 26, y0 + 25, new Color32(222, 186, 132, 255));
                            Frame(t, x0 + 5, y0 + 6, x0 + 26, y0 + 25, new Color32(160, 118, 72, 255));
                            Rect(t, x0 + 9, y0 + 20, x0 + 22, y0 + 21, new Color32(190, 196, 206, 255));
                            Rect(t, x0 + 7, y0 + 20, x0 + 9, y0 + 21, new Color32(70, 46, 30, 255));
                            break;
                        case 'S':
                            Rect(t, x0 + 1, y0 + 1, x0 + Size - 2, y0 + Size - 2, new Color32(70, 72, 80, 255));
                            Frame(t, x0 + 1, y0 + 1, x0 + Size - 2, y0 + Size - 2, new Color32(36, 36, 44, 255));
                            Disc(t, x0 + 16, y0 + 16, 10, new Color32(32, 32, 38, 255));
                            Disc(t, x0 + 16, y0 + 16, 7, new Color32(96, 96, 108, 255));
                            Disc(t, x0 + 16, y0 + 16, 5, new Color32(32, 32, 38, 255));
                            Rect(t, x0 + 4, y0 + 3, x0 + 7, y0 + 5, new Color32(210, 70, 50, 255));
                            break;
                        case 'P':
                            Counter(t, x0, y0);
                            for (var k = 0; k < 3; k++)
                            {
                                Ellipse(t, x0 + 16, y0 + 11 + (k * 4), 11, 4, new Color32(170, 176, 190, 255));
                                Ellipse(t, x0 + 16, y0 + 12 + (k * 4), 10, 3, new Color32(246, 248, 252, 255));
                            }

                            break;
                        case 'W':
                            Rect(t, x0, y0, x0 + Size - 1, y0 + Size - 1, new Color32(170, 40, 46, 255));
                            Rect(t, x0 + 3, y0 + 3, x0 + Size - 4, y0 + Size - 4, new Color32(206, 64, 64, 255));
                            Rect(t, x0 + 6, y0 + 8, x0 + 25, y0 + 9, new Color32(250, 220, 120, 255));
                            Disc(t, x0 + 16, y0 + 18, 6, new Color32(250, 210, 90, 255));
                            Rect(t, x0 + 15, y0 + 24, x0 + 16, y0 + 25, new Color32(250, 210, 90, 255));
                            break;
                        case 'X':
                            FloorTile(t, x0, y0, column, row);
                            Rect(t, x0 + 5, y0 + 2, x0 + 26, y0 + 26, new Color32(96, 104, 110, 255));
                            Rect(t, x0 + 3, y0 + 25, x0 + 28, y0 + 29, new Color32(66, 72, 78, 255));
                            for (var k = 0; k < 3; k++) { Rect(t, x0 + 9 + (k * 6), y0 + 5, x0 + 10 + (k * 6), y0 + 22, new Color32(70, 76, 82, 255)); }
                            break;
                        default:
                            // 食材箱：木箱に中身の食材
                            Rect(t, x0 + 1, y0 + 1, x0 + Size - 2, y0 + Size - 2, new Color32(150, 98, 56, 255));
                            Frame(t, x0 + 1, y0 + 1, x0 + Size - 2, y0 + Size - 2, new Color32(96, 60, 32, 255));
                            Rect(t, x0 + 3, y0 + 3, x0 + Size - 4, y0 + 5, new Color32(120, 78, 42, 255));
                            var node = book.CrateNode(c);
                            if (node >= 0) { StampFood(t, book.NodeId(node), x0, y0); }
                            break;
                    }
                }
            }
        }

        private static void FloorTile(Texture2D t, int x0, int y0, int column, int row)
        {
            var light = (column + row) % 2 == 0;
            var baseColor = light ? new Color32(236, 226, 206, 255) : new Color32(222, 210, 188, 255);
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var n = Noise(x0 + x, y0 + y, 3) % 10;
                    var c = baseColor;
                    if (n == 0) { c = new Color32((byte)(c.r - 10), (byte)(c.g - 10), (byte)(c.b - 10), 255); }
                    if (x == 0 || y == 0) { c = new Color32(200, 188, 166, 255); }
                    t.SetPixel(x0 + x, y0 + y, c);
                }
            }
        }

        private static void Counter(Texture2D t, int x0, int y0)
        {
            Rect(t, x0, y0, x0 + Size - 1, y0 + Size - 1, new Color32(120, 86, 60, 255));
            Rect(t, x0 + 1, y0 + 3, x0 + Size - 2, y0 + Size - 2, new Color32(176, 136, 96, 255));
            for (var y = 4; y < Size - 2; y += 5) { Rect(t, x0 + 2, y0 + y, x0 + Size - 3, y0 + y, new Color32(160, 120, 84, 255)); }
        }

        // ---- 食材（32 × 32 の中、(ox, oy) からの位置に描く） ----

        private static void StampFood(Texture2D floor, string id, int ox, int oy)
        {
            var path = ArtDir + FoodFile(id);
            var icon = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            try
            {
                if (!icon.LoadImage(File.ReadAllBytes(path)) || icon.width != Size || icon.height != Size)
                {
                    throw new InvalidDataException($"食材の PNG は {Size} × {Size} が必要です: {path}");
                }

                for (var y = 0; y < Size; y++)
                {
                    for (var x = 0; x < Size; x++)
                    {
                        var pixel = icon.GetPixel(x, y);
                        if (pixel.a == 0f) { continue; }
                        var color = Color.Lerp(floor.GetPixel(ox + x, oy + y), pixel, pixel.a);
                        color.a = 1f;
                        floor.SetPixel(ox + x, oy + y, color);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(icon);
            }
        }

        private static void PaintPlate(Texture2D t)
        {
            Ellipse(t, 16, 15, 15, 11, new Color32(150, 156, 170, 255));
            Ellipse(t, 16, 15, 14, 10, new Color32(248, 250, 252, 255));
            Ellipse(t, 16, 15, 10, 7, new Color32(232, 236, 242, 255));
        }

        private static void PaintCursor(Texture2D t)
        {
            var c = new Color32(255, 255, 255, 255);
            for (var k = 0; k < 2; k++) { Frame(t, k, k, Size - 1 - k, Size - 1 - k, c); }

            // 角を太く
            Rect(t, 0, 0, 7, 3, c);
            Rect(t, 0, 0, 3, 7, c);
            Rect(t, Size - 8, 0, Size - 1, 3, c);
            Rect(t, Size - 4, 0, Size - 1, 7, c);
            Rect(t, 0, Size - 4, 7, Size - 1, c);
            Rect(t, 0, Size - 8, 3, Size - 1, c);
            Rect(t, Size - 8, Size - 4, Size - 1, Size - 1, c);
            Rect(t, Size - 4, Size - 8, Size - 1, Size - 1, c);
        }

        private static void PaintWarn(Texture2D t)
        {
            Disc(t, 16, 16, 12, Outline);
            Disc(t, 16, 16, 11, new Color32(255, 255, 255, 255));
            Rect(t, 15, 12, 17, 23, Outline);
            Rect(t, 15, 8, 17, 10, Outline);
        }

        // ---- 人物（下 0・右 1・上 2・左 3） ----

        private static void PaintChef(Texture2D t, int chef, int facing)
        {
            var coat = chef == 0 ? new Color32(236, 118, 64, 255) : new Color32(70, 140, 220, 255);
            var coatDark = chef == 0 ? new Color32(170, 70, 36, 255) : new Color32(40, 90, 160, 255);
            var skin = new Color32(246, 206, 170, 255);
            var hat = new Color32(252, 252, 250, 255);
            var hatShade = new Color32(210, 214, 220, 255);

            // 影
            Ellipse(t, 16, 3, 10, 3, new Color32(0, 0, 0, 60));

            // 体
            Rect(t, 9, 4, 22, 17, Outline);
            Rect(t, 10, 5, 21, 16, coat);
            Rect(t, 10, 5, 21, 6, coatDark);
            if (facing == 0) { Rect(t, 15, 7, 16, 15, hat); }

            // 頭
            Disc(t, 16, 21, 6.5f, Outline);
            Disc(t, 16, 21, 5.5f, skin);

            // 帽子
            Rect(t, 10, 25, 22, 27, Outline);
            Rect(t, 11, 25, 21, 27, hatShade);
            Disc(t, 16, 29, 5f, Outline);
            Disc(t, 16, 29, 4f, hat);

            // 目
            switch (facing)
            {
                case 0:
                    Rect(t, 13, 20, 14, 21, Outline);
                    Rect(t, 18, 20, 19, 21, Outline);
                    break;
                case 1:
                    Rect(t, 19, 20, 20, 21, Outline);
                    Rect(t, 21, 11, 24, 13, skin);
                    break;
                case 3:
                    Rect(t, 12, 20, 13, 21, Outline);
                    Rect(t, 7, 11, 10, 13, skin);
                    break;
                default:
                    Rect(t, 12, 17, 20, 19, hatShade);
                    break;
            }
        }
    }
}
