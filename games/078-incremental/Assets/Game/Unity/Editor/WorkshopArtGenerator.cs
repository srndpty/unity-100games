#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ぜんまい工房の 2D スプライト素材（背景・大歯車・施設 5 種）を PNG として生成し、Sprite としてインポートする。
    /// </summary>
    public static class WorkshopArtGenerator
    {
        public const string ArtDir = "Assets/Game/Unity/Art/";
        public const string BackdropPath = ArtDir + "Backdrop.png";
        public const string MainGearPath = ArtDir + "MainGear.png";

        public static string FacilitySpritePath(int index) => $"{ArtDir}Facility_{index}.png";

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);

            WriteBackdropIfMissing(BackdropPath);
            WriteGearIfMissing(MainGearPath, 256, 12, new Color(0.88f, 0.67f, 0.28f, 1f), new Color(0.55f, 0.38f, 0.14f, 1f));

            Color[] primary =
            {
                new(0.76f, 0.56f, 0.34f, 1f), // 手回しクランク（銅）
                new(0.45f, 0.72f, 0.86f, 1f), // ぜんまいばね（青鋼）
                new(0.78f, 0.44f, 0.36f, 1f), // 歯車プレス（赤鉄）
                new(0.62f, 0.80f, 0.52f, 1f), // 蒸気ボイラー（緑銅）
                new(0.86f, 0.58f, 0.94f, 1f), // 永久機関コア（紫晶）
            };

            int[] teeth = { 6, 8, 10, 12, 16 };
            for (var i = 0; i < 5; i++)
            {
                var rim = Color.Lerp(primary[i], Color.black, 0.35f);
                WriteGearIfMissing(FacilitySpritePath(i), 128, teeth[i], primary[i], rim);
            }

            AssetDatabase.Refresh();
            ConfigureSpriteImporter(BackdropPath, 100f);
            ConfigureSpriteImporter(MainGearPath, 100f);
            for (var i = 0; i < 5; i++)
            {
                ConfigureSpriteImporter(FacilitySpritePath(i), 100f);
            }
        }

        private static void WriteBackdropIfMissing(string path)
        {
            if (File.Exists(path)) { return; }
            const int w = 512;
            const int h = 288;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try
            {
                var cTop = new Color(0.12f, 0.14f, 0.19f, 1f);
                var cBot = new Color(0.07f, 0.08f, 0.11f, 1f);
                var grid = new Color(0.18f, 0.21f, 0.27f, 1f);
                for (var y = 0; y < h; y++)
                {
                    var t = y / (float)(h - 1);
                    var baseColor = Color.Lerp(cBot, cTop, t);
                    for (var x = 0; x < w; x++)
                    {
                        var isGrid = (x % 32 == 0) || (y % 32 == 0);
                        tex.SetPixel(x, y, isGrid ? Color.Lerp(baseColor, grid, 0.45f) : baseColor);
                    }
                }

                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static void WriteGearIfMissing(string path, int size, int toothCount, Color fill, Color rim)
        {
            if (File.Exists(path)) { return; }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                var half = size * 0.5f;
                var outerR = half * 0.92f;
                var bodyR = half * 0.74f;
                var hubR = half * 0.32f;
                var holeR = half * 0.15f;

                for (var y = 0; y < size; y++)
                {
                    for (var x = 0; x < size; x++)
                    {
                        var dx = x + 0.5f - half;
                        var dy = y + 0.5f - half;
                        var r = Mathf.Sqrt(dx * dx + dy * dy);
                        var angle = Mathf.Atan2(dy, dx);
                        var toothWave = Mathf.Sin(angle * toothCount);
                        var edgeR = toothWave > 0.15f ? outerR : bodyR;

                        if (r > edgeR || r < holeR)
                        {
                            tex.SetPixel(x, y, Color.clear);
                            continue;
                        }

                        var isSpoke = Mathf.Abs(Mathf.Sin(angle * 3f)) < 0.22f;
                        if (r > hubR && r < bodyR * 0.76f && !isSpoke)
                        {
                            tex.SetPixel(x, y, new Color(rim.r * 0.5f, rim.g * 0.5f, rim.b * 0.5f, 0.35f));
                            continue;
                        }

                        var isRim = r > edgeR - (size * 0.03f) || Mathf.Abs(r - hubR) < (size * 0.025f);
                        var shade = 0.88f + 0.12f * (dy / half);
                        var c = isRim ? rim : fill;
                        tex.SetPixel(x, y, new Color(Mathf.Clamp01(c.r * shade), Mathf.Clamp01(c.g * shade), Mathf.Clamp01(c.b * shade), 1f));
                    }
                }

                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static void ConfigureSpriteImporter(string path, float ppu)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) { return; }
            var changed = false;
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                changed = true;
            }

            if (Math.Abs(importer.spritePixelsPerUnit - ppu) > 0.01f)
            {
                importer.spritePixelsPerUnit = ppu;
                changed = true;
            }

            if (importer.filterMode != FilterMode.Bilinear)
            {
                importer.filterMode = FilterMode.Bilinear;
                changed = true;
            }

            if (changed)
            {
                importer.SaveAndReimport();
            }
        }
    }
}
