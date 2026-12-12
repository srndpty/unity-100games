using System;
using System.Numerics;

namespace Game.Core
{
    public static class PortalRules
    {
        public static bool Fits(Vector2 center, Vector2 radius, Vector2 bounds) =>
            MathF.Abs(center.X) + radius.X <= bounds.X &&
            MathF.Abs(center.Y) + radius.Y <= bounds.Y;

        public static bool CanPlace(Vector2 center, Vector2 aperture, Vector2 face, Vector2? other)
        {
            return Fits(center, aperture, face) &&
                (!other.HasValue || MathF.Abs(center.X - other.Value.X) >= 2 * aperture.X ||
                    MathF.Abs(center.Y - other.Value.Y) >= 2 * aperture.Y);
        }

        // Sweep the leading support point so the backing collider can remain solid.
        public static bool TryCross(PortalFrame entrance, Vector3 center, Vector3 delta,
            Vector3 extent, Vector2 aperture, out float fraction)
        {
            var local = entrance.Local(center);
            var approach = -Vector3.Dot(delta, entrance.Normal);
            var gap = local.Z - extent.Z;
            if (approach <= 0 || gap < -0.002f || gap > approach)
            {
                fraction = 0;
                return false;
            }

            fraction = MathF.Max(0, gap / approach);
            var contact = entrance.Local(center + delta * fraction);
            return Fits(new(contact.X, contact.Y), new(extent.X, extent.Y), aperture);
        }

        public static bool HasCleared(PortalFrame exit, Vector3 center, float radius, float skin) =>
            exit.Local(center).Z > radius + 2 * skin;
    }
}
