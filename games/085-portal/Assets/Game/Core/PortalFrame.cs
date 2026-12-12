using System.Numerics;

namespace Game.Core
{
    public readonly struct PortalFrame
    {
        public PortalFrame(Vector3 center, Vector3 normal, Vector3 up)
        {
            Center = center;
            Normal = normal;
            Up = up;
            Right = Vector3.Cross(up, normal);
        }

        public Vector3 Center { get; }
        public Vector3 Normal { get; }
        public Vector3 Up { get; }
        public Vector3 Right { get; }

        public Vector3 Local(Vector3 point)
        {
            var offset = point - Center;
            return new(Vector3.Dot(offset, Right), Vector3.Dot(offset, Up), Vector3.Dot(offset, Normal));
        }

        public Vector3 MapDirectionTo(PortalFrame exit, Vector3 direction) =>
            -Vector3.Dot(direction, Right) * exit.Right +
            Vector3.Dot(direction, Up) * exit.Up -
            Vector3.Dot(direction, Normal) * exit.Normal;

        public Vector3 MapPointTo(PortalFrame exit, Vector3 point) =>
            exit.Center + MapDirectionTo(exit, point - Center);
    }
}
