#nullable enable
using Game.App;
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。敷地の 1 マスを 1 ワールド単位にし、マス (x, y) は [x, x + 1) × [y, y + 1)、敷地 16 × 12 は [0, 16) × [0, 12)。
    /// HUD は 1920 × 1080 基準で、上の帯・下の帯・右のカタログを除いた領域に敷地が収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// 敷地の点（<see cref="LotPoint"/>、1 マス = 64）とワールドの座標の変換もここに置く。
    /// </summary>
    public static class MadoriLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 76f;
        public const float BottomBand = 112f;
        public const float SidePanel = 640f;
        public const float Margin = 0.4f;

        public static int FieldWidth => Lot.Width;

        public static int FieldHeight => Lot.Height;

        /// <summary>縦横比 <paramref name="aspect"/> で敷地全体が帯とカタログの間に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            aspect = Mathf.Max(1f, aspect);
            var heightFraction = 1f - ((TopBand + BottomBand) / ReferenceHeight);
            var widthFraction = 1f - (SidePanel / (ReferenceHeight * aspect));
            var byHeight = (FieldHeight + (2 * Margin)) / (2f * heightFraction);
            var byWidth = (FieldWidth + (2 * Margin)) / (2f * aspect * widthFraction);
            return Mathf.Max(byHeight, byWidth);
        }

        /// <summary>敷地の中央が帯とカタログの間の中央に来るカメラの位置。</summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var size = CameraSizeFor(aspect);
            var worldPerPixel = 2f * size / ReferenceHeight;
            var x = (FieldWidth / 2f) + (SidePanel / 2f * worldPerPixel);
            var y = (FieldHeight / 2f) - ((BottomBand - TopBand) / 2f * worldPerPixel);
            return new Vector3(x, y, -10f);
        }

        /// <summary>ワールドの座標の敷地の点（切り捨て）。</summary>
        public static Vec2i ToLot(Vector2 world) =>
            new(Mathf.FloorToInt(world.x * LotPoint.Scale), Mathf.FloorToInt(world.y * LotPoint.Scale));

        /// <summary>敷地の点のワールドの座標。</summary>
        public static Vector2 ToWorld(Vec2i point) => new(point.X / (float)LotPoint.Scale, point.Y / (float)LotPoint.Scale);

        public static Vector2 CellCenter(Vec2i cell) => new(cell.X + 0.5f, cell.Y + 0.5f);

        /// <summary>辺の中点。</summary>
        public static Vector2 EdgeCenter(Edge e) => e.IsVertical ? new Vector2(e.X, e.Y + 0.5f) : new Vector2(e.X + 0.5f, e.Y);
    }
}
