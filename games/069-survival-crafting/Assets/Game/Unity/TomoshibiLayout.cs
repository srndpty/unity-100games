#nullable enable
using Game.Core;
using TileMotion;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。地図の 1 マス（Core の 256 単位）を 1 ワールド単位にし、マス (x, y) の中心は (x + 0.5, y + 0.5)。地図 30 × 17 は [0, 30) × [0, 17)。
    /// HUD は 1920 × 1080 基準で、上の帯・下の帯・右のレシピの札を除いた領域に地図が収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class TomoshibiLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 84f;
        public const float BottomBand = 150f;
        public const float SidePanel = 520f;
        public const float Margin = 0.2f;

        private static readonly SurvivalMap _map = SurvivalRules.Create(new SurvivalConfig()).Map;

        /// <summary>既定の地図（地面の絵・Stage の容量はこの地図から決める）。</summary>
        public static SurvivalMap DefaultMap => _map;

        public static int FieldWidth => _map.Width;

        public static int FieldHeight => _map.Height;

        /// <summary>Core の単位（1 マス = <see cref="Units.Tile"/>）をワールドの単位にする。</summary>
        public static float World(int units) => units / (float)Units.Tile;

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
        public static Vector2 CellCenter(SurvivalMap map, int cell) => new(map.X(cell) + 0.5f, map.Y(cell) + 0.5f);

        /// <summary>プレイヤーの箱の中心のワールドの座標（Core の状態そのもの。フレームの間を補間しない）。</summary>
        public static Vector2 PlayerCenter(SurvivalRun run)
        {
            var c = run.PlayerCenter;
            return new Vector2(World(c.X), World(c.Y));
        }
    }
}
