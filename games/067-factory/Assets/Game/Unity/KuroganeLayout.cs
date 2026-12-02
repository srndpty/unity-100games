#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。地図の 1 マスを 1 ワールド単位にし、マス (x, y) の中心は (x + 0.5, y + 0.5)。地図 24 × 14 は [0, 24) × [0, 14)。
    /// HUD は 1920 × 1080 基準で、上の帯・下の帯・右の工程の表を除いた領域に地図が収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class KuroganeLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 80f;
        public const float BottomBand = 132f;
        public const float SidePanel = 500f;
        public const float Margin = 0.3f;

        public static int FieldWidth => FactoryRules.Default.Map.Width;

        public static int FieldHeight => FactoryRules.Default.Map.Height;

        /// <summary>縦横比 <paramref name="aspect"/> で地図全体が帯と表の間に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            aspect = Mathf.Max(1f, aspect);
            var heightFraction = 1f - ((TopBand + BottomBand) / ReferenceHeight);
            var widthFraction = 1f - (SidePanel / (ReferenceHeight * aspect));
            var byHeight = (FieldHeight + (2 * Margin)) / (2f * heightFraction);
            var byWidth = (FieldWidth + (2 * Margin)) / (2f * aspect * widthFraction);
            return Mathf.Max(byHeight, byWidth);
        }

        /// <summary>地図の中央が帯と表の間の中央に来るカメラの位置。</summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var size = CameraSizeFor(aspect);
            var worldPerPixel = 2f * size / ReferenceHeight;
            var x = (FieldWidth / 2f) + (SidePanel / 2f * worldPerPixel);
            var y = (FieldHeight / 2f) - ((BottomBand - TopBand) / 2f * worldPerPixel);
            return new Vector3(x, y, -10f);
        }

        /// <summary>マスの中心のワールドの座標。</summary>
        public static Vector3 CellCenter(FactoryMap map, int cell, float z = 0f) => new(map.XOf(cell) + 0.5f, map.YOf(cell) + 0.5f, z);

        /// <summary>ワールドの点のマス（地図の外は −1）。</summary>
        public static int CellAt(FactoryMap map, Vector3 world)
        {
            var x = Mathf.FloorToInt(world.x);
            var y = Mathf.FloorToInt(world.y);
            return map.Contains(x, y) ? map.CellOf(x, y) : -1;
        }

        /// <summary>向きの単位ベクトル。</summary>
        public static Vector2 Vector(Dir d) => new(Dirs.Dx(d), Dirs.Dy(d));
    }
}
