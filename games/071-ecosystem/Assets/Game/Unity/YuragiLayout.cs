#nullable enable
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。地図の 1 マスを 1 ワールド単位にし、マス (x, y) の中心は (x + 0.5, y + 0.5)。既定の地図 40 × 24 は [0, 40) × [0, 24)。
    /// HUD は 1920 × 1080 基準で、上の帯・下の帯・右の札（個体数とグラフ）を除いた領域に地図が収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class YuragiLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 72f;
        public const float BottomBand = 132f;
        public const float SidePanel = 560f;
        public const float Margin = 0.2f;

        /// <summary>既定の地図（地面の絵はこの地図から作る。設定で地図は変えられない）。</summary>
        public static EcoMap DefaultMap { get; } = EcoMap.Parse(new EcoConfig().MapRows);

        public static int FieldWidth => DefaultMap.Width;

        public static int FieldHeight => DefaultMap.Height;

        /// <summary>縦横比 <paramref name="aspect"/> で地図全体が帯と札の間に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            aspect = Mathf.Max(1f, aspect);
            var heightFraction = 1f - ((TopBand + BottomBand) / ReferenceHeight);
            var widthFraction = 1f - (SidePanel / (ReferenceHeight * aspect));
            var byHeight = (FieldHeight + (2 * Margin)) / (2f * heightFraction);
            var byWidth = (FieldWidth + (2 * Margin)) / (2f * aspect * widthFraction);
            return Mathf.Max(byHeight, byWidth);
        }

        /// <summary>地図の中央が帯と札の間の中央に来るカメラの位置。</summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var size = CameraSizeFor(aspect);
            var worldPerPixel = 2f * size / ReferenceHeight;
            var x = (FieldWidth / 2f) + (SidePanel / 2f * worldPerPixel);
            var y = (FieldHeight / 2f) - ((BottomBand - TopBand) / 2f * worldPerPixel);
            return new Vector3(x, y, -10f);
        }

        /// <summary>マスの中心のワールドの座標。</summary>
        public static Vector3 CellCenter(EcoMap map, int cell, float z = 0f)
        {
            var p = map.PointOf(cell);
            return new Vector3(p.X + 0.5f, p.Y + 0.5f, z);
        }

        /// <summary>ワールドの点のマス（地図の外は −1）。</summary>
        public static int CellAt(EcoMap map, Vector3 world)
        {
            var p = new Vec2i(Mathf.FloorToInt(world.x), Mathf.FloorToInt(world.y));
            return map.Contains(p) ? map.IndexOf(p) : -1;
        }
    }
}
