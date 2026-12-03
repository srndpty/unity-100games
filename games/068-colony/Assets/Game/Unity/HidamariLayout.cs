#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。地図の 1 マスを 1 ワールド単位にし、マス (x, y) の中心は (x + 0.5, y + 0.5)。地図 40 × 24 は [0, 40) × [0, 24)。
    /// HUD は 1920 × 1080 基準で、上の帯・下の帯・右の住民の札を除いた領域に地図が収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class HidamariLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 72f;
        public const float BottomBand = 128f;
        public const float SidePanel = 600f;
        public const float Margin = 0.2f;

        public static int FieldWidth => ColonyRules.Default.Map.Width;

        public static int FieldHeight => ColonyRules.Default.Map.Height;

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
        public static Vector3 CellCenter(ColonyMap map, int cell, float z = 0f) => new(map.XOf(cell) + 0.5f, map.YOf(cell) + 0.5f, z);

        /// <summary>ワールドの点のマス（地図の外は −1）。</summary>
        public static int CellAt(ColonyMap map, Vector3 world)
        {
            var x = Mathf.FloorToInt(world.x);
            var y = Mathf.FloorToInt(world.y);
            return map.Contains(x, y) ? map.CellOf(x, y) : -1;
        }

        /// <summary>
        /// 住民を描く位置：歩いている間は今のマスから次のマスへ、歩いた割合だけ進めた所（Core の状態そのもの。フレームの間を補間しない）。
        /// </summary>
        public static Vector2 ColonistPosition(ColonyMap map, Colonist c)
        {
            Vector2 from = CellCenter(map, c.Cell);
            if (!c.Moving || c.MoveTotal <= 0) { return from; }
            Vector2 to = CellCenter(map, c.Next);
            return Vector2.Lerp(from, to, Mathf.Clamp01(c.MoveDone / (float)c.MoveTotal));
        }
    }
}
