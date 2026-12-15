#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using TileMotion;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Unity.Editor
{
    /// <summary>
    /// ドット絵を描き出す。1 マス = 16 px（Core の 1 px = <see cref="Units.Pixel"/>）で、自機の絵は Core の当たりの箱と同じ 10 × 14 px。
    /// マスの基準点は左下、自機の基準点は中心（重力の向きに回す）。既にあるファイルは上書きしない（調整を保つ）。
    /// </summary>
    public static class GravityArtGenerator
    {
        public const string ArtRoot = "Assets/Game/Unity/Art/";
        public const int Tile = Units.Tile / Units.Pixel;

        private static readonly Color _clear = new(0, 0, 0, 0);

        public static string FileOf(Art art) => art + ".png";

        /// <summary>全ての絵を、無ければ描く。</summary>
        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtRoot);
            var created = new List<(string Path, Art Art)>();
            foreach (Art art in Enum.GetValues(typeof(Art)))
            {
                var (w, h, paint) = Painter(art);
                var path = ArtRoot + FileOf(art);
                if (File.Exists(path)) { continue; }
                var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
                for (var y = 0; y < h; y++)
                {
                    for (var x = 0; x < w; x++) { texture.SetPixel(x, h - 1 - y, paint(x, y)); }
                }

                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                created.Add((path, art));
            }

            AssetDatabase.Refresh();
            foreach (var (path, art) in created) { Import(path, art); }
        }

        private static void Import(string path, Art art)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = Tile;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.wrapMode = art == Art.Backdrop ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            var centered = art is Art.Player or Art.PlayerFallen;
            settings.spriteAlignment = centered ? (int)SpriteAlignment.Center : (int)SpriteAlignment.BottomLeft;
            settings.spritePivot = centered ? new Vector2(0.5f, 0.5f) : Vector2.zero;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        // 以下の絵は y が下向き（0 が上端）。

        private static (int W, int H, Func<int, int, Color> Paint) Painter(Art art) => art switch
        {
            Art.Backdrop => (Tile, Tile, Backdrop),
            Art.Wall => (Tile, Tile, Wall),
            Art.Lock => (Tile, Tile, Lock),
            Art.Spike => (Tile, Tile, Spike),
            Art.Goal => (Tile, Tile, Goal),
            Art.Player => (Game.Core.Player.Width / Units.Pixel, Game.Core.Player.Height / Units.Pixel, (x, y) => Player(x, y, false)),
            Art.PlayerFallen => (Game.Core.Player.Width / Units.Pixel, Game.Core.Player.Height / Units.Pixel, (x, y) => Player(x, y, true)),
            _ => throw new ArgumentOutOfRangeException(nameof(art)),
        };

        private static Color Backdrop(int x, int y) =>
            (x == 0 && y % 4 == 0) || (y == 0 && x % 4 == 0) ? Color.Lerp(GravityPalette.Backdrop, Color.white, 0.05f) : GravityPalette.Backdrop;

        // 壁はどの面にも立てるので、縁を 4 辺とも同じ明るさにする（上下の区別を描かない）。
        private static Color Wall(int x, int y)
        {
            if (x == 0 || y == 0 || x == Tile - 1 || y == Tile - 1) { return GravityPalette.WallDark; }
            if (x == 1 || y == 1 || x == Tile - 2 || y == Tile - 2) { return Color.Lerp(GravityPalette.Wall, Color.white, 0.18f); }
            return (x + y) % 7 == 0 ? Color.Lerp(GravityPalette.Wall, GravityPalette.WallDark, 0.4f) : GravityPalette.Wall;
        }

        // 灰色の床：斜めの縞（切り替えられない印）。
        private static Color Lock(int x, int y)
        {
            if (x == 0 || y == 0 || x == Tile - 1 || y == Tile - 1) { return GravityPalette.LockDark; }
            return ((x + y) / 3) % 2 == 0 ? GravityPalette.Lock : Color.Lerp(GravityPalette.Lock, GravityPalette.LockDark, 0.45f);
        }

        // トゲは向きを持たないので、当たりの箱（各辺 3 px 内側の 10 × 10）に 4 方向へ刃の出た玉を描く。
        private static Color Spike(int x, int y)
        {
            var cx = x - 7.5f;
            var cy = y - 7.5f;
            var ax = Math.Abs(cx);
            var ay = Math.Abs(cy);
            if (ax > 5f || ay > 5f) { return _clear; }
            var r = Math.Sqrt((cx * cx) + (cy * cy));
            if (r <= 2.2) { return GravityPalette.SpikeLight; }
            if (r <= 3.4) { return GravityPalette.Spike; }

            // 縦横の刃と斜めの刃。
            if ((ax < 1f && ay <= 5f) || (ay < 1f && ax <= 5f)) { return GravityPalette.Spike; }
            if (Math.Abs(ax - ay) < 0.8f && r <= 5.6) { return Color.Lerp(GravityPalette.Spike, Color.black, 0.25f); }
            return _clear;
        }

        private static Color Goal(int x, int y)
        {
            var cx = x - 7.5f;
            var cy = y - 7.5f;
            var r = Math.Sqrt((cx * cx) + (cy * cy));
            if (r > 7.2) { return _clear; }
            if (r > 5.8) { return GravityPalette.Goal; }
            if (r > 4.6) { return new Color(GravityPalette.Goal.r, GravityPalette.Goal.g, GravityPalette.Goal.b, 0.35f); }
            if (r > 2.6) { return Color.Lerp(GravityPalette.Goal, Color.white, 0.5f); }
            return Color.white;
        }

        // 10×14 px。右向きに描く（左向きは描画で反転する）。下が足（重力の側）。
        private static Color Player(int x, int y, bool fallen)
        {
            var body = fallen ? new Color(0.50f, 0.50f, 0.58f) : GravityPalette.Player;
            var dark = new Color(0.16f, 0.18f, 0.28f);
            var accent = fallen ? dark : GravityPalette.PlayerAccent;
            if (y <= 6 && x >= 1 && x <= 8)
            {
                if (y == 0 || x == 1 || x == 8) { return dark; }
                if (y >= 2 && y <= 4 && (x == 5 || x == 7)) { return accent; }
                return body;
            }

            if (y >= 7 && y <= 11 && x >= 2 && x <= 7)
            {
                if (x == 2 || x == 7) { return dark; }
                return y == 9 ? accent : Color.Lerp(body, dark, 0.2f);
            }

            if (y >= 12 && ((x >= 2 && x <= 3) || (x >= 6 && x <= 7))) { return dark; }
            return _clear;
        }
    }
}
