using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>Core の整数の座標と Unity の座標の対応。生成スクリプト・照合・描画が同じ関数を使う。</summary>
    internal static class RoomLayout
    {
        /// <summary>区画どうしを Scene ビューで重ねないための間隔（m）。</summary>
        public const float Spacing = 80;

        /// <summary>扉の部品の照合の許容差（m）。</summary>
        public const float Tolerance = 0.0005f;

        /// <summary>受け皿の板の厚さ（m）。</summary>
        public const float PlateThickness = 0.04f;

        public static Vector3 Origin(int room) => new(room * Spacing, 0, 0);

        public static float Meters(int units) => units / (float)Vec3i.Meter;

        public static Vector3 Point(Vec3i point) => new(Meters(point.X), Meters(point.Y), Meters(point.Z));

        public static Vector3 Center(Box3i box) => (Point(box.Min) + Point(box.Max)) * 0.5f;

        public static Vector3 Size(Box3i box) => Point(box.Max) - Point(box.Min);

        /// <summary>受け皿の板：上面が受け皿の高さ、少し浮かせて床と重ねない。</summary>
        public static (Vector3 Center, Vector3 Size) Plate(PlateDefinition plate)
        {
            var min = new Vector3(Meters(plate.MinX), Meters(plate.Surface), Meters(plate.MinZ));
            var max = new Vector3(Meters(plate.MaxX), Meters(plate.Surface), Meters(plate.MaxZ));
            var center = (min + max) * 0.5f;
            return (new Vector3(center.x, center.y + 0.006f - (PlateThickness / 2), center.z),
                new Vector3(max.x - min.x, PlateThickness, max.z - min.z));
        }

        /// <summary>Core の視点（yaw 0 = +Z、右回りが正、pitch は上が正）を Unity の回転へ。</summary>
        public static Quaternion View(int yaw, int pitch) =>
            Quaternion.Euler((float)-ViewAngle.ToDegreesExact(pitch), (float)ViewAngle.ToDegreesExact(yaw), 0);

        public static void Place(Transform target, Box3i box)
        {
            target.localPosition = Center(box);
            target.localRotation = Quaternion.identity;
            target.localScale = Size(box);
        }

        public static bool Matches(Transform target, Box3i box) =>
            Near(target.localPosition, Center(box)) && Near(target.localScale, Size(box)) &&
            target.localRotation == Quaternion.identity;

        public static bool Near(Vector3 a, Vector3 b) =>
            Mathf.Abs(a.x - b.x) <= Tolerance && Mathf.Abs(a.y - b.y) <= Tolerance && Mathf.Abs(a.z - b.z) <= Tolerance;
    }
}
