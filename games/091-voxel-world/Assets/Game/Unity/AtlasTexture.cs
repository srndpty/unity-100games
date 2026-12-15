using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// ブロックのテクスチャアトラス（4×2 タイル）を手続きで描く。素材ファイルは同梱しない。
    /// タイルの並びは <see cref="BlockTiles"/> の定数と一致させる（0〜3 が上段、4〜7 が下段）。
    /// </summary>
    internal static class AtlasTexture
    {
        internal const int TilePixels = 64;
        internal const int Width = TilePixels * BlockTiles.AtlasColumns;
        internal const int Height = TilePixels * BlockTiles.AtlasRows;

        internal static Texture2D Create()
        {
            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, mipChain: true)
            {
                name = "Block atlas",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4,
            };
            var pixels = new Color32[Width * Height];
            for (var tile = 0; tile < BlockTiles.TileCount; tile++)
            {
                PaintTile(pixels, tile);
            }

            texture.SetPixels32(pixels);
            texture.Apply(updateMipmaps: true);
            return texture;
        }

        /// <summary>ホットバー表示用の代表色（タイルの地色）。</summary>
        internal static Color Swatch(BlockKind kind) => kind switch
        {
            BlockKind.Grass => new Color(0.42f, 0.72f, 0.30f),
            BlockKind.Dirt => new Color(0.55f, 0.38f, 0.24f),
            BlockKind.Stone => new Color(0.55f, 0.56f, 0.58f),
            BlockKind.Log => new Color(0.45f, 0.33f, 0.20f),
            BlockKind.Leaves => new Color(0.25f, 0.52f, 0.24f),
            BlockKind.Sand => new Color(0.88f, 0.80f, 0.58f),
            _ => Color.white,
        };

        private static void PaintTile(Color32[] pixels, int tile)
        {
            var originX = (tile % BlockTiles.AtlasColumns) * TilePixels;
            // UV の原点は左下。タイル 0〜3 は上段（v の大きい側）。
            var originY = (BlockTiles.AtlasRows - 1 - (tile / BlockTiles.AtlasColumns)) * TilePixels;
            for (var y = 0; y < TilePixels; y++)
            {
                for (var x = 0; x < TilePixels; x++)
                {
                    pixels[((originY + y) * Width) + originX + x] = Pixel(tile, x, y);
                }
            }
        }

        private static Color32 Pixel(int tile, int x, int y)
        {
            // 決定的な斑点。座標とタイルから作るので、生成のたびに同じ絵になる。
            var noise = Hash(tile, x / 4, y / 4) % 100 / 100f;
            var fine = Hash(tile + 31, x, y) % 100 / 100f;
            var shade = 0.82f + (0.28f * noise) + (0.08f * fine);
            Color baseColor;
            switch (tile)
            {
                case BlockTiles.GrassTop:
                    baseColor = new Color(0.40f, 0.70f, 0.28f);
                    break;
                case BlockTiles.GrassSide:
                    // 上端は草、下は土。境目は斑点で崩す。
                    baseColor = y > TilePixels - 14 - (Hash(tile, x / 4, 0) % 8)
                        ? new Color(0.40f, 0.68f, 0.28f)
                        : new Color(0.55f, 0.38f, 0.24f);
                    break;
                case BlockTiles.Dirt:
                    baseColor = new Color(0.55f, 0.38f, 0.24f);
                    break;
                case BlockTiles.Stone:
                    baseColor = new Color(0.55f, 0.56f, 0.58f);
                    if ((x + (y * 2)) % 23 == 0)
                    {
                        shade *= 0.8f;
                    }

                    break;
                case BlockTiles.LogSide:
                    baseColor = new Color(0.45f, 0.33f, 0.20f);
                    if (x % 16 < 3)
                    {
                        shade *= 0.72f;
                    }

                    break;
                case BlockTiles.LogEnd:
                    var ring = System.Math.Max(System.Math.Abs(x - 32), System.Math.Abs(y - 32));
                    baseColor = ring % 10 < 5
                        ? new Color(0.76f, 0.60f, 0.38f)
                        : new Color(0.60f, 0.45f, 0.27f);
                    break;
                case BlockTiles.Leaves:
                    baseColor = new Color(0.24f, 0.50f, 0.22f);
                    if (Hash(tile, x / 3, y / 3) % 5 == 0)
                    {
                        shade *= 0.55f;
                    }

                    break;
                default: // Sand
                    baseColor = new Color(0.88f, 0.80f, 0.58f);
                    break;
            }

            return new Color(
                Mathf.Clamp01(baseColor.r * shade),
                Mathf.Clamp01(baseColor.g * shade),
                Mathf.Clamp01(baseColor.b * shade));
        }

        private static int Hash(int seed, int x, int y)
        {
            var value = unchecked((seed * 374761393) + (x * 668265263) + (y * -2048144777));
            value = unchecked((value ^ (value >> 13)) * 1274126177);
            return (value ^ (value >> 16)) & 0x7fffffff;
        }
    }
}
