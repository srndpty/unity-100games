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
    /// 地面の 1 枚絵（草地・畑・柵・家と戸口・種屋・出荷箱）、耕した土・濡れた土、作物 5 種 × 4 段階、4 方向の人物、対象の枠を
    /// 32 × 32 のドット絵の PNG で作り、スプライト（1 単位 = 32 px、点補間）として取り込む。既にある PNG は上書きしない。
    /// </summary>
    public static class HidamariArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const int PixelsPerUnit = 32;
        public const int Size = 32;

        public const string GroundFile = "Ground.png";
        public const string TilledFile = "Tilled.png";
        public const string WetFile = "Wet.png";
        public const string CursorFile = "Cursor.png";

        public static string CropFile(int crop, int stage) => $"Crop{crop}_{stage}.png";

        public static string FarmerFile(Dir dir) => $"Farmer{dir}.png";

        private static readonly Color32 Clear = new(0, 0, 0, 0);

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            created |= Write(GroundFile, PaintGround, FarmMap.Width * Size, FarmMap.Height * Size);
            created |= Write(TilledFile, t => PaintSoil(t, false));
            created |= Write(WetFile, t => PaintSoil(t, true));
            created |= Write(CursorFile, PaintCursor);
            for (var c = 0; c < FarmConfig.CropCount; c++)
            {
                for (var s = 0; s < HidamariStage.Stages; s++)
                {
                    var crop = c;
                    var stage = s;
                    created |= Write(CropFile(crop, stage), t => PaintCrop(t, crop, stage));
                }
            }

            foreach (Dir d in Enum.GetValues(typeof(Dir)))
            {
                var dir = d;
                created |= Write(FarmerFile(dir), t => PaintFarmer(t, dir));
            }

            if (created) { AssetDatabase.Refresh(); }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ArtDir.TrimEnd('/') }))
            {
                Configure(AssetDatabase.GUIDToAssetPath(guid));
            }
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

        /// <summary>(x0, y0)〜(x1, y1) を塗る（テクスチャの範囲で切る。y は下から）。</summary>
        private static void Rect(Texture2D t, int x0, int y0, int x1, int y1, Color32 c)
        {
            for (var y = Math.Max(0, y0); y <= Math.Min(t.height - 1, y1); y++)
            {
                for (var x = Math.Max(0, x0); x <= Math.Min(t.width - 1, x1); x++) { t.SetPixel(x, y, c); }
            }
        }

        private static void Disc(Texture2D t, float cx, float cy, float r, Color32 c)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var dx = x + 0.5f - cx;
                    var dy = y + 0.5f - cy;
                    if ((dx * dx) + (dy * dy) <= r * r) { t.SetPixel(x, y, c); }
                }
            }
        }

        /// <summary>決まった値の擬似乱数（絵の模様用）。</summary>
        private static int Noise(int x, int y, int salt)
        {
            unchecked
            {
                var h = (uint)((x * 73856093) ^ (y * 19349663) ^ (salt * 83492791));
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return (int)(h & 0x7FFFFFFF);
            }
        }

        private static void PaintGround(Texture2D t)
        {
            for (var cy = 0; cy < FarmMap.Height; cy++)
            {
                for (var cx = 0; cx < FarmMap.Width; cx++)
                {
                    var x0 = cx * Size;
                    var y0 = (FarmMap.Height - 1 - cy) * Size;
                    PaintCell(t, x0, y0, FarmMap.At(cx, cy), cx, cy);
                }
            }
        }

        private static void PaintCell(Texture2D t, int x0, int y0, Ground g, int cx, int cy)
        {
            // 下地は草
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var n = Noise(x0 + x, y0 + y, 1) % 23;
                    var c = n == 0 ? new Color32(126, 176, 78, 255) : n < 4 ? new Color32(98, 150, 62, 255) : new Color32(110, 162, 68, 255);
                    t.SetPixel(x0 + x, y0 + y, c);
                }
            }

            switch (g)
            {
                case Ground.Field:
                    // 畑の未耕の土：草の混じった薄い土
                    for (var y = 1; y < Size - 1; y++)
                    {
                        for (var x = 1; x < Size - 1; x++)
                        {
                            var n = Noise(x0 + x, y0 + y, 2) % 9;
                            var c = n == 0 ? new Color32(118, 150, 70, 255) : n < 3 ? new Color32(150, 118, 78, 255) : new Color32(160, 128, 86, 255);
                            t.SetPixel(x0 + x, y0 + y, c);
                        }
                    }

                    break;
                case Ground.Wall:
                    if (IsHouse(cx, cy)) { PaintHouse(t, x0, y0, cx, cy); }
                    else { PaintFence(t, x0, y0); }
                    break;
                case Ground.Bed:
                    PaintHouse(t, x0, y0, cx, cy);

                    // 戸口：木の扉と取っ手
                    Rect(t, x0 + 9, y0, x0 + 22, y0 + 22, new Color32(120, 74, 40, 255));
                    Rect(t, x0 + 11, y0 + 2, x0 + 20, y0 + 20, new Color32(150, 96, 52, 255));
                    Rect(t, x0 + 18, y0 + 10, x0 + 19, y0 + 11, new Color32(240, 210, 120, 255));
                    break;
                case Ground.Shop:
                    // 種屋の台：木の台と縞の日よけ・種の袋
                    Rect(t, x0 + 2, y0 + 2, x0 + 29, y0 + 14, new Color32(140, 92, 50, 255));
                    Rect(t, x0 + 2, y0 + 14, x0 + 29, y0 + 16, new Color32(100, 64, 34, 255));
                    for (var x = 0; x < 28; x++) { Rect(t, x0 + 2 + x, y0 + 22, x0 + 2 + x, y0 + 29, (x / 4) % 2 == 0 ? new Color32(220, 70, 60, 255) : new Color32(245, 240, 225, 255)); }
                    Rect(t, x0 + 3, y0 + 16, x0 + 4, y0 + 22, new Color32(100, 64, 34, 255));
                    Rect(t, x0 + 27, y0 + 16, x0 + 28, y0 + 22, new Color32(100, 64, 34, 255));
                    Rect(t, x0 + 7, y0 + 16, x0 + 11, y0 + 20, new Color32(230, 200, 120, 255));
                    Rect(t, x0 + 14, y0 + 16, x0 + 18, y0 + 20, new Color32(200, 230, 140, 255));
                    Rect(t, x0 + 21, y0 + 16, x0 + 25, y0 + 20, new Color32(240, 160, 120, 255));
                    break;
                case Ground.ShipBox:
                    // 出荷箱：木の箱と金具
                    Rect(t, x0 + 3, y0 + 3, x0 + 28, y0 + 24, new Color32(150, 100, 56, 255));
                    Rect(t, x0 + 3, y0 + 22, x0 + 28, y0 + 27, new Color32(118, 76, 40, 255));
                    for (var x = 3; x <= 28; x += 6) { Rect(t, x0 + x, y0 + 3, x0 + x, y0 + 22, new Color32(120, 80, 44, 255)); }
                    Rect(t, x0 + 13, y0 + 18, x0 + 18, y0 + 22, new Color32(220, 190, 90, 255));
                    break;
                default:
                    break;
            }
        }

        private static bool IsHouse(int cx, int cy) => cx >= 1 && cx <= 4 && cy >= 1 && cy <= 3;

        private static void PaintHouse(Texture2D t, int x0, int y0, int cx, int cy)
        {
            if (cy <= 2)
            {
                // 屋根（上の 2 段）：赤茶の瓦
                for (var y = 0; y < Size; y++)
                {
                    for (var x = 0; x < Size; x++)
                    {
                        var row = ((cy - 1) * Size) + (Size - 1 - y);
                        var c = row % 8 == 7 ? new Color32(120, 46, 36, 255) : (x + (row / 8 * 4)) % 8 == 0 ? new Color32(150, 60, 46, 255) : new Color32(176, 72, 52, 255);
                        t.SetPixel(x0 + x, y0 + y, c);
                    }
                }

                return;
            }

            // 壁（下の段）：しっくいと木の柱
            Rect(t, x0, y0, x0 + Size - 1, y0 + Size - 1, new Color32(236, 224, 196, 255));
            Rect(t, x0, y0, x0 + 2, y0 + Size - 1, new Color32(130, 86, 50, 255));
            Rect(t, x0, y0 + Size - 3, x0 + Size - 1, y0 + Size - 1, new Color32(130, 86, 50, 255));
            if (cx != 3) { Rect(t, x0 + 10, y0 + 10, x0 + 21, y0 + 21, new Color32(120, 170, 200, 255)); }
        }

        private static void PaintFence(Texture2D t, int x0, int y0)
        {
            var post = new Color32(146, 104, 62, 255);
            var dark = new Color32(104, 72, 40, 255);
            Rect(t, x0, y0 + 9, x0 + Size - 1, y0 + 12, dark);
            Rect(t, x0, y0 + 20, x0 + Size - 1, y0 + 23, dark);
            Rect(t, x0 + 4, y0 + 2, x0 + 9, y0 + 28, post);
            Rect(t, x0 + 20, y0 + 2, x0 + 25, y0 + 28, post);
            Rect(t, x0 + 4, y0 + 28, x0 + 9, y0 + 29, dark);
            Rect(t, x0 + 20, y0 + 28, x0 + 25, y0 + 29, dark);
        }

        /// <summary>耕した土（畝の筋）。濡れていれば暗く、つやを入れる。</summary>
        private static void PaintSoil(Texture2D t, bool wet)
        {
            var baseC = wet ? new Color32(88, 60, 40, 255) : new Color32(124, 86, 54, 255);
            var ridge = wet ? new Color32(70, 46, 30, 255) : new Color32(100, 68, 42, 255);
            Rect(t, 1, 1, Size - 2, Size - 2, baseC);
            for (var y = 4; y < Size - 2; y += 7) { Rect(t, 2, y, Size - 3, y + 1, ridge); }
            if (wet)
            {
                for (var i = 0; i < 10; i++)
                {
                    var x = 3 + (Noise(i, 1, 7) % 26);
                    var y = 3 + (Noise(i, 2, 7) % 26);
                    Rect(t, x, y, x + 1, y, new Color32(120, 140, 170, 255));
                }
            }
        }

        private static void PaintCursor(Texture2D t)
        {
            var c = new Color32(255, 255, 255, 255);
            Rect(t, 0, 0, Size - 1, 1, c);
            Rect(t, 0, Size - 2, Size - 1, Size - 1, c);
            Rect(t, 0, 0, 1, Size - 1, c);
            Rect(t, Size - 2, 0, Size - 1, Size - 1, c);
        }

        private static readonly Color32 Leaf = new(70, 160, 60, 255);
        private static readonly Color32 LeafDark = new(46, 120, 44, 255);

        /// <summary>作物：0 = 種（土の上の点）、1 = 芽、2 = 育ち中（葉が増える）、3 = 実り（作物ごとの実）。</summary>
        private static void PaintCrop(Texture2D t, int crop, int stage)
        {
            switch (stage)
            {
                case 0:
                    Rect(t, 14, 12, 17, 14, new Color32(210, 190, 140, 255));
                    Rect(t, 15, 15, 16, 16, LeafDark);
                    return;
                case 1:
                    Rect(t, 15, 8, 16, 16, LeafDark);
                    Disc(t, 12f, 17f, 3.2f, Leaf);
                    Disc(t, 20f, 18f, 3.2f, Leaf);
                    return;
                case 2:
                    Rect(t, 15, 6, 16, 20, LeafDark);
                    Disc(t, 10f, 16f, 4.5f, Leaf);
                    Disc(t, 22f, 17f, 4.5f, Leaf);
                    Disc(t, 16f, 23f, 4f, Leaf);
                    return;
                default:
                    PaintMature(t, crop);
                    return;
            }
        }

        private static void PaintMature(Texture2D t, int crop)
        {
            switch (crop)
            {
                case 0: // ハツカダイコン：赤い根と葉
                    Disc(t, 11f, 24f, 4f, Leaf);
                    Disc(t, 21f, 24f, 4f, Leaf);
                    Disc(t, 16f, 13f, 7f, new Color32(214, 52, 72, 255));
                    Rect(t, 15, 4, 16, 7, new Color32(240, 230, 220, 255));
                    Disc(t, 13f, 15f, 1.5f, new Color32(250, 140, 150, 255));
                    return;
                case 1: // カブ：白い根と大きな葉
                    Disc(t, 10f, 25f, 5f, Leaf);
                    Disc(t, 22f, 25f, 5f, Leaf);
                    Disc(t, 16f, 12f, 8f, new Color32(244, 240, 232, 255));
                    Disc(t, 16f, 17f, 4f, new Color32(190, 120, 200, 255));
                    return;
                case 2: // ジャガイモ：茶色の芋が並ぶ
                    Disc(t, 16f, 25f, 5f, LeafDark);
                    Disc(t, 9f, 11f, 5f, new Color32(186, 140, 86, 255));
                    Disc(t, 21f, 10f, 6f, new Color32(198, 152, 96, 255));
                    Disc(t, 16f, 16f, 4.5f, new Color32(176, 130, 80, 255));
                    return;
                case 3: // トマト：支柱と赤い実
                    Rect(t, 15, 2, 16, 29, new Color32(150, 110, 70, 255));
                    Disc(t, 10f, 20f, 5f, Leaf);
                    Disc(t, 22f, 14f, 5f, Leaf);
                    Disc(t, 10f, 11f, 4.5f, new Color32(226, 46, 40, 255));
                    Disc(t, 21f, 23f, 4.5f, new Color32(232, 60, 46, 255));
                    Disc(t, 20f, 7f, 3.5f, new Color32(232, 60, 46, 255));
                    return;
                default: // メロン：網目のある大きな実
                    Disc(t, 7f, 24f, 4f, Leaf);
                    Disc(t, 25f, 24f, 4f, Leaf);
                    Disc(t, 16f, 14f, 10f, new Color32(150, 196, 92, 255));
                    for (var i = 8; i <= 24; i += 4)
                    {
                        Rect(t, i, 6, i, 22, new Color32(206, 232, 170, 255));
                        Rect(t, 8, i - 2, 24, i - 2, new Color32(206, 232, 170, 255));
                    }

                    return;
            }
        }

        /// <summary>人物：麦わら帽子とオーバーオール。向きで顔と帽子のつばの位置を変える。</summary>
        private static void PaintFarmer(Texture2D t, Dir dir)
        {
            var skin = new Color32(244, 204, 168, 255);
            var shirt = new Color32(230, 96, 70, 255);
            var overall = new Color32(70, 110, 180, 255);
            var hat = new Color32(236, 200, 96, 255);
            var hatDark = new Color32(190, 150, 60, 255);
            var boot = new Color32(90, 60, 40, 255);
            var eye = new Color32(40, 30, 30, 255);

            // 足・体
            Rect(t, 11, 2, 14, 5, boot);
            Rect(t, 17, 2, 20, 5, boot);
            Rect(t, 10, 6, 21, 15, overall);
            Rect(t, 9, 12, 22, 17, shirt);
            Rect(t, 12, 14, 19, 15, overall);
            Rect(t, 7, 9, 9, 15, skin);
            Rect(t, 22, 9, 24, 15, skin);

            // 頭
            Rect(t, 11, 17, 20, 25, skin);
            switch (dir)
            {
                case Dir.Down:
                    Rect(t, 13, 20, 14, 21, eye);
                    Rect(t, 17, 20, 18, 21, eye);
                    break;
                case Dir.Left:
                    Rect(t, 12, 20, 13, 21, eye);
                    break;
                case Dir.Right:
                    Rect(t, 18, 20, 19, 21, eye);
                    break;
                default:
                    Rect(t, 11, 17, 20, 22, new Color32(120, 80, 50, 255)); // 後ろ髪
                    break;
            }

            // 麦わら帽子
            Rect(t, 7, 24, 24, 25, hatDark);
            Rect(t, 10, 26, 21, 30, hat);
            Rect(t, 10, 26, 21, 26, new Color32(200, 60, 50, 255));
            if (dir == Dir.Left) { Rect(t, 5, 24, 7, 25, hatDark); }
            if (dir == Dir.Right) { Rect(t, 24, 24, 26, 25, hatDark); }
        }
    }
}
