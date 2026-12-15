using Game.Core;
using UnityEngine;
using Material = Game.Core.Material;

namespace Game.Unity
{
    /// <summary>物質の色。座標ハッシュで斑点をつけて質感を出す。</summary>
    public static class MaterialColors
    {
        public static Color32 Of(Material material, int x, int y)
        {
            var shade = (int)(Hash(x, y) % 25) - 12;
            return material switch
            {
                Material.Sand => Shift(232, 196, 106, shade),
                Material.Water => Shift(52, 110, 214, shade),
                Material.Fire => Shift(246, 116 + (shade * 3), 32, shade),
                Material.Wood => Shift(128, 84, 44, shade),
                Material.Stone => Shift(116, 120, 128, shade),
                _ => new Color32(16, 20, 30, 255),
            };
        }

        public static Color Swatch(Material material) => Of(material, 0, 0);

        private static Color32 Shift(int r, int g, int b, int shade) => new(
            (byte)Mathf.Clamp(r + shade, 0, 255),
            (byte)Mathf.Clamp(g + shade, 0, 255),
            (byte)Mathf.Clamp(b + shade, 0, 255),
            255);

        private static uint Hash(int x, int y)
        {
            unchecked
            {
                var h = ((uint)x * 3266489917u) ^ ((uint)y * 668265263u);
                h ^= h >> 13;
                h *= 1274126177u;
                h ^= h >> 16;
                return h;
            }
        }
    }
}
