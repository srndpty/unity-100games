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
    /// 店の 1 枚絵（横から見た店：壁・床・棚・カウンター・入口）、商品 10 種、客 5 種、店主、棚の数字 1〜9 を
    /// ドット絵の PNG で作り、スプライト（1 単位 = 32 px、点補間）として取り込む。既にある PNG は上書きしない。
    /// </summary>
    public static class KoganeArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const int PixelsPerUnit = 32;
        public const int Size = 32;

        public const string BackgroundFile = "Shop.png";
        public const string KeeperFile = "Keeper.png";

        public static string ItemFile(int item) => $"Item_{item}.png";

        public static string CustomerFile(int type) => $"Customer_{type}.png";

        public static string DigitFile(int n) => $"Digit_{n}.png";

        private static readonly Color32 Clear = new(0, 0, 0, 0);
        private static readonly Color32 Ink = new(46, 30, 22, 255);
        private static readonly Color32 Skin = new(246, 208, 172, 255);
        private static readonly Color32 White = new(246, 242, 232, 255);

        /// <summary>3 × 5 の数字 1〜9（上の行から）。</summary>
        private static readonly string[] Glyphs =
        {
            "010110010010111",
            "111001111100111",
            "111001111001111",
            "101101111001001",
            "111100111001111",
            "111100111101111",
            "111001010010010",
            "111101111101111",
            "111101111001111",
        };

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            created |= Write(BackgroundFile, PaintShop, (int)KoganeLayout.Width * Size, (int)KoganeLayout.Height * Size);
            created |= Write(KeeperFile, PaintKeeper);
            for (var i = 0; i < ShopConfig.ItemCount; i++)
            {
                var item = i;
                created |= Write(ItemFile(item), t => PaintItem(t, item));
            }

            for (var k = 0; k < ShopConfig.TypeCount; k++)
            {
                var type = k;
                created |= Write(CustomerFile(type), t => PaintCustomer(t, type));
            }

            for (var n = 1; n <= KoganeStage.MaxCountDigit; n++)
            {
                var digit = n;
                created |= Write(DigitFile(digit), t => PaintDigit(t, digit));
            }

            if (created) { AssetDatabase.Refresh(); }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ArtDir.TrimEnd('/') }))
            {
                Configure(AssetDatabase.GUIDToAssetPath(guid));
            }
        }

        [MenuItem("Game/Rebuild Kogane Art")]
        public static void RebuildAll()
        {
            foreach (var f in Directory.GetFiles(ArtDir, "*.png")) { File.Delete(f); }
            GenerateIfMissing();
        }

        private static bool Write(string file, Action<Texture2D> paint, int width = Size, int height = Size)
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

        // ---- 描く道具 ----

        private static void Set(Texture2D t, int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= t.width || y >= t.height) { return; }
            t.SetPixel(x, y, c);
        }

        /// <summary>塗りつぶした矩形（両端を含む）。</summary>
        private static void Rect(Texture2D t, int x0, int y0, int x1, int y1, Color32 c)
        {
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++) { Set(t, x, y, c); }
            }
        }

        private static void Box(Texture2D t, int x0, int y0, int x1, int y1, Color32 fill, Color32 edge)
        {
            Rect(t, x0, y0, x1, y1, edge);
            Rect(t, x0 + 1, y0 + 1, x1 - 1, y1 - 1, fill);
        }

        private static void Ellipse(Texture2D t, float cx, float cy, float rx, float ry, Color32 c)
        {
            for (var y = (int)(cy - ry - 1); y <= (int)(cy + ry + 1); y++)
            {
                for (var x = (int)(cx - rx - 1); x <= (int)(cx + rx + 1); x++)
                {
                    var dx = (x + 0.5f - cx) / rx;
                    var dy = (y + 0.5f - cy) / ry;
                    if ((dx * dx) + (dy * dy) <= 1f) { Set(t, x, y, c); }
                }
            }
        }

        private static void Outline(Texture2D t, Color32 edge)
        {
            var w = t.width;
            var h = t.height;
            var src = t.GetPixels32();
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    if (src[(y * w) + x].a != 0) { continue; }
                    var near = (x > 0 && src[(y * w) + x - 1].a != 0) || (x < w - 1 && src[(y * w) + x + 1].a != 0) ||
                        (y > 0 && src[((y - 1) * w) + x].a != 0) || (y < h - 1 && src[((y + 1) * w) + x].a != 0);
                    if (near) { t.SetPixel(x, y, edge); }
                }
            }
        }

        /// <summary>世界の座標の画素（背景の絵）。</summary>
        private static int Px(float worldX) => Mathf.RoundToInt((worldX + (KoganeLayout.Width / 2f)) * Size);

        private static int Py(float worldY) => Mathf.RoundToInt((worldY + (KoganeLayout.Height / 2f)) * Size);

        // ---- 店 ----

        private static void PaintShop(Texture2D t)
        {
            var w = t.width;
            var floor = Py(KoganeLayout.FloorY);

            // 壁（縦の板）と床（横の板）
            for (var y = floor; y < t.height; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var plank = (x / 24) % 2 == 0;
                    var c = plank ? new Color32(150, 104, 66, 255) : new Color32(140, 96, 60, 255);
                    if (x % 24 == 0) { c = new Color32(112, 74, 46, 255); }
                    t.SetPixel(x, y, c);
                }
            }

            Rect(t, 0, floor - 3, w - 1, floor, new Color32(92, 60, 38, 255));
            for (var y = 0; y < floor - 3; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var row = y / 10;
                    var c = row % 2 == 0 ? new Color32(118, 84, 56, 255) : new Color32(126, 90, 60, 255);
                    if (y % 10 == 0 || ((x + (row * 17)) % 48) == 0) { c = new Color32(86, 58, 38, 255); }
                    t.SetPixel(x, y, c);
                }
            }

            // 窓（左上）
            Box(t, Px(-7.2f), Py(1.0f), Px(-4.4f), Py(3.4f), new Color32(170, 214, 236, 255), new Color32(84, 56, 36, 255));
            Rect(t, Px(-5.8f) - 1, Py(1.0f), Px(-5.8f) + 1, Py(3.4f), new Color32(84, 56, 36, 255));
            Rect(t, Px(-7.2f), Py(2.2f) - 1, Px(-4.4f), Py(2.2f) + 1, new Color32(84, 56, 36, 255));

            // 棚（2 段の板と側板）
            var left = Px(KoganeLayout.Slot(0).x - 0.85f);
            var right = Px(KoganeLayout.Slot(3).x + 0.85f);
            var top = Py(KoganeLayout.Slot(0).y + 0.85f);
            var bottom = Py(KoganeLayout.Slot(4).y - 0.75f);
            Box(t, left, bottom, right, top, new Color32(96, 62, 38, 255), new Color32(60, 38, 24, 255));
            for (var row = 0; row < 2; row++)
            {
                var y = Py(KoganeLayout.Slot(row * 4).y - 0.62f);
                Rect(t, left, y - 3, right, y, new Color32(176, 124, 74, 255));
                Rect(t, left, y - 5, right, y - 4, new Color32(60, 38, 24, 255));
            }

            // 入口（右）
            Box(t, Px(7.0f), floor, Px(8.0f), Py(2.2f), new Color32(84, 120, 92, 255), new Color32(52, 38, 26, 255));
            Rect(t, Px(7.15f), Py(0.7f), Px(7.3f), Py(0.85f), new Color32(232, 200, 90, 255));

            // カウンター（左、手前）
            Box(t, Px(-6.6f), floor - 2, Px(-3.6f), Py(KoganeLayout.FloorY + 1.3f), new Color32(168, 112, 62, 255), new Color32(80, 50, 30, 255));
            Rect(t, Px(-6.8f), Py(KoganeLayout.FloorY + 1.3f), Px(-3.4f), Py(KoganeLayout.FloorY + 1.45f), new Color32(196, 140, 80, 255));

            // 天秤（カウンターの上）
            Rect(t, Px(-4.3f), Py(KoganeLayout.FloorY + 1.45f), Px(-4.2f), Py(KoganeLayout.FloorY + 2.0f), new Color32(210, 176, 70, 255));
            Rect(t, Px(-4.7f), Py(KoganeLayout.FloorY + 2.0f), Px(-3.8f), Py(KoganeLayout.FloorY + 2.05f), new Color32(210, 176, 70, 255));
        }

        // ---- 人 ----

        private static void PaintPerson(Texture2D t, Color32 body, Color32 hair, int height, Action<Texture2D>? extra = null)
        {
            var top = 2 + height;
            Rect(t, 12, 2, 14, 7, new Color32(60, 46, 40, 255));
            Rect(t, 17, 2, 19, 7, new Color32(60, 46, 40, 255));
            Rect(t, 10, 7, 21, top - 9, body);
            Ellipse(t, 16f, top - 4.5f, 5f, 5f, Skin);
            Rect(t, 11, top - 3, 20, top, hair);
            Set(t, 14, top - 5, Ink);
            Set(t, 18, top - 5, Ink);
            extra?.Invoke(t);
            Outline(t, Ink);
        }

        private static void PaintKeeper(Texture2D t) =>
            PaintPerson(t, new Color32(90, 130, 170, 255), new Color32(90, 60, 40, 255), 26, x => Rect(x, 12, 8, 19, 15, White));

        private static void PaintCustomer(Texture2D t, int type)
        {
            switch (type)
            {
                case 0: // 子ども
                    PaintPerson(t, new Color32(236, 120, 96, 255), new Color32(120, 72, 40, 255), 19);
                    break;
                case 1: // 冒険者
                    PaintPerson(t, new Color32(72, 110, 160, 255), new Color32(150, 150, 160, 255), 27, x =>
                    {
                        Rect(x, 22, 8, 23, 20, new Color32(190, 190, 200, 255));
                        Rect(x, 10, 13, 21, 14, new Color32(110, 70, 40, 255));
                    });
                    break;
                case 2: // 貴婦人
                    PaintPerson(t, new Color32(150, 80, 160, 255), new Color32(220, 180, 90, 255), 27, x =>
                    {
                        Rect(x, 8, 7, 23, 11, new Color32(150, 80, 160, 255));
                        Rect(x, 9, 29, 22, 30, new Color32(110, 60, 130, 255));
                    });
                    break;
                case 3: // 商人
                    PaintPerson(t, new Color32(70, 130, 80, 255), new Color32(60, 40, 30, 255), 27, x =>
                    {
                        Box(x, 20, 9, 25, 15, new Color32(170, 120, 60, 255), Ink);
                        Rect(x, 10, 24, 21, 25, new Color32(200, 170, 60, 255));
                    });
                    break;
                default: // お年寄り
                    PaintPerson(t, new Color32(150, 130, 100, 255), new Color32(220, 220, 220, 255), 24, x => Rect(x, 23, 2, 24, 16, new Color32(110, 76, 46, 255)));
                    break;
            }
        }

        // ---- 品 ----

        private static void PaintItem(Texture2D t, int item)
        {
            switch (item)
            {
                case 0: // 薬草
                    Rect(t, 15, 4, 16, 16, new Color32(70, 120, 50, 255));
                    Ellipse(t, 11f, 17f, 5f, 3f, new Color32(96, 176, 72, 255));
                    Ellipse(t, 21f, 19f, 5f, 3f, new Color32(96, 176, 72, 255));
                    Ellipse(t, 16f, 24f, 4f, 5f, new Color32(120, 196, 88, 255));
                    break;
                case 1: // 回復薬
                    Rect(t, 14, 22, 17, 26, new Color32(200, 220, 230, 255));
                    Rect(t, 13, 26, 18, 28, new Color32(150, 100, 60, 255));
                    Ellipse(t, 15.5f, 13f, 8f, 9f, new Color32(200, 220, 230, 255));
                    Ellipse(t, 15.5f, 11f, 6.5f, 6.5f, new Color32(220, 60, 80, 255));
                    break;
                case 2: // パン
                    Ellipse(t, 16f, 13f, 12f, 7f, new Color32(200, 140, 70, 255));
                    Ellipse(t, 16f, 15f, 10f, 4f, new Color32(226, 170, 96, 255));
                    Rect(t, 10, 16, 11, 18, new Color32(160, 100, 50, 255));
                    Rect(t, 16, 16, 17, 18, new Color32(160, 100, 50, 255));
                    Rect(t, 22, 16, 23, 18, new Color32(160, 100, 50, 255));
                    break;
                case 3: // チーズ
                    for (var y = 6; y <= 20; y++) { Rect(t, 5 + ((y - 6) / 2), y, 27, y, new Color32(246, 206, 80, 255)); }
                    Ellipse(t, 18f, 11f, 2f, 2f, new Color32(214, 170, 50, 255));
                    Ellipse(t, 23f, 16f, 1.5f, 1.5f, new Color32(214, 170, 50, 255));
                    break;
                case 4: // ロープ
                    Ellipse(t, 16f, 14f, 11f, 9f, new Color32(196, 160, 100, 255));
                    Ellipse(t, 16f, 14f, 7f, 5f, Clear);
                    Ellipse(t, 16f, 14f, 9f, 7f, new Color32(170, 134, 80, 255));
                    Ellipse(t, 16f, 14f, 7f, 5f, Clear);
                    break;
                case 5: // ナイフ
                    for (var i = 0; i < 14; i++) { Rect(t, 12 + i, 12 + i, 14 + i, 13 + i, new Color32(210, 214, 222, 255)); }
                    for (var i = 0; i < 7; i++) { Rect(t, 5 + i, 5 + i, 7 + i, 6 + i, new Color32(120, 76, 40, 255)); }
                    Rect(t, 10, 13, 14, 14, new Color32(200, 170, 60, 255));
                    break;
                case 6: // ランタン
                    Rect(t, 10, 6, 21, 8, new Color32(80, 70, 60, 255));
                    Box(t, 11, 9, 20, 22, new Color32(255, 214, 120, 255), new Color32(80, 70, 60, 255));
                    Ellipse(t, 15.5f, 14f, 2.5f, 3.5f, new Color32(255, 150, 50, 255));
                    Rect(t, 12, 23, 19, 24, new Color32(80, 70, 60, 255));
                    Rect(t, 15, 25, 16, 28, new Color32(80, 70, 60, 255));
                    break;
                case 7: // ブローチ
                    Ellipse(t, 16f, 16f, 10f, 10f, new Color32(214, 176, 70, 255));
                    Ellipse(t, 16f, 16f, 7f, 7f, new Color32(70, 150, 190, 255));
                    Ellipse(t, 14f, 18f, 2f, 2f, new Color32(190, 230, 250, 255));
                    break;
                case 8: // 香水
                    Rect(t, 14, 22, 17, 25, new Color32(214, 176, 70, 255));
                    Ellipse(t, 15.5f, 27f, 3f, 2f, new Color32(214, 176, 70, 255));
                    Box(t, 8, 5, 23, 21, new Color32(236, 150, 200, 255), new Color32(170, 90, 140, 255));
                    Rect(t, 10, 15, 12, 19, new Color32(255, 214, 236, 255));
                    break;
                default: // 指輪
                    Ellipse(t, 16f, 12f, 9f, 8f, new Color32(226, 190, 70, 255));
                    Ellipse(t, 16f, 12f, 6f, 5f, Clear);
                    Ellipse(t, 16f, 22f, 4f, 4f, new Color32(220, 40, 70, 255));
                    Set(t, 15, 23, new Color32(255, 180, 190, 255));
                    break;
            }

            Outline(t, Ink);
        }

        private static void PaintDigit(Texture2D t, int n)
        {
            Ellipse(t, 16f, 16f, 13f, 13f, new Color32(250, 240, 210, 255));
            var g = Glyphs[n - 1];
            for (var row = 0; row < 5; row++)
            {
                for (var col = 0; col < 3; col++)
                {
                    if (g[(row * 3) + col] != '1') { continue; }
                    var x = 10 + (col * 4);
                    var y = 25 - (row * 4) - 3;
                    Rect(t, x, y, x + 3, y + 3, Ink);
                }
            }

            Outline(t, Ink);
        }
    }
}
