#nullable enable
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。道路網の座標（1600 × 900、100 = 1 ワールド単位）をワールドの座標 [0, 16) × [0, 9) にする。HUD は高さ 1080 基準で、
    /// 上の帯・下の帯・右の板を除いた領域に地図が収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class HakobiLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 72f;
        public const float BottomBand = 96f;
        public const float PanelWidth = 600f;
        public const float Margin = 0.5f;
        public const float UnitsPerWorld = 100f;
        public const float FieldWidth = 16f;
        public const float FieldHeight = 9f;

        /// <summary>縦横比 <paramref name="aspect"/> で地図全体が帯と板の間に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var width = (ReferenceHeight * Mathf.Max(1f, aspect)) - PanelWidth;
            var byHeight = (FieldHeight + (2 * Margin)) * ReferenceHeight / (2f * (ReferenceHeight - TopBand - BottomBand));
            var byWidth = (FieldWidth + (2 * Margin)) * ReferenceHeight / (2f * Mathf.Max(200f, width));
            return Mathf.Max(byHeight, byWidth);
        }

        /// <summary>地図の中央が帯と板の間の中央に来るカメラの位置。</summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var size = CameraSizeFor(aspect);
            var perPixel = 2f * size / ReferenceHeight;
            return new Vector3((FieldWidth / 2f) + (PanelWidth / 2f * perPixel), (FieldHeight / 2f) - ((BottomBand - TopBand) / 2f * perPixel), -10f);
        }

        public static Vector3 ToWorld(Vec2i at, float z = 0f) => new(at.X / UnitsPerWorld, at.Y / UnitsPerWorld, z);
    }
}
