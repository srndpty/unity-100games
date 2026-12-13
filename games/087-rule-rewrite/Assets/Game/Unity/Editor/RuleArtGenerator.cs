#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// 32×32 のドット絵を描き出す。文字ブロックは語データの全ての語を 5×7 の字形で描くので、語を足せば絵も足りる。
    /// 名詞の物は名前ごとの絵、知らない名詞は頭文字の丸。既にあるファイルは上書きしない（調整を保つ）。
    /// </summary>
    public static class RuleArtGenerator
    {
        public const string ArtRoot = "Assets/Game/Unity/Art/";
        public const string FloorFile = "Floor.png";
        public const int Size = 32;

        private static readonly Color _clear = new(0, 0, 0, 0);

        private static readonly Dictionary<char, string[]> _font = new()
        {
            ['A'] = new[] { ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            ['B'] = new[] { "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####." },
            ['C'] = new[] { ".###.", "#...#", "#....", "#....", "#....", "#...#", ".###." },
            ['D'] = new[] { "####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####." },
            ['E'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" },
            ['F'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#...." },
            ['G'] = new[] { ".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".####" },
            ['H'] = new[] { "#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" },
            ['I'] = new[] { ".###.", "..#..", "..#..", "..#..", "..#..", "..#..", ".###." },
            ['J'] = new[] { "..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##.." },
            ['K'] = new[] { "#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#" },
            ['L'] = new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" },
            ['M'] = new[] { "#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#", "#...#" },
            ['N'] = new[] { "#...#", "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#" },
            ['O'] = new[] { ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            ['P'] = new[] { "####.", "#...#", "#...#", "####.", "#....", "#....", "#...." },
            ['Q'] = new[] { ".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#" },
            ['R'] = new[] { "####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#" },
            ['S'] = new[] { ".####", "#....", "#....", ".###.", "....#", "....#", "####." },
            ['T'] = new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#.." },
            ['U'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." },
            ['V'] = new[] { "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#.." },
            ['W'] = new[] { "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "#.#.#", ".#.#." },
            ['X'] = new[] { "#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#" },
            ['Y'] = new[] { "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.." },
            ['Z'] = new[] { "#####", "....#", "...#.", "..#..", ".#...", "#....", "#####" },
        };

        public static string ThingFile(string noun) => "Thing_" + noun + ".png";

        public static string TextFile(string word) => "Text_" + word + ".png";

        /// <summary>語データの全ての語の絵と床を、無ければ描く。</summary>
        public static void GenerateIfMissing(WordBook words)
        {
            if (words == null) { throw new ArgumentNullException(nameof(words)); }
            Directory.CreateDirectory(ArtRoot);
            var created = new List<string>();
            Save(created, FloorFile, Floor);
            foreach (string noun in words.Nouns)
            {
                Save(created, ThingFile(noun), Thing(noun));
                Save(created, TextFile(noun), TextTile(noun, RulePalette.Noun));
            }

            Save(created, TextFile(WordBook.IsName), TextTile(WordBook.IsName, RulePalette.Is));
            foreach (var p in words.Properties) { Save(created, TextFile(p.Name), TextTile(p.Name, RulePalette.Property(p.Traits))); }
            AssetDatabase.Refresh();
            foreach (var path in created) { Import(path, path.EndsWith(FloorFile, StringComparison.Ordinal)); }
        }

        private static void Save(List<string> created, string file, Func<int, int, Color> paint)
        {
            var path = ArtRoot + file;
            if (File.Exists(path)) { return; }
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++) { texture.SetPixel(x, Size - 1 - y, paint(x, y)); }
            }

            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            created.Add(path);
        }

        private static void Import(string path, bool repeat)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = Size;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        // 以下の絵は x・y とも 0〜31、y は下向き。

        private static Color Floor(int x, int y)
        {
            var c = RulePalette.Floor;
            return x == 0 || y == 0 ? Color.Lerp(c, Color.white, 0.06f) : c;
        }

        /// <summary>文字ブロック：暗い札に語の色の縁と字。2 文字までは 2 倍、5 文字以上は 2 段。</summary>
        public static Func<int, int, Color> TextTile(string word, Color color)
        {
            if (word == null) { throw new ArgumentNullException(nameof(word)); }
            var ink = new bool[Size, Size];
            int scale = word.Length <= 2 ? 2 : 1;
            int perRow = word.Length <= 4 ? word.Length : (word.Length + 1) / 2;
            int rows = (word.Length + perRow - 1) / perRow;
            int height = (rows * 7 * scale) + ((rows - 1) * 3);
            int top = (Size - height) / 2;
            for (int r = 0; r < rows; r++)
            {
                string part = word.Substring(r * perRow, Math.Min(perRow, word.Length - (r * perRow)));
                int width = ((part.Length * 6) - 1) * scale;
                int left = (Size - width) / 2;
                for (int i = 0; i < part.Length; i++)
                {
                    if (!_font.TryGetValue(part[i], out var glyph)) { continue; }
                    for (int gy = 0; gy < 7; gy++)
                    {
                        for (int gx = 0; gx < 5; gx++)
                        {
                            if (glyph[gy][gx] != '#') { continue; }
                            for (int s = 0; s < scale * scale; s++)
                            {
                                ink[left + (((i * 6) + gx) * scale) + (s % scale), top + (r * ((7 * scale) + 3)) + (gy * scale) + (s / scale)] = true;
                            }
                        }
                    }
                }
            }

            return (x, y) =>
            {
                if (x < 1 || y < 1 || x > Size - 2 || y > Size - 2) { return _clear; }
                bool corner = (x == 1 || x == Size - 2) && (y == 1 || y == Size - 2);
                if (corner) { return _clear; }
                if (x == 1 || y == 1 || x == Size - 2 || y == Size - 2) { return Color.Lerp(color, Color.black, 0.35f); }
                return ink[x, y] ? color : RulePalette.TextTile;
            };
        }

        private static Func<int, int, Color> Thing(string noun) => noun switch
        {
            "BOT" => Bot,
            "WALL" => Wall,
            "CRATE" => Crate,
            "STAR" => Star,
            "POOL" => Pool,
            "EMBER" => Ember,
            _ => Unknown(noun),
        };

        private static Color Bot(int x, int y)
        {
            var body = new Color(0.93f, 0.90f, 0.82f);
            var dark = new Color(0.25f, 0.22f, 0.28f);
            if (x >= 15 && x <= 16 && y >= 2 && y <= 5) { return y <= 3 ? new Color(1f, 0.35f, 0.35f) : dark; }
            if (x >= 9 && x <= 22 && y >= 6 && y <= 14)
            {
                if (x == 9 || x == 22 || y == 6 || y == 14) { return dark; }
                if ((x == 13 || x == 18) && y >= 9 && y <= 11) { return new Color(0.2f, 0.85f, 1f); }
                return body;
            }

            if (x >= 7 && x <= 24 && y >= 15 && y <= 26)
            {
                if (x == 7 || x == 24 || y == 26) { return dark; }
                if (x >= 12 && x <= 19 && y >= 18 && y <= 22) { return Color.Lerp(body, dark, 0.3f); }
                return body;
            }

            if (y >= 27 && y <= 29 && ((x >= 10 && x <= 13) || (x >= 18 && x <= 21))) { return dark; }
            return _clear;
        }

        private static Color Wall(int x, int y)
        {
            var brick = new Color(0.50f, 0.34f, 0.28f);
            var mortar = new Color(0.26f, 0.19f, 0.18f);
            int row = y / 8;
            if (y % 8 == 7) { return mortar; }
            if ((x + ((row % 2) * 8)) % 16 == 15) { return mortar; }
            return y % 8 == 0 ? Color.Lerp(brick, Color.white, 0.12f) : brick;
        }

        private static Color Crate(int x, int y)
        {
            var wood = new Color(0.72f, 0.50f, 0.27f);
            var dark = new Color(0.36f, 0.23f, 0.12f);
            if (x < 3 || y < 3 || x > 28 || y > 28) { return _clear; }
            if (x == 3 || y == 3 || x == 28 || y == 28) { return dark; }
            if (x <= 6 || y <= 6 || x >= 25 || y >= 25) { return Color.Lerp(wood, Color.white, 0.12f); }
            if (Math.Abs(x - y) <= 1) { return dark; }
            return (y % 5 == 0) ? Color.Lerp(wood, Color.black, 0.15f) : wood;
        }

        private static Color Star(int x, int y)
        {
            float cx = x - 15.5f;
            float cy = y - 16.5f;
            float r = Mathf.Sqrt((cx * cx) + (cy * cy));
            float a = Mathf.Atan2(cx, -cy);
            float k = Mathf.Repeat(a, 2f * Mathf.PI / 5f) / (2f * Mathf.PI / 5f);
            float edge = Mathf.Lerp(5.5f, 13f, Mathf.Abs(k - 0.5f) * 2f);
            if (r > edge) { return _clear; }
            return r > edge - 1.5f ? new Color(0.75f, 0.50f, 0.05f) : r < 4f ? new Color(1f, 0.98f, 0.70f) : new Color(1f, 0.85f, 0.20f);
        }

        private static Color Pool(int x, int y)
        {
            var water = new Color(0.13f, 0.32f, 0.66f);
            int wave = (y + (x / 4 % 2)) % 8;
            if (wave == 0 && x % 8 < 5) { return Color.Lerp(water, Color.white, 0.35f); }
            return Color.Lerp(water, Color.black, (y % 16) / 60f);
        }

        private static Color Ember(int x, int y)
        {
            uint h = (uint)((x * 73856093) ^ (y * 19349663));
            h ^= h >> 13;
            h *= 0x5bd1e995;
            h ^= h >> 15;
            float n = (h & 0xff) / 255f;
            var baseColor = new Color(0.42f, 0.10f, 0.06f);
            if (n > 0.96f) { return new Color(1f, 0.85f, 0.30f); }
            if (n > 0.84f) { return new Color(0.95f, 0.40f, 0.12f); }
            return Color.Lerp(baseColor, Color.black, n * 0.4f);
        }

        private static Func<int, int, Color> Unknown(string noun)
        {
            var letter = TextTile(noun.Substring(0, 1), Color.white);
            return (x, y) =>
            {
                float cx = x - 15.5f;
                float cy = y - 15.5f;
                if ((cx * cx) + (cy * cy) > 13f * 13f) { return _clear; }
                var c = letter(x, y);
                return c == Color.white ? Color.white : new Color(0.45f, 0.40f, 0.60f);
            };
        }
    }
}
