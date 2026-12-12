using Game.Core;
using UnityEngine;
using Numerics = System.Numerics;

namespace Game.Unity
{
    public sealed class PortalSurface : MonoBehaviour
    {
        [SerializeField] private Vector3 center;
        [SerializeField] private Vector3 normal;
        [SerializeField] private Vector3 up;
        [SerializeField] private Vector2 bounds;
        [SerializeField] private bool alignToFloor;

        public Vector3 Center => transform.TransformPoint(center);
        public Vector3 Normal => transform.TransformDirection(normal);
        public Vector3 Up => transform.TransformDirection(up);
        public Vector2 Bounds => bounds;
        public bool AlignToFloor => alignToFloor;
        public Collider Backing => GetComponent<Collider>();

        public void Configure(Vector3 worldCenter, Vector3 worldNormal, Vector3 worldUp, Vector2 halfSize, bool floorAligned = false)
        {
            center = transform.InverseTransformPoint(worldCenter);
            normal = transform.InverseTransformDirection(worldNormal);
            up = transform.InverseTransformDirection(worldUp);
            bounds = halfSize;
            alignToFloor = floorAligned;
        }
    }

    internal readonly struct PlacedPortal
    {
        public PlacedPortal(PortalSurface surface, Vector3 center)
        {
            Surface = surface;
            Center = center;
            Rotation = Quaternion.LookRotation(surface.Normal, surface.Up);
            Frame = new(center.Numeric(), surface.Normal.Numeric(), surface.Up.Numeric());
        }

        public PortalSurface Surface { get; }
        public Vector3 Center { get; }
        public Quaternion Rotation { get; }
        public PortalFrame Frame { get; }
        public Vector3 Normal => Surface.Normal;
        public Vector3 Up => Surface.Up;

        public Vector3 MapPoint(PlacedPortal exit, Vector3 point) =>
            Frame.MapPointTo(exit.Frame, point.Numeric()).Unity();

        public Vector3 MapDirection(PlacedPortal exit, Vector3 direction) =>
            Frame.MapDirectionTo(exit.Frame, direction.Numeric()).Unity();

        public Quaternion MapRotation(PlacedPortal exit, Quaternion rotation) =>
            Quaternion.LookRotation(MapDirection(exit, rotation * Vector3.forward),
                MapDirection(exit, rotation * Vector3.up));
    }

    internal static class PortalVectors
    {
        public static Numerics.Vector3 Numeric(this Vector3 v) => new(v.x, v.y, v.z);
        public static Numerics.Vector2 Numeric(this Vector2 v) => new(v.x, v.y);
        public static Vector3 Unity(this Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    }
}
