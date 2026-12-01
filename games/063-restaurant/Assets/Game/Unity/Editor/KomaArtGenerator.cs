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
    /// 床と席の 1 枚絵（既定の店の配置から）、客 5 種、料理 5 種、下げた食器、吹き出し 4 種、予約の番号札 1〜6、給仕、料理人、鍋、ゲージ、輪を
    /// 32 × 32 のドット絵の PNG で作り、スプライト（1 単位 = 32 px、点補間）として取り込む。既にある PNG は上書きしない。
    /// </summary>
    public static class KomaArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const int PixelsPerUnit = 32;
        public const int Size = 32;

        public const string FloorFile = "Floor.png";
        public const string DirtyFile = "Dirty.png";
        public const string WaiterFile = "Waiter.png";
        public const string ChefFile = "Chef.png";
        public const string PotFile = "Pot.png";
        public const string GaugeFile = "Gauge.png";
        public const string RingFile = "Ring.png";

        public static string CustomerFile(CustomerKind k) => $"Customer_{k}.png";

        public static string DishFile(CustomerKind k) => $"Dish_{k}.png";

        public static string BubbleFile(KomaStage.BubbleKind k) => $"Bubble_{k}.png";

        public static string DigitFile(int n) => $"Digit_{n}.png";

        private static readonly Color32 Clear = new(0, 0, 0, 0);
        private static readonly Color32 Ink = new(48, 32, 26, 255);
        private static readonly Color32 Skin = new(246, 208, 172, 255);
        private static readonly Color32 White = new(244, 242, 236, 255);

        /// <summary>3 × 5 の数字と A〜F（上の行から）。</summary>
        private static readonly string[] Glyphs =
        {
            "010110010010111", // 1
            "111001111100111", // 2
            "111001111001111", // 3
            "101101111001001", // 4
            "111100111001111", // 5
            "111100111101111", // 6
            "010101111101101", // A
            "110101110101110", // B
            "011100100100011", // C
            "110101101101110", // D
            "111100110100111", // E
            "111100110100100", // F
        };

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            created |= Write(FloorFile, PaintFloor, (int)KomaLayout.Width * Size, (int)KomaLayout.Height * Size);
            created |= Write(DirtyFile, PaintDirty);
            created |= Write(WaiterFile, PaintWaiter);
            created |= Write(ChefFile, PaintChef);
            created |= Write(PotFile, PaintPot);
            created |= Write(GaugeFile, t => Rect(t, 0, 0, Size - 1, Size - 1, new Color32(255, 255, 255, 255)));
            created |= Write(RingFile, PaintRing);
            for (var k = 0; k < DinerConfig.TypeCount; k++)
            {
                var kind = (CustomerKind)k;
                created |= Write(CustomerFile(kind), t => PaintCustomer(t, kind));
                created |= Write(DishFile(kind), t => PaintDish(t, kind));
            }

            for (var b = 0; b < KomaStage.BubbleKinds; b++)
            {
                var kind = (KomaStage.BubbleKind)b;
                created |= Write(BubbleFile(kind), t => PaintBubble(t, kind));
            }

            for (var n = 1; n <= KomaHud.TaskCards; n++)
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

        [MenuItem("Game/Rebuild Komanezumi Floor")]
        public static void RebuildFloor()
        {
            Write(FloorFile, PaintFloor, (int)KomaLayout.Width * Size, (int)KomaLayout.Height * Size, overwrite: true);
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

        // ---- 床と席 ----

        /// <summary>セルの座標（Core の単位）を絵の画素へ。</summary>
        private static int Px(int units) => units * Size / DinerLayout.Cell;

        private static void PaintFloor(Texture2D t)
        {
            var layout = KomaLayout.Layout;
            var w = t.width;
            var h = t.height;

            // 木の床：横の板（8 px）と、段ごとにずらした継ぎ目
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var row = y / 8;
                    var seam = ((x + (row * 37)) % 96) == 0;
                    var c = y % 8 == 0 || seam ? new Color32(146, 102, 66, 255) : (row % 2 == 0 ? new Color32(182, 132, 88, 255) : new Color32(174, 125, 83, 255));
                    t.SetPixel(x, y, c);
                }
            }

            // 厨房（右上の 2 行）：白と灰の市松
            var kx = 10 * Size;
            var ky = 7 * Size;
            for (var y = ky; y < h; y++)
            {
                for (var x = kx; x < w; x++)
                {
                    var odd = ((x / 16) + (y / 16)) % 2 == 0;
                    t.SetPixel(x, y, odd ? new Color32(226, 226, 220, 255) : new Color32(198, 200, 196, 255));
                }
            }

            // 壁（上と左右）
            Rect(t, 0, h - 5, w - 1, h - 1, new Color32(92, 58, 40, 255));
            Rect(t, 0, 0, 3, h - 1, new Color32(92, 58, 40, 255));
            Rect(t, w - 4, 0, w - 1, h - 1, new Color32(92, 58, 40, 255));

            // コンロ（料理人の後ろ）
            var pot = Px(layout.ChefSpot.X) - Size;
            Rect(t, pot - 20, ky + 26, pot + 20, ky + 54, new Color32(64, 66, 72, 255));
            Frame(t, pot - 20, ky + 26, pot + 20, ky + 54, new Color32(36, 36, 40, 255));
            Disc(t, pot - 9, ky + 40, 6, new Color32(110, 40, 30, 255));
            Disc(t, pot + 9, ky + 40, 6, new Color32(110, 40, 30, 255));

            // 料理口のカウンター（皿置き 4 枠）と返却口
            var p0 = layout.PassSlots[0];
            var p3 = layout.PassSlots[layout.PassSlots.Count - 1];
            var cy = Px(p0.Y);
            Rect(t, Px(p0.X) - 17, cy - 13, Px(p3.X) + 17, cy + 12, new Color32(226, 204, 160, 255));
            Rect(t, Px(p0.X) - 17, cy + 10, Px(p3.X) + 17, cy + 12, new Color32(170, 140, 100, 255));
            Rect(t, Px(p0.X) - 17, cy - 15, Px(p3.X) + 17, cy - 14, new Color32(110, 80, 56, 255));
            foreach (var s in layout.PassSlots) { Frame(t, Px(s.X) - 13, cy - 10, Px(s.X) + 13, cy + 8, new Color32(196, 172, 128, 255)); }
            var r = layout.ReturnSpot;
            Rect(t, Px(r.X) - 15, Px(r.Y) - 13, Px(r.X) + 15, Px(r.Y) + 12, new Color32(150, 156, 164, 255));
            Frame(t, Px(r.X) - 15, Px(r.Y) - 13, Px(r.X) + 15, Px(r.Y) + 12, new Color32(90, 94, 100, 255));
            for (var i = -9; i <= 9; i += 6) { Rect(t, Px(r.X) + i - 1, Px(r.Y) - 8, Px(r.X) + i + 1, Px(r.Y) + 7, new Color32(112, 118, 126, 255)); }

            // 行列の絨毯と入口のマット
            var q0 = layout.QueueSlots[0];
            var qn = layout.QueueSlots[layout.QueueSlots.Count - 1];
            Rect(t, 5, Px(qn.Y) - 17, Px(q0.X) + 27, Px(q0.Y) + 17, new Color32(128, 42, 40, 255));
            Frame(t, 5, Px(qn.Y) - 17, Px(q0.X) + 27, Px(q0.Y) + 17, new Color32(214, 170, 72, 255));
            var door = layout.Door;
            Rect(t, Px(door.X) - 22, Px(door.Y) - 26, Px(door.X) + 22, Px(door.Y) + 12, new Color32(80, 96, 70, 255));
            for (var y = Px(door.Y) - 22; y <= Px(door.Y) + 8; y += 5) { Rect(t, Px(door.X) - 18, y, Px(door.X) + 18, y + 1, new Color32(104, 124, 90, 255)); }

            // 席：椅子、卓、テーブルクロス、名前（A〜F）
            for (var i = 0; i < layout.Tables.Count; i++)
            {
                var tb = layout.Tables[i];
                var tx = Px(tb.Center.X);
                var ty = Px(tb.Center.Y);
                for (var k = 0; k < tb.Seats; k++)
                {
                    var o = KomaStage.SeatOffset(tb.Seats, k);
                    var sx = tx + Mathf.RoundToInt(o.x * Size);
                    var sy = ty + Mathf.RoundToInt(o.y * Size);
                    Rect(t, sx - 6, sy - 9, sx + 6, sy + 3, new Color32(120, 74, 44, 255));
                    Frame(t, sx - 6, sy - 9, sx + 6, sy + 3, new Color32(84, 50, 30, 255));
                }

                var hw = tb.Seats > 2 ? 14 : 12;
                var hh = tb.Seats > 2 ? 19 : 13;
                Rect(t, tx - hw, ty - hh - 2, tx + hw, ty + hh, new Color32(104, 66, 40, 255));
                Rect(t, tx - hw + 2, ty - hh, tx + hw - 2, ty + hh - 2, new Color32(236, 230, 216, 255));
                Frame(t, tx - hw + 2, ty - hh, tx + hw - 2, ty + hh - 2, new Color32(200, 70, 60, 255));
                Glyph(t, 6 + i, tx - hw + 4, ty - hh + 2, 1, new Color32(160, 60, 50, 255));
            }
        }

        // ---- 人 ----

        private static void Person(Texture2D t, Color32 hair, Color32 shirt, Color32 trim, bool longHair = false)
        {
            // 体
            Rect(t, 10, 2, 21, 14, shirt);
            Rect(t, 9, 6, 10, 13, shirt);
            Rect(t, 21, 6, 22, 13, shirt);
            Rect(t, 14, 11, 17, 14, trim);

            // 頭
            Disc(t, 16, 20, 6.5f, Skin);
            Rect(t, 10, 22, 22, 27, hair);
            Disc(t, 16, 24, 6f, hair);
            Rect(t, 11, 20, 21, 22, Skin);
            if (longHair)
            {
                Rect(t, 9, 14, 11, 24, hair);
                Rect(t, 21, 14, 23, 24, hair);
            }

            t.SetPixel(13, 19, Ink);
            t.SetPixel(19, 19, Ink);
            Rect(t, 15, 16, 17, 16, new Color32(200, 110, 100, 255));
        }

        private static void PaintCustomer(Texture2D t, CustomerKind kind)
        {
            switch (kind)
            {
                case CustomerKind.Student:
                    Person(t, new Color32(30, 28, 34, 255), new Color32(40, 60, 120, 255), White);
                    break;
                case CustomerKind.Worker:
                    Person(t, new Color32(70, 46, 30, 255), new Color32(88, 92, 104, 255), new Color32(200, 40, 40, 255));
                    Rect(t, 15, 5, 16, 11, new Color32(200, 40, 40, 255));
                    break;
                case CustomerKind.Couple:
                    Person(t, new Color32(120, 70, 40, 255), new Color32(226, 116, 148, 255), White, longHair: true);
                    break;
                case CustomerKind.Family:
                    Person(t, new Color32(96, 60, 34, 255), new Color32(76, 150, 80, 255), new Color32(240, 210, 80, 255));
                    break;
                case CustomerKind.Elder:
                    Person(t, new Color32(226, 226, 226, 255), new Color32(128, 88, 160, 255), White);
                    Frame(t, 12, 18, 14, 20, Ink);
                    Frame(t, 18, 18, 20, 20, Ink);
                    break;
            }
        }

        private static void PaintWaiter(Texture2D t)
        {
            Person(t, new Color32(34, 30, 30, 255), White, new Color32(40, 40, 44, 255));
            Rect(t, 10, 6, 13, 14, new Color32(40, 40, 44, 255));
            Rect(t, 18, 6, 21, 14, new Color32(40, 40, 44, 255));
            Rect(t, 11, 2, 20, 7, new Color32(214, 120, 60, 255));
        }

        private static void PaintChef(Texture2D t)
        {
            Person(t, new Color32(90, 60, 40, 255), White, new Color32(220, 220, 220, 255));
            Rect(t, 11, 26, 21, 31, White);
            Disc(t, 13, 30, 2.5f, White);
            Disc(t, 19, 30, 2.5f, White);
            Rect(t, 11, 25, 21, 26, new Color32(210, 210, 206, 255));
        }

        // ---- 物 ----

        private static void Plate(Texture2D t)
        {
            Ellipse(t, 16, 12, 13, 8.5f, new Color32(190, 190, 186, 255));
            Ellipse(t, 16, 12.5f, 12, 7.5f, White);
        }

        private static void PaintDish(Texture2D t, CustomerKind kind)
        {
            switch (kind)
            {
                case CustomerKind.Student:
                    Plate(t);
                    Ellipse(t, 12, 13, 6, 4.5f, new Color32(252, 250, 244, 255));
                    Ellipse(t, 19, 12, 7, 4.5f, new Color32(170, 110, 40, 255));
                    Disc(t, 20, 13, 1.5f, new Color32(220, 130, 60, 255));
                    break;
                case CustomerKind.Worker:
                    Plate(t);
                    Ellipse(t, 13, 12, 7, 3.5f, new Color32(120, 140, 160, 255));
                    t.SetPixel(8, 12, Ink);
                    Ellipse(t, 22, 14, 4, 3.5f, new Color32(140, 40, 40, 255));
                    Ellipse(t, 22, 15, 3, 2f, new Color32(250, 248, 240, 255));
                    break;
                case CustomerKind.Couple:
                    Plate(t);
                    Ellipse(t, 16, 13, 8, 5f, new Color32(236, 190, 90, 255));
                    for (var i = 0; i < 5; i++) { t.SetPixel(11 + (i * 3), 12 + (i % 2), new Color32(200, 60, 40, 255)); }
                    Disc(t, 18, 15, 1.5f, new Color32(80, 150, 70, 255));
                    break;
                case CustomerKind.Family:
                    Ellipse(t, 16, 12, 14, 9.5f, new Color32(190, 190, 186, 255));
                    Ellipse(t, 16, 12.5f, 13, 8.5f, White);
                    Disc(t, 10, 13, 3.5f, new Color32(150, 80, 40, 255));
                    Disc(t, 16, 15, 3.5f, new Color32(220, 70, 50, 255));
                    Disc(t, 22, 13, 3.5f, new Color32(90, 170, 70, 255));
                    Disc(t, 16, 9, 3f, new Color32(240, 210, 80, 255));
                    break;
                case CustomerKind.Elder:
                    Ellipse(t, 16, 11, 11, 7f, new Color32(150, 40, 40, 255));
                    Ellipse(t, 16, 14, 10, 4.5f, new Color32(120, 70, 40, 255));
                    for (var x = 9; x <= 23; x += 3) { Rect(t, x, 13, x + 1, 16, new Color32(244, 220, 120, 255)); }
                    Rect(t, 20, 15, 27, 16, new Color32(110, 80, 50, 255));
                    break;
            }
        }

        private static void PaintDirty(Texture2D t)
        {
            Ellipse(t, 16, 10, 12, 7f, new Color32(180, 180, 176, 255));
            Ellipse(t, 16, 10.5f, 11, 6f, new Color32(226, 224, 216, 255));
            Ellipse(t, 15, 15, 11, 6f, new Color32(186, 186, 182, 255));
            Ellipse(t, 15, 15.5f, 10, 5f, new Color32(234, 232, 226, 255));
            Disc(t, 12, 16, 2f, new Color32(150, 100, 50, 255));
            Disc(t, 18, 14, 1.5f, new Color32(170, 120, 60, 255));
            Rect(t, 23, 10, 24, 22, new Color32(150, 150, 156, 255));
            Rect(t, 22, 20, 25, 22, new Color32(150, 150, 156, 255));
        }

        private static void PaintPot(Texture2D t)
        {
            Rect(t, 7, 6, 24, 17, new Color32(70, 72, 80, 255));
            Rect(t, 5, 15, 26, 18, new Color32(96, 98, 108, 255));
            Rect(t, 3, 12, 6, 14, new Color32(60, 60, 66, 255));
            Rect(t, 25, 12, 28, 14, new Color32(60, 60, 66, 255));
            for (var i = 0; i < 3; i++)
            {
                var x = 11 + (i * 5);
                Rect(t, x, 21 + (i % 2), x + 1, 23 + (i % 2), new Color32(240, 240, 240, 200));
                Rect(t, x + 1, 25, x + 2, 27, new Color32(240, 240, 240, 160));
            }
        }

        private static void PaintBubble(Texture2D t, KomaStage.BubbleKind kind)
        {
            Rect(t, 5, 9, 26, 29, White);
            Rect(t, 4, 11, 27, 27, White);
            Frame(t, 4, 9, 27, 29, Ink);
            Rect(t, 13, 5, 16, 9, White);
            t.SetPixel(12, 6, Ink);
            t.SetPixel(13, 5, Ink);
            t.SetPixel(16, 6, Ink);
            switch (kind)
            {
                case KomaStage.BubbleKind.Menu:
                    Rect(t, 9, 13, 15, 25, new Color32(160, 90, 50, 255));
                    Rect(t, 16, 13, 22, 25, new Color32(180, 104, 60, 255));
                    for (var y = 16; y <= 22; y += 3)
                    {
                        Rect(t, 10, y, 14, y, White);
                        Rect(t, 17, y, 21, y, White);
                    }

                    break;
                case KomaStage.BubbleKind.Order:
                    Rect(t, 9, 12, 20, 26, new Color32(250, 240, 190, 255));
                    Frame(t, 9, 12, 20, 26, new Color32(150, 120, 60, 255));
                    for (var y = 15; y <= 23; y += 3) { Rect(t, 11, y, 18, y, new Color32(120, 120, 140, 255)); }
                    Rect(t, 21, 13, 23, 24, new Color32(220, 120, 40, 255));
                    break;
                case KomaStage.BubbleKind.Food:
                    Rect(t, 11, 12, 12, 26, new Color32(130, 130, 140, 255));
                    Rect(t, 9, 22, 14, 23, new Color32(130, 130, 140, 255));
                    for (var x = 9; x <= 14; x += 2) { Rect(t, x, 23, x, 26, new Color32(130, 130, 140, 255)); }
                    Rect(t, 19, 12, 20, 26, new Color32(130, 130, 140, 255));
                    Rect(t, 20, 18, 22, 26, new Color32(160, 160, 170, 255));
                    break;
                case KomaStage.BubbleKind.Check:
                    Disc(t, 16, 19, 8f, new Color32(240, 196, 50, 255));
                    Disc(t, 16, 19, 6f, new Color32(252, 220, 90, 255));
                    Rect(t, 15, 14, 16, 23, new Color32(170, 120, 20, 255));
                    Rect(t, 13, 19, 18, 19, new Color32(170, 120, 20, 255));
                    Rect(t, 13, 17, 18, 17, new Color32(170, 120, 20, 255));
                    break;
            }
        }

        private static void PaintDigit(Texture2D t, int n)
        {
            Disc(t, 16, 16, 11f, new Color32(120, 50, 20, 255));
            Disc(t, 16, 16, 10f, new Color32(234, 112, 34, 255));
            Glyph(t, n - 1, 12, 9, 3, White);
        }

        private static void PaintRing(Texture2D t)
        {
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var dx = (x + 0.5f - 16f) / 15.5f;
                    var dy = (y + 0.5f - 16f) / 15.5f;
                    var d = (dx * dx) + (dy * dy);
                    if (d <= 1f && d >= 0.78f) { t.SetPixel(x, y, new Color32(255, 255, 255, 255)); }
                }
            }
        }

        // ---- 描く道具（y は下から） ----

        /// <summary>3 × 5 の字を <paramref name="scale"/> 倍で描く（左下が (x, y)）。</summary>
        private static void Glyph(Texture2D t, int index, int x, int y, int scale, Color32 c)
        {
            var g = Glyphs[index];
            for (var row = 0; row < 5; row++)
            {
                for (var col = 0; col < 3; col++)
                {
                    if (g[(row * 3) + col] != '1') { continue; }
                    var px = x + (col * scale);
                    var py = y + ((4 - row) * scale);
                    Rect(t, px, py, px + scale - 1, py + scale - 1, c);
                }
            }
        }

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
    }
}
