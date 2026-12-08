#nullable enable
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。盤のマスの整数座標（<see cref="StandardBoard"/> の外周、左下が (0,0)）を 1 マス <see cref="Cell"/> のワールドの座標にする。
    /// HUD は高さ 1080 基準で、上の帯・下の帯・右のプレイヤーの表を除いた領域に盤が収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class KorokoroLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 72f;
        public const float BottomBand = 132f;

        /// <summary>右のプレイヤーの表の幅。</summary>
        public const float SidePanel = 560f;

        public const float Margin = 40f;
        public const float Cell = 1f;

        /// <summary>盤を収める範囲（土台の縁を含む）。</summary>
        public const float FieldLeft = -0.7f;
        public const float FieldRight = ((StandardBoard.Width - 1) * Cell) + 0.7f;
        public const float FieldBottom = -0.7f;
        public const float FieldTop = ((StandardBoard.Height - 1) * Cell) + 0.7f;

        public static float FieldWidth => FieldRight - FieldLeft;

        public static float FieldHeight => FieldTop - FieldBottom;

        public static Vector2 FieldCenter => new((FieldLeft + FieldRight) / 2f, (FieldBottom + FieldTop) / 2f);

        /// <summary>盤を置ける縦の画素（基準の高さで）。</summary>
        public static float AvailableHeight => ReferenceHeight - TopBand - BottomBand - (2f * Margin);

        /// <summary>縦横比 <paramref name="aspect"/> で盤全体が帯と表の間に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var width = (ReferenceHeight * Mathf.Max(1f, aspect)) - SidePanel - (2f * Margin);
            var byWidth = FieldWidth * ReferenceHeight / (2f * Mathf.Max(200f, width));
            var byHeight = FieldHeight * ReferenceHeight / (2f * AvailableHeight);
            return Mathf.Max(byWidth, byHeight);
        }

        /// <summary>盤の中心が、帯と表を除いた領域の中心に来るカメラの位置。</summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var perPixel = 2f * CameraSizeFor(aspect) / ReferenceHeight;
            var regionCenterFromTop = (TopBand + (ReferenceHeight - BottomBand)) / 2f;
            var center = FieldCenter;
            return new Vector3(
                center.x + (SidePanel / 2f * perPixel),
                center.y - (((ReferenceHeight / 2f) - regionCenterFromTop) * perPixel),
                -10f);
        }

        public static Vector3 ToWorld(Vec2i cell, float z = 0f) => new(cell.X * Cell, cell.Y * Cell, z);

        /// <summary>マスの中心。</summary>
        public static Vector3 SquareWorld(BoardLayout board, int square) => ToWorld(board.CellAt(square));

        /// <summary>輪の内側の中央（サイコロを置く）。</summary>
        public static Vector3 InnerCenter => new((StandardBoard.Width - 1) * Cell / 2f, (StandardBoard.Height - 1) * Cell / 2f, 0f);
    }
}
