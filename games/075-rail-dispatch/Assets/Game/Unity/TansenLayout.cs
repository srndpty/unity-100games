#nullable enable
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。路線の模式図の座標（x は 0〜58 マス、y は本線 0・副本線 −1）を、横 <see cref="CellX"/>・縦 <see cref="CellY"/> のワールドの座標にする
    /// （横に長いので縦を広げ、副本線と信号を見分けやすくする）。HUD は高さ 1080 基準で、上の帯・下の帯・列車の表を除いた領域に路線が収まるよう、
    /// カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class TansenLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 72f;
        public const float BottomBand = 96f;

        /// <summary>列車の表（下の帯の上）。</summary>
        public const float TablePanel = 300f;

        public const float SideMargin = 60f;
        public const float CellX = 0.28f;
        public const float CellY = 0.9f;

        /// <summary>路線を収める範囲（駅名の札と信号の分の余白を含む）。</summary>
        public const float FieldLeft = -0.4f;
        public const float FieldRight = (58 * CellX) + 0.4f;
        public const float FieldBottom = -1.7f;
        public const float FieldTop = 0.8f;

        public static float FieldWidth => FieldRight - FieldLeft;

        public static float FieldHeight => FieldTop - FieldBottom;

        /// <summary>路線を置ける縦の画素（基準の高さで）。</summary>
        public static float AvailableHeight => ReferenceHeight - TopBand - BottomBand - TablePanel;

        /// <summary>縦横比 <paramref name="aspect"/> で路線全体が帯と表の間に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var width = (ReferenceHeight * Mathf.Max(1f, aspect)) - (2f * SideMargin);
            var byWidth = FieldWidth * ReferenceHeight / (2f * Mathf.Max(200f, width));
            var byHeight = FieldHeight * ReferenceHeight / (2f * AvailableHeight);
            return Mathf.Max(byWidth, byHeight);
        }

        /// <summary>
        /// 路線の下端が表のすぐ上に来るカメラの位置（上の帯と路線の間の空きに結果の枠を置き、路線と表を隠さない）。
        /// </summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var perPixel = 2f * CameraSizeFor(aspect) / ReferenceHeight;
            var regionBottomFromTop = TopBand + AvailableHeight;
            return new Vector3((FieldLeft + FieldRight) / 2f, FieldBottom - (((ReferenceHeight / 2f) - regionBottomFromTop) * perPixel), -10f);
        }

        /// <summary>路線の上端の、パネルの上からの画素（基準の高さで）。結果の枠はこれより上に収める。</summary>
        public static float FieldTopFromTop(float aspect)
        {
            var perPixel = 2f * CameraSizeFor(aspect) / ReferenceHeight;
            return TopBand + AvailableHeight - (FieldHeight / perPixel);
        }

        public static Vector3 ToWorld(Vec2i at, float z = 0f) => new(at.X * CellX, at.Y * CellY, z);
    }
}
