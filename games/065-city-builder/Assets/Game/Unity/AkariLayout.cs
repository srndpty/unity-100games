#nullable enable
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。マップのマス (x, y) はワールドの [x, x+1) × [y, y+1)（1 マス = 1 単位）。HUD は 1920 × 1080 基準で、
    /// 上の帯・下の帯・右のパネルを除いた左の領域にマップが収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class AkariLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 84f;
        public const float BottomBand = 120f;
        public const float RightPanel = 640f;
        public const float Margin = 0.4f;

        /// <summary>縦横比 <paramref name="aspect"/> でマップ全体が左の領域に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var bands = (TopBand + BottomBand) / ReferenceHeight;
            var byHeight = (CityConfig.Height + (2 * Margin)) / (2f * (1f - bands));
            var panel = RightPanel / ReferenceHeight;
            var byWidth = (CityConfig.Width + (2 * Margin)) / (2f * Mathf.Max(0.2f, aspect - panel));
            return Mathf.Max(byHeight, byWidth);
        }

        /// <summary>マップの左下が下の帯と左端の余白の内側に来るカメラの位置。</summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var size = CameraSizeFor(aspect);
            var bottom = (2f * size * BottomBand / ReferenceHeight) + Margin;
            var x = -Margin + (size * aspect);
            var y = -bottom + size;
            return new Vector3(x, y, -10f);
        }

        public static Vector3 CellCenter(int x, int y) => new(x + 0.5f, y + 0.5f, 0f);

        /// <summary>ワールドの点のマス（マップの外なら null）。</summary>
        public static Vec2i? CellAt(Vector3 world)
        {
            var x = Mathf.FloorToInt(world.x);
            var y = Mathf.FloorToInt(world.y);
            return CityRules.Inside(x, y) ? new Vec2i(x, y) : (Vec2i?)null;
        }
    }
}
