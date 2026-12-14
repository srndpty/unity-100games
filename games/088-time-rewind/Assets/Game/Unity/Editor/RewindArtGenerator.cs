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
    /// ドット絵を描き出す。1 マス = 16 px（Core の 1 px = <see cref="Units.Pixel"/>）で、絵の大きさは Core の当たりの箱と同じ。
    /// 基準点は左下。緑の物（時間免疫）は明るい縁で光らせる。既にあるファイルは上書きしない（調整を保つ）。
    /// </summary>
    public static class RewindArtGenerator
    {
        public const string ArtRoot = "Assets/Game/Unity/Art/";
        public const int Tile = Units.Tile / Units.Pixel;

        private static readonly Color _clear = new(0, 0, 0, 0);

        public static string FileOf(Art art) => art + ".png";

        /// <summary>全ての絵を、無ければ描く。</summary>
        public static void GenerateIfMissing()
        {
            Directory.CreateDirectory(ArtRoot);
            var created = new List<(string Path, bool Repeat)>();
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
                created.Add((path, art is Art.Backdrop or Art.Platform));
            }

            AssetDatabase.Refresh();
            foreach (var (path, repeat) in created) { Import(path, repeat); }
        }

        private static void Import(string path, bool repeat)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = Tile;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.BottomLeft;
            settings.spritePivot = Vector2.zero;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        // 以下の絵は y が下向き（0 が上端）。

        private static (int W, int H, Func<int, int, Color> Paint) Painter(Art art) => art switch
        {
            Art.Backdrop => (Tile, Tile, Backdrop),
            Art.Solid => (Tile, Tile, Solid),
            Art.Spike => (Tile, Tile, Spike),
            Art.Crumble => (Tile, Tile, (x, y) => Crumble(x, y, false)),
            Art.CrumbleArmed => (Tile, Tile, (x, y) => Crumble(x, y, true)),
            Art.DoorClosed => (Tile, Tile, (x, y) => Door(x, y, false)),
            Art.DoorOpen => (Tile, Tile, (x, y) => Door(x, y, true)),
            Art.TimedSwitch => (Tile, Tile, (x, y) => Plate(x, y, RewindPalette.Timed, false, false)),
            Art.TimedSwitchOn => (Tile, Tile, (x, y) => Plate(x, y, RewindPalette.Timed, true, false)),
            Art.GreenSwitch => (Tile, Tile, (x, y) => Plate(x, y, RewindPalette.Immune, false, true)),
            Art.GreenSwitchOn => (Tile, Tile, (x, y) => Plate(x, y, RewindPalette.Immune, true, true)),
            Art.GoalClosed => (Tile, Tile, (x, y) => Goal(x, y, false)),
            Art.GoalOpen => (Tile, Tile, (x, y) => Goal(x, y, true)),
            Art.Player => (Game.Core.Player.Width / Units.Pixel, Game.Core.Player.Height / Units.Pixel, (x, y) => Player(x, y, false)),
            Art.PlayerFallen => (Game.Core.Player.Width / Units.Pixel, Game.Core.Player.Height / Units.Pixel, (x, y) => Player(x, y, true)),
            Art.Walker => (Game.Core.Mover.WalkerWidth / Units.Pixel, Game.Core.Mover.WalkerHeight / Units.Pixel, Walker),
            Art.Platform => (Tile, Game.Core.Mover.PlatformHeight / Units.Pixel, Platform),
            _ => throw new ArgumentOutOfRangeException(nameof(art)),
        };

        private static Color Backdrop(int x, int y) =>
            (x == 0 && y % 4 == 0) || (y == 0 && x % 4 == 0) ? Color.Lerp(RewindPalette.Backdrop, Color.white, 0.04f) : RewindPalette.Backdrop;

        private static Color Solid(int x, int y)
        {
            if (y == 0) { return Color.Lerp(RewindPalette.Stone, Color.white, 0.25f); }
            if (x == Tile - 1 || y == Tile - 1) { return RewindPalette.StoneDark; }
            if ((y == 7 && x != 3) || (x == 8 && y < 7) || (x == 3 && y > 7)) { return RewindPalette.StoneDark; }
            return RewindPalette.Stone;
        }

        // トゲは下半分（Core の当たりは下半分の箱）。1 マスに 2 本の三角の刃で、刃先は赤く、根元に暗い台を置く。
        private static Color Spike(int x, int y)
        {
            const int top = Tile / 2;
            if (y < top) { return _clear; }
            if (y >= Tile - 2) { return y == Tile - 2 ? RewindPalette.SpikeDanger : Color.Lerp(RewindPalette.SpikeDanger, Color.black, 0.55f); }

            // 刃：幅 8 px、高さ 6 px（top〜top+5）。中心は 3.5 と 11.5。
            var cx = (x % 8) - 3.5f;
            var row = y - top;
            var half = (row + 1) * 4f / 6f;
            if (Math.Abs(cx) > half) { return _clear; }
            if (row <= 1) { return RewindPalette.SpikeDanger; }
            if (Math.Abs(cx) > half - 1f) { return Color.Lerp(RewindPalette.Spike, Color.black, 0.45f); }
            return cx < 0 ? RewindPalette.Spike : Color.Lerp(RewindPalette.Spike, Color.black, 0.2f);
        }

        private static Color Crumble(int x, int y, bool armed)
        {
            var c = armed ? Color.Lerp(RewindPalette.Crumble, new Color(1f, 0.4f, 0.2f), 0.35f) : RewindPalette.Crumble;
            if (y == 0) { return Color.Lerp(c, Color.white, 0.25f); }
            if (x == Tile - 1 || y == Tile - 1) { return Color.Lerp(c, Color.black, 0.45f); }
            var crack = armed ? (x + y) % 6 == 0 || Math.Abs(x - (Tile - y)) == 0 : (x + (y * 3)) % 11 == 0;
            return crack ? Color.Lerp(c, Color.black, 0.5f) : c;
        }

        private static Color Door(int x, int y, bool open)
        {
            var frame = Color.Lerp(RewindPalette.Timed, Color.black, 0.45f);
            if (x <= 1 || x >= Tile - 2) { return frame; }
            if (open) { return _clear; }
            return x % 4 == 0 ? Color.Lerp(RewindPalette.Timed, Color.black, 0.25f) : RewindPalette.Timed;
        }

        // スイッチの板は下 4 px（Core の当たりは下 1/4 マス）。押されると平たくなる。緑は光る縁。
        private static Color Plate(int x, int y, Color color, bool on, bool glow)
        {
            var top = on ? Tile - 2 : Tile - 4;
            if (y >= top && x >= 2 && x <= Tile - 3) { return y == top ? Color.Lerp(color, Color.white, 0.35f) : color; }
            if (y >= Tile - 1) { return Color.Lerp(color, Color.black, 0.5f); }
            if (glow && !on && y >= top - 2 && y < top && x >= 4 && x <= Tile - 5) { return new Color(color.r, color.g, color.b, 0.35f); }
            if (glow && on && y >= top - 6 && y < top && (x == 7 || x == 8)) { return new Color(color.r, color.g, color.b, 0.6f - ((top - y) * 0.08f)); }
            return _clear;
        }

        private static Color Goal(int x, int y, bool open)
        {
            var frame = open ? RewindPalette.Immune : RewindPalette.ImmuneDark;
            if (y == 0 || x <= 1 || x >= Tile - 2) { return frame; }
            if (open) { return Color.Lerp(RewindPalette.Goal, Color.white, (Tile - y) / 40f); }
            return (x + y) % 5 == 0 ? Color.Lerp(RewindPalette.ImmuneDark, Color.black, 0.4f) : Color.Lerp(RewindPalette.ImmuneDark, Color.black, 0.65f);
        }

        // 10×14 px。右向きに描く（左向きは描画で反転する）。
        private static Color Player(int x, int y, bool fallen)
        {
            var body = fallen ? new Color(0.55f, 0.55f, 0.62f) : RewindPalette.Player;
            var dark = new Color(0.18f, 0.20f, 0.30f);
            if (y <= 6 && x >= 1 && x <= 8)
            {
                if (y == 0 || x == 1 || x == 8) { return dark; }
                if (y >= 2 && y <= 4 && (x == 5 || x == 7)) { return fallen ? dark : new Color(0.3f, 0.9f, 1f); }
                return body;
            }

            if (y >= 7 && y <= 11 && x >= 2 && x <= 7) { return x == 2 || x == 7 ? dark : Color.Lerp(body, dark, 0.2f); }
            if (y >= 12 && ((x >= 2 && x <= 3) || (x >= 6 && x <= 7))) { return dark; }
            return _clear;
        }

        // 14×12 px。右向き。
        private static Color Walker(int x, int y)
        {
            var c = RewindPalette.Walker;
            var dark = Color.Lerp(c, Color.black, 0.55f);
            if (y >= 10) { return x % 4 == 1 || x % 4 == 2 ? dark : _clear; }
            if (y <= 1 && (x <= 1 || x >= 12)) { return _clear; }
            if (y >= 3 && y <= 5 && (x == 9 || x == 11)) { return Color.white; }
            if (x == 0 || x == 13 || y == 0 || y == 9) { return dark; }
            return c;
        }

        // 16×4 px。並べて足場の幅にする。緑の光る縁。
        private static Color Platform(int x, int y)
        {
            if (y == 0) { return Color.Lerp(RewindPalette.Immune, Color.white, 0.4f); }
            if (y == 3) { return RewindPalette.ImmuneDark; }
            return x % 8 == 0 ? RewindPalette.ImmuneDark : RewindPalette.Immune;
        }
    }
}
