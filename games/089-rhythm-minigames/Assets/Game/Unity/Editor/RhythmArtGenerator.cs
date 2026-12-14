#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>白い基本の形（円・四角・三角・矢印）を描き出す。色は SpriteRenderer で付ける。1 単位の大きさで、基準点は中心。既にあるファイルは上書きしない。</summary>
    public static class RhythmArtGenerator
    {
        public const string ArtRoot = "Assets/Game/Unity/Art/";
        private const int Size = 64;

        public enum Shape { Circle, Square, Triangle, Arrow }

        public static string PathOf(Shape shape) => ArtRoot + shape + ".png";

        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtRoot);
            var created = new List<string>();
            foreach (Shape shape in Enum.GetValues(typeof(Shape)))
            {
                var path = PathOf(shape);
                if (File.Exists(path)) { continue; }
                var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
                for (var y = 0; y < Size; y++)
                {
                    for (var x = 0; x < Size; x++)
                    {
                        // 4×4 の副標本で縁を滑らかにする。
                        var cover = 0;
                        for (var sy = 0; sy < 4; sy++)
                        {
                            for (var sx = 0; sx < 4; sx++)
                            {
                                var u = ((x + ((sx + 0.5f) / 4f)) / Size) - 0.5f;
                                var v = ((y + ((sy + 0.5f) / 4f)) / Size) - 0.5f;
                                if (Inside(shape, u, v)) { cover++; }
                            }
                        }

                        texture.SetPixel(x, y, new Color(1f, 1f, 1f, cover / 16f));
                    }
                }

                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                created.Add(path);
            }

            AssetDatabase.Refresh();
            foreach (var path in created) { Import(path); }
        }

        // u・v は -0.5〜0.5（v は上向き）。
        private static bool Inside(Shape shape, float u, float v) => shape switch
        {
            Shape.Circle => (u * u) + (v * v) <= 0.25f,
            Shape.Square => true,
            Shape.Triangle => v >= -0.5f && Math.Abs(u) <= (0.5f - v) * 0.5f,
            _ => Arrow(u, v),
        };

        // 上向きの矢印：上半分は三角、下半分は軸。
        private static bool Arrow(float u, float v)
        {
            if (v >= 0f) { return Math.Abs(u) <= (0.5f - v) * 0.9f; }
            return Math.Abs(u) <= 0.13f;
        }

        private static void Import(string path)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = Size;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Center;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }
    }
}
