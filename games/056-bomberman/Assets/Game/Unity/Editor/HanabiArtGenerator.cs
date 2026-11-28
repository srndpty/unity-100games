#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// 床（2 種）・石灯籠（柱）・木箱・花火玉・火花（十字・横・縦）・道具（炎・玉）・4 色の人物を 32 × 32 のドット絵の PNG で作り、
    /// スプライト（1 単位 = 32 px、点補間）として取り込む。既にある PNG は上書きしない（手で描き直した絵を残す）。
    /// </summary>
    public static class HanabiArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const int PixelsPerUnit = 32;
        public const int Size = 32;

        /// <summary>盤の床の 1 枚絵（15 × 13 マス、石畳の 2 色を市松に）。</summary>
        public const string BoardFile = "Board.png";
        public const string PillarFile = "Pillar.png";
        public const string CrateFile = "Crate.png";
        public const string BombFile = "Bomb.png";
        public const string FlameCrossFile = "FlameCross.png";
        public const string FlameHFile = "FlameH.png";
        public const string FlameVFile = "FlameV.png";
        public const string ItemFireFile = "ItemFire.png";
        public const string ItemBombFile = "ItemBomb.png";

        public static string FighterFile(int seat) => $"Fighter{seat}.png";

        private static readonly Color32 Clear = new(0, 0, 0, 0);

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            var created = false;
            created |= Write(BoardFile, PaintBoard, StageLayout.Width * Size, StageLayout.Height * Size);
            created |= Write(PillarFile, PaintPillar);
            created |= Write(CrateFile, PaintCrate);
            created |= Write(BombFile, PaintBomb);
            created |= Write(FlameCrossFile, t => PaintFlame(t, true, true));
            created |= Write(FlameHFile, t => PaintFlame(t, true, false));
            created |= Write(FlameVFile, t => PaintFlame(t, false, true));
            created |= Write(ItemFireFile, t => PaintItem(t, true));
            created |= Write(ItemBombFile, t => PaintItem(t, false));
            for (var s = 0; s < HanabiHud.SeatColors.Length; s++)
            {
                var seat = s;
                created |= Write(FighterFile(seat), t => PaintFighter(t, HanabiHud.SeatColors[seat]));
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

        private static void Rect(Texture2D t, int x0, int y0, int x1, int y1, Color32 c)
        {
            for (var y = Math.Max(0, y0); y <= Math.Min(Size - 1, y1); y++)
            {
                for (var x = Math.Max(0, x0); x <= Math.Min(Size - 1, x1); x++) { t.SetPixel(x, y, c); }
            }
        }

        private static void Disc(Texture2D t, float cx, float cy, float r, Color32 c)
        {
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var dx = x + 0.5f - cx;
                    var dy = y + 0.5f - cy;
                    if ((dx * dx) + (dy * dy) <= r * r) { t.SetPixel(x, y, c); }
                }
            }
        }

        /// <summary>石畳の広場：マスごとに 2 色を市松に敷き、石の模様と目地を入れる。</summary>
        private static void PaintBoard(Texture2D t)
        {
            for (var y = 0; y < t.height; y++)
            {
                for (var x = 0; x < t.width; x++)
                {
                    var even = ((x / Size) + (y / Size)) % 2 == 0;
                    var a = even ? new Color32(96, 122, 78, 255) : new Color32(90, 115, 73, 255);
                    var b = even ? new Color32(84, 108, 68, 255) : new Color32(80, 102, 64, 255);
                    var lx = x % Size;
                    var ly = y % Size;
                    var dot = ((lx / 8) + (ly / 8)) % 2 == 0 && ((lx * 7) + (ly * 3)) % 11 < 3;
                    t.SetPixel(x, y, lx == 0 || ly == 0 || dot ? b : a);
                }
            }
        }

        /// <summary>石灯籠：灰色の台・火袋（橙）・笠。</summary>
        private static void PaintPillar(Texture2D t)
        {
            var dark = new Color32(70, 70, 82, 255);
            var stone = new Color32(150, 150, 160, 255);
            var light = new Color32(196, 196, 206, 255);
            Rect(t, 2, 0, 29, 31, dark);
            Rect(t, 4, 2, 27, 8, stone);
            Rect(t, 9, 9, 22, 18, stone);
            Rect(t, 12, 11, 19, 16, new Color32(255, 176, 64, 255));
            Rect(t, 4, 19, 27, 24, light);
            Rect(t, 11, 25, 20, 29, stone);
        }

        /// <summary>木箱：板目と斜めの補強。</summary>
        private static void PaintCrate(Texture2D t)
        {
            var edge = new Color32(92, 56, 28, 255);
            var wood = new Color32(176, 118, 60, 255);
            var grain = new Color32(150, 98, 48, 255);
            Rect(t, 1, 1, 30, 30, edge);
            Rect(t, 3, 3, 28, 28, wood);
            for (var y = 6; y < 28; y += 6) { Rect(t, 3, y, 28, y, grain); }
            for (var i = 3; i <= 28; i++)
            {
                t.SetPixel(i, i, edge);
                t.SetPixel(i, i - 1, edge);
            }
        }

        /// <summary>花火玉：紺の玉に赤い帯、上に導火線と火花。</summary>
        private static void PaintBomb(Texture2D t)
        {
            Disc(t, 16f, 14f, 11.5f, new Color32(30, 34, 70, 255));
            Disc(t, 12.5f, 17.5f, 3.2f, new Color32(90, 100, 170, 255));
            Rect(t, 5, 13, 26, 15, new Color32(220, 60, 60, 255));
            Rect(t, 15, 25, 17, 28, new Color32(120, 90, 60, 255));
            Disc(t, 16.5f, 29.5f, 2.2f, new Color32(255, 220, 90, 255));
        }

        /// <summary>火花：中心ほど白く、外ほど橙。向きの帯（横・縦）か十字。</summary>
        private static void PaintFlame(Texture2D t, bool horizontal, bool vertical)
        {
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var dx = Mathf.Abs(x + 0.5f - 16f);
                    var dy = Mathf.Abs(y + 0.5f - 16f);
                    var d = horizontal && vertical ? Mathf.Min(dx, dy) : horizontal ? dy : dx;
                    var blob = horizontal && vertical ? Mathf.Sqrt((dx * dx) + (dy * dy)) < 13f : false;
                    if (d < 4f) { t.SetPixel(x, y, new Color32(255, 250, 220, 255)); }
                    else if (d < 8f || blob) { t.SetPixel(x, y, new Color32(255, 200, 70, 255)); }
                    else if (d < 12f) { t.SetPixel(x, y, new Color32(240, 110, 40, 230)); }
                }
            }
        }

        /// <summary>道具の札：紫の札に炎（火力）か小さな玉（爆弾数）。</summary>
        private static void PaintItem(Texture2D t, bool fire)
        {
            Rect(t, 4, 4, 27, 27, new Color32(255, 240, 200, 255));
            Rect(t, 6, 6, 25, 25, new Color32(110, 60, 150, 255));
            if (fire)
            {
                Disc(t, 16f, 13f, 6f, new Color32(255, 140, 40, 255));
                Disc(t, 16f, 17f, 4f, new Color32(255, 140, 40, 255));
                Rect(t, 15, 20, 16, 23, new Color32(255, 140, 40, 255));
                Disc(t, 16f, 12f, 3f, new Color32(255, 240, 120, 255));
            }
            else
            {
                Disc(t, 16f, 14f, 6.5f, new Color32(30, 34, 70, 255));
                Rect(t, 9, 13, 23, 14, new Color32(220, 60, 60, 255));
                Rect(t, 15, 20, 16, 23, new Color32(255, 220, 90, 255));
            }
        }

        /// <summary>人物：色の法被（はっぴ）と鉢巻、肌色の顔。正面を向いた小さなドット絵。</summary>
        private static void PaintFighter(Texture2D t, Color color)
        {
            var body = (Color32)color;
            var dark = (Color32)(color * 0.6f);
            var skin = new Color32(250, 214, 170, 255);
            var hair = new Color32(40, 30, 30, 255);
            var white = new Color32(250, 250, 250, 255);
            Rect(t, 9, 1, 13, 5, hair);
            Rect(t, 18, 1, 22, 5, hair);
            Rect(t, 8, 6, 23, 16, body);
            Rect(t, 15, 6, 16, 16, dark);
            Rect(t, 5, 9, 7, 14, body);
            Rect(t, 24, 9, 26, 14, body);
            Rect(t, 9, 17, 22, 27, skin);
            Rect(t, 9, 26, 22, 29, hair);
            Rect(t, 8, 24, 23, 25, white);
            Rect(t, 12, 20, 13, 21, hair);
            Rect(t, 18, 20, 19, 21, hair);
            Rect(t, 2, 24, 7, 25, white);
        }
    }
}
