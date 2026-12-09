#nullable enable
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Game.Unity.Editor
{
    /// <summary>盤面・設備・アイテム・ボット・衝突マークの 2D スプライト PNG を生成する。</summary>
    public static class AutomationArtGenerator
    {
        private const string ArtDir = "Assets/Game/Unity/Art/";

        public const string BoardBgPath = ArtDir + "BoardBg.png";
        public const string FloorPath = ArtDir + "Floor.png";
        public const string WallPath = ArtDir + "Wall.png";
        public const string InputPath = ArtDir + "Input.png";
        public const string ProcessorPath = ArtDir + "Processor.png";
        public const string CombinerPath = ArtDir + "Combiner.png";
        public const string OutputPath = ArtDir + "Output.png";
        public const string ItemPath = ArtDir + "Item.png";
        public const string BotPath = ArtDir + "Bot.png";
        public const string RingPath = ArtDir + "SyncRing.png";
        public const string ConflictPath = ArtDir + "Conflict.png";

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtDir);
            bool changed = false;

            changed |= WriteIfMissing(BoardBgPath, MakeFramedTile(64, 4, new Color(0.11f, 0.14f, 0.18f, 1f), new Color(0.28f, 0.38f, 0.46f, 1f), 0));
            changed |= WriteIfMissing(FloorPath, MakeFramedTile(64, 3, Color.white, new Color(0.70f, 0.76f, 0.82f, 1f), 0));
            changed |= WriteIfMissing(WallPath, MakeWall(64));
            changed |= WriteIfMissing(InputPath, MakeFramedTile(64, 5, Color.white, new Color(0.85f, 0.96f, 1f, 1f), 1));
            changed |= WriteIfMissing(ProcessorPath, MakeFramedTile(64, 5, Color.white, new Color(1f, 0.92f, 0.78f, 1f), 2));
            changed |= WriteIfMissing(CombinerPath, MakeFramedTile(64, 5, Color.white, new Color(0.96f, 0.84f, 1f, 1f), 3));
            changed |= WriteIfMissing(OutputPath, MakeFramedTile(64, 5, Color.white, new Color(0.82f, 1f, 0.88f, 1f), 4));
            changed |= WriteIfMissing(ItemPath, MakeItem(64));
            changed |= WriteIfMissing(BotPath, MakeBot(64));
            changed |= WriteIfMissing(RingPath, MakeRing(64));
            changed |= WriteIfMissing(ConflictPath, MakeConflict(64));

            if (changed)
            {
                AssetDatabase.Refresh();
            }

            ConfigureSprite(BoardBgPath);
            ConfigureSprite(FloorPath);
            ConfigureSprite(WallPath);
            ConfigureSprite(InputPath);
            ConfigureSprite(ProcessorPath);
            ConfigureSprite(CombinerPath);
            ConfigureSprite(OutputPath);
            ConfigureSprite(ItemPath);
            ConfigureSprite(BotPath);
            ConfigureSprite(RingPath);
            ConfigureSprite(ConflictPath);
        }

        private static bool WriteIfMissing(string path, Texture2D tex)
        {
            try
            {
                if (File.Exists(path)) { return false; }
                File.WriteAllBytes(path, tex.EncodeToPNG());
                return true;
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }

        private static void ConfigureSprite(string path)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter imp) { return; }
            bool dirty = false;
            if (imp.textureType != TextureImporterType.Sprite)
            {
                imp.textureType = TextureImporterType.Sprite;
                dirty = true;
            }

            if (Mathf.Abs(imp.spritePixelsPerUnit - 64f) > 0.01f)
            {
                imp.spritePixelsPerUnit = 64f;
                dirty = true;
            }

            if (imp.filterMode != FilterMode.Bilinear)
            {
                imp.filterMode = FilterMode.Bilinear;
                dirty = true;
            }

            if (dirty)
            {
                imp.SaveAndReimport();
            }
        }

        private static Texture2D MakeFramedTile(int size, int border, Color fill, Color edge, int glyph)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x < border || x >= size - border || y < border || y >= size - border;
                    Color c = isBorder ? edge : fill;

                    int cx = x - (size / 2);
                    int cy = y - (size / 2);
                    int ax = Mathf.Abs(cx);
                    int ay = Mathf.Abs(cy);

                    if (!isBorder)
                    {
                        if (glyph == 1 && ax + ay <= 14 && ax + ay >= 9) { c = edge; } // Input diamond
                        else if (glyph == 2 && (ax == 12 || ay == 12) && ax <= 12 && ay <= 12) { c = edge; } // Proc square
                        else if (glyph == 3 && ((ax <= 3 && ay <= 14) || (ay <= 3 && ax <= 14))) { c = edge; } // Combiner plus
                        else if (glyph == 4 && ((ax == 14 && ay <= 14) || (ay == 14 && ax <= 14) || (ax == 8 && ay <= 8) || (ay == 8 && ax <= 8))) { c = edge; } // Output double box
                    }

                    tex.SetPixel(x, y, c);
                }
            }

            tex.Apply();
            return tex;
        }

        private static Texture2D MakeWall(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var dark = new Color(0.55f, 0.60f, 0.68f, 1f);
            var stripe = new Color(0.85f, 0.88f, 0.92f, 1f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x < 4 || x >= size - 4 || y < 4 || y >= size - 4;
                    bool isStripe = ((x + y) / 8) % 2 == 0;
                    tex.SetPixel(x, y, isBorder ? stripe : (isStripe ? dark : new Color(0.35f, 0.38f, 0.44f, 1f)));
                }
            }

            tex.Apply();
            return tex;
        }

        private static Texture2D MakeItem(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - half;
                    float dy = (y + 0.5f) - half;
                    float dist = Mathf.Sqrt((dx * dx) + (dy * dy));
                    if (dist <= 26f)
                    {
                        Color c = dist >= 21f ? new Color(0.15f, 0.18f, 0.22f, 1f) : Color.white;
                        tex.SetPixel(x, y, c);
                    }
                    else
                    {
                        tex.SetPixel(x, y, Color.clear);
                    }
                }
            }

            tex.Apply();
            return tex;
        }

        private static Texture2D MakeBot(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool inside = x >= 6 && x < size - 6 && y >= 6 && y < size - 6;
                    if (!inside)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    bool corner = (x < 10 || x >= size - 10) && (y < 10 || y >= size - 10);
                    if (corner)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    bool border = x < 10 || x >= size - 10 || y < 10 || y >= size - 10;
                    bool visor = y >= 42 && y <= 49 && x >= 18 && x <= size - 19;
                    if (border) { tex.SetPixel(x, y, new Color(0.10f, 0.14f, 0.18f, 1f)); }
                    else if (visor) { tex.SetPixel(x, y, new Color(0.95f, 0.98f, 1f, 1f)); }
                    else { tex.SetPixel(x, y, Color.white); }
                }
            }

            tex.Apply();
            return tex;
        }

        private static Texture2D MakeRing(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - half;
                    float dy = (y + 0.5f) - half;
                    float dist = Mathf.Sqrt((dx * dx) + (dy * dy));
                    tex.SetPixel(x, y, dist >= 25f && dist <= 30f ? Color.white : Color.clear);
                }
            }

            tex.Apply();
            return tex;
        }

        private static Texture2D MakeConflict(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool border = x < 5 || x >= size - 5 || y < 5 || y >= size - 5;
                    bool diag1 = Mathf.Abs(x - y) <= 3 && x >= 12 && x < size - 12;
                    bool diag2 = Mathf.Abs((size - 1 - x) - y) <= 3 && x >= 12 && x < size - 12;
                    tex.SetPixel(x, y, (border || diag1 || diag2) ? Color.white : Color.clear);
                }
            }

            tex.Apply();
            return tex;
        }
    }
}
