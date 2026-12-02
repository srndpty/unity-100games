#nullable enable
using Game.Core;
using IntGeometry;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 画面の配置。地図の単位（1000 = 1 ワールド単位）をワールドの座標にし、地図 16 × 9 は [0, 16) × [0, 9)。HUD は 1920 × 1080 基準で、
    /// 上の帯と下の帯を除いた領域に地図が収まるよう、カメラの大きさと位置を画面の縦横比から決める（横長の範囲だけ）。
    /// </summary>
    public static class MusubiLayout
    {
        public const float ReferenceHeight = 1080f;
        public const float TopBand = 80f;
        public const float BottomBand = 120f;
        public const float Margin = 0.6f;
        public const float UnitsPerWorld = 1000f;

        public static float FieldWidth => MetroConfig.FieldWidth / UnitsPerWorld;

        public static float FieldHeight => MetroConfig.FieldHeight / UnitsPerWorld;

        /// <summary>縦横比 <paramref name="aspect"/> で地図全体が帯の間に収まる正投影の大きさ。</summary>
        public static float CameraSizeFor(float aspect)
        {
            var bands = (TopBand + BottomBand) / ReferenceHeight;
            var byHeight = (FieldHeight + (2 * Margin)) / (2f * (1f - bands));
            var byWidth = (FieldWidth + (2 * Margin)) / (2f * Mathf.Max(0.2f, aspect));
            return Mathf.Max(byHeight, byWidth);
        }

        /// <summary>地図の中央が帯の間の中央に来るカメラの位置。</summary>
        public static Vector3 CameraPositionFor(float aspect)
        {
            var size = CameraSizeFor(aspect);
            var shift = size * (BottomBand - TopBand) / ReferenceHeight;
            return new Vector3(FieldWidth / 2f, (FieldHeight / 2f) - shift, -10f);
        }

        public static Vector3 ToWorld(Vec2i at, float z = 0f) => new(at.X / UnitsPerWorld, at.Y / UnitsPerWorld, z);

        public static Vec2i ToField(Vector3 world) => new(Mathf.RoundToInt(world.x * UnitsPerWorld), Mathf.RoundToInt(world.y * UnitsPerWorld));
    }
}
