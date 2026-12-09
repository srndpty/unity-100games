#nullable enable
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.Editor
{
    /// <summary>基板・IC チップ・ポート LED の 2D スプライト PNG を生成する。</summary>
    public static class CircuitArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string BoardPath = ArtDir + "Board.png";
        public const string ChipPath = ArtDir + "Chip.png";
        public const string PortLedPath = ArtDir + "PortLed.png";

        public static void GenerateIfMissing()
        {
            if (!Directory.Exists(ArtDir))
            {
                Directory.CreateDirectory(ArtDir);
            }

            var created = false;
            if (!File.Exists(BoardPath))
            {
                SavePng(BoardPath, CreateBoardTexture(512, 288));
                created = true;
            }

            if (!File.Exists(ChipPath))
            {
                SavePng(ChipPath, CreateChipTexture(192, 192));
                created = true;
            }

            if (!File.Exists(PortLedPath))
            {
                SavePng(PortLedPath, CreateLedTexture(48, 48));
                created = true;
            }

            if (created)
            {
                AssetDatabase.Refresh();
            }

            ConfigureSprite(BoardPath, 28.8f);
            ConfigureSprite(ChipPath, 64f);
            ConfigureSprite(PortLedPath, 64f);
        }

        private static Texture2D CreateBoardTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var bg = new Color32(16, 36, 40, 255);
            var trace = new Color32(26, 62, 66, 255);
            var pad = new Color32(72, 118, 108, 255);
            var grid = new Color32(20, 44, 48, 255);

            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    var c = (x % 32 == 0 || y % 32 == 0) ? grid : bg;
                    if ((y == 72 || y == 144 || y == 216) && x > 24 && x < w - 24)
                    {
                        c = trace;
                    }

                    if ((x == 128 || x == 256 || x == 384) && y > 24 && y < h - 24)
                    {
                        c = trace;
                    }

                    if ((x % 64 == 32 && y % 64 == 32) && x > 16 && x < w - 16 && y > 16 && y < h - 16)
                    {
                        c = pad;
                    }

                    pixels[y * w + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateChipTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var clear = new Color32(0, 0, 0, 0);
            var body = new Color32(34, 38, 44, 255);
            var border = new Color32(84, 102, 112, 255);
            var pin = new Color32(182, 196, 204, 255);
            var notch = new Color32(58, 66, 74, 255);

            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    var c = clear;
                    var inBody = x >= 24 && x < w - 24 && y >= 24 && y < h - 24;
                    if (inBody)
                    {
                        var isEdge = x < 28 || x >= w - 28 || y < 28 || y >= h - 28;
                        c = isEdge ? border : body;
                        if (x >= w / 2 - 12 && x <= w / 2 + 12 && y >= h - 38 && y < h - 28)
                        {
                            c = notch;
                        }
                    }
                    else if ((x < 24 || x >= w - 24) && y >= 36 && y < h - 36 && (y % 24) < 10)
                    {
                        c = pin;
                    }

                    pixels[y * w + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateLedTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color32[w * h];
            var cx = (w - 1) * 0.5f;
            var cy = (h - 1) * 0.5f;
            var r = w * 0.42f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    var dx = x - cx;
                    var dy = y - cy;
                    var dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist <= r)
                    {
                        var shade = (byte)Mathf.Clamp(Mathf.RoundToInt(255f - dist * 2.5f), 180, 255);
                        pixels[y * w + x] = new Color32(shade, shade, shade, 255);
                    }
                    else
                    {
                        pixels[y * w + x] = new Color32(0, 0, 0, 0);
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        private static void SavePng(string path, Texture2D tex)
        {
            try
            {
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }

        private static void ConfigureSprite(string path, float pixelsPerUnit)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                return;
            }

            var dirty = false;
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                dirty = true;
            }

            if (importer.spriteImportMode != SpriteImportMode.Single)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                dirty = true;
            }

            if (!Mathf.Approximately(importer.spritePixelsPerUnit, pixelsPerUnit))
            {
                importer.spritePixelsPerUnit = pixelsPerUnit;
                dirty = true;
            }

            if (importer.filterMode != FilterMode.Point)
            {
                importer.filterMode = FilterMode.Point;
                dirty = true;
            }

            if (dirty)
            {
                importer.SaveAndReimport();
            }
        }
    }
}
