using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    internal sealed class PortalMotion
    {
        internal const int SolidLayer = 8;
        internal const int CrateLayer = 9;
        internal const int PlayerLayer = 10;
        internal const int WorldAndPlayer = (1 << SolidLayer) | (1 << PlayerLayer);
        internal const int World = 1 << SolidLayer;
        internal const int WorldAndCrate = World | (1 << CrateLayer);
        internal const float Skin = 0.008f;
        internal const float BodyRadius = 0.29f;
        internal const float BodyHalfHeight = 0.78f;
        internal const float CrateHalf = 0.26f;
        private const float CapsuleStem = BodyHalfHeight - BodyRadius;

        internal sealed class Body
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public Quaternion Rotation = Quaternion.identity;
            public Vector3 Spin;
            public bool Upright;
            public Collider Shape;
            public int? LockedOpening;
            public PlacedPortal LockedExit;
            public bool Grounded;
            public int Crossings;
        }

        private RaycastHit[] hits = new RaycastHit[32];
        private readonly Collider[] overlaps = new Collider[32];
        private readonly PlacedPortal?[] portals;
        private readonly PortalSettings settings;

        public PortalMotion(PlacedPortal?[] portals, PortalSettings settings)
        {
            this.portals = portals;
            this.settings = settings;
        }

        public bool Ground(Body body, int mask) =>
            Cast(body, Vector3.down, 2 * Skin, mask, null, out var hit) && hit.normal.y > 0.65f;

        public void Move(Body body, Vector3 delta, int mask, Body carried = null, bool allowWarp = true)
        {
            body.Grounded = false;
            for (var i = 0; i < 5 && delta.sqrMagnitude > 1e-10f; i++)
            {
                var length = delta.magnitude;
                var direction = delta / length;
                var solid = Cast(body, direction, length + Skin, mask, null, out var hit);
                if (allowWarp && TryWarp(body, carried, delta, mask, solid, hit, out var remaining))
                {
                    delta = remaining;
                    continue;
                }

                if (!solid)
                {
                    body.Position += delta;
                    break;
                }

                var travel = Mathf.Clamp(hit.distance - Skin, 0, length);
                body.Position += direction * travel;
                delta = Vector3.ProjectOnPlane(delta - direction * travel, hit.normal);
                var inward = Vector3.Dot(body.Velocity, hit.normal);
                if (inward < 0)
                {
                    body.Velocity -= inward * hit.normal;
                }

                body.Grounded |= hit.normal.y > 0.65f;
            }

            ReleaseLock(body);
        }

        private bool TryWarp(Body body, Body carried, Vector3 delta, int mask, bool solid,
            RaycastHit hit, out Vector3 remaining)
        {
            remaining = default;
            if (!portals[0].HasValue || !portals[1].HasValue)
            {
                return false;
            }

            var length = delta.magnitude;
            var bestTime = float.PositiveInfinity;
            var selected = -1;
            var chosenTarget = Vector3.zero;
            var chosenRotation = Quaternion.identity;
            var chosenCarriedTarget = Vector3.zero;
            var chosenCarriedRotation = Quaternion.identity;
            // An exact tie keeps the lower opening index.
            for (var i = 0; i < portals.Length; i++)
            {
                var entrance = portals[i].Value;
                var exit = portals[1 - i].Value;
                if (body.LockedOpening == i || carried?.LockedOpening == i)
                {
                    continue;
                }

                var size = Extents(body, entrance);
                if (!PortalRules.TryCross(entrance.Frame, body.Position.Numeric(), delta.Numeric(),
                    size.Numeric(), settings.Aperture.Numeric(), out var time) || time >= bestTime)
                {
                    continue;
                }

                if (solid && hit.distance < time * length)
                {
                    if (hit.collider != entrance.Surface.Backing ||
                        (Cast(body, delta / length, time * length, mask, entrance.Surface.Backing, out var other) &&
                            other.distance < time * length))
                    {
                        continue;
                    }
                }

                var contact = body.Position + delta * time;
                var targetRotation = entrance.MapRotation(exit, body.Rotation);
                var entryAnchor = contact - entrance.Normal * size.z;
                var exitAnchor = entrance.MapPoint(exit, entryAnchor);
                var target = exitAnchor + exit.Normal * (Extent(body.Upright, targetRotation, exit.Normal) + Skin);
                if (!FitsExit(body.Upright, targetRotation, target, exit))
                {
                    continue;
                }

                var carriedTarget = Vector3.zero;
                var carriedRotation = Quaternion.identity;
                if (carried != null)
                {
                    var carriedContact = carried.Position + delta * time;
                    var local = entrance.Frame.Local(carriedContact.Numeric());
                    var carriedSize = Extents(carried, entrance);
                    if (!PortalRules.Fits(new(local.X, local.Y), new(carriedSize.x, carriedSize.y), settings.Aperture.Numeric()))
                    {
                        continue;
                    }

                    carriedRotation = entrance.MapRotation(exit, carried.Rotation);
                    carriedTarget = target + entrance.MapDirection(exit, carriedContact - contact);
                    var continuation = entrance.MapDirection(exit, delta * (1 - time));
                    // Leave the box in front of the player, even if the entry wall pushed it back.
                    var minimum = Extent(false, carriedRotation, exit.Normal) +
                        2 * Extent(body.Upright, targetRotation, exit.Normal) +
                        Mathf.Max(0, Vector3.Dot(continuation, exit.Normal)) + 2 * Skin;
                    var correction = minimum - Vector3.Dot(carriedTarget - exit.Center, exit.Normal);
                    if (correction > 0)
                    {
                        carriedTarget += exit.Normal * correction;
                    }

                    if (!FitsExit(false, carriedRotation, carriedTarget, exit) ||
                        !IsFree(false, carriedTarget, carriedRotation, World) ||
                        ShapesOverlap(body, target, carried, carriedTarget, carriedRotation) ||
                        ShapesOverlap(body, target + continuation, carried, carriedTarget, carriedRotation))
                    {
                        continue;
                    }
                }

                if (!IsFree(body.Upright, target, targetRotation, mask))
                {
                    continue;
                }

                bestTime = time;
                selected = i;
                chosenTarget = target;
                chosenRotation = targetRotation;
                chosenCarriedTarget = carriedTarget;
                chosenCarriedRotation = carriedRotation;
            }

            if (selected < 0)
            {
                return false;
            }

            var from = portals[selected].Value;
            var to = portals[1 - selected].Value;
            ApplyWarp(body, from, to, 1 - selected, chosenTarget, chosenRotation);
            if (carried != null)
            {
                ApplyWarp(carried, from, to, 1 - selected, chosenCarriedTarget, chosenCarriedRotation);
            }

            remaining = from.MapDirection(to, delta * (1 - bestTime));
            return true;
        }

        private static void ApplyWarp(Body body, PlacedPortal entrance, PlacedPortal exit, int exitIndex,
            Vector3 target, Quaternion rotation)
        {
            body.Position = target;
            body.Rotation = rotation;
            body.Velocity = entrance.MapDirection(exit, body.Velocity);
            body.Spin = entrance.MapDirection(exit, body.Spin);
            body.LockedOpening = exitIndex;
            body.LockedExit = exit;
            body.Grounded = false;
            body.Crossings++;
        }

        private static void ReleaseLock(Body body)
        {
            if (!body.LockedOpening.HasValue)
            {
                return;
            }

            var exit = body.LockedExit;
            if (PortalRules.HasCleared(exit.Frame, body.Position.Numeric(),
                Extent(body.Upright, body.Rotation, exit.Normal), Skin))
            {
                body.LockedOpening = null;
            }
        }

        private bool FitsExit(bool upright, Quaternion rotation, Vector3 center, PlacedPortal exit)
        {
            var local = exit.Frame.Local(center.Numeric());
            var radius = new Vector2(Extent(upright, rotation, exit.Rotation * Vector3.right),
                Extent(upright, rotation, exit.Up));
            return PortalRules.Fits(new(local.X, local.Y), radius.Numeric(), settings.Aperture.Numeric());
        }

        private static Vector3 Extents(Body body, PlacedPortal portal) => new(
            Extent(body.Upright, body.Rotation, portal.Rotation * Vector3.right),
            Extent(body.Upright, body.Rotation, portal.Up),
            Extent(body.Upright, body.Rotation, portal.Normal));

        private static float Extent(bool upright, Quaternion rotation, Vector3 axis)
        {
            if (upright)
            {
                return BodyRadius + Mathf.Abs(axis.y) * CapsuleStem;
            }

            var local = Quaternion.Inverse(rotation) * axis;
            return CrateHalf * (Mathf.Abs(local.x) + Mathf.Abs(local.y) + Mathf.Abs(local.z));
        }

        public static bool ShapesOverlap(Body capsule, Vector3 capsulePosition, Body box, Vector3 boxPosition,
            Quaternion boxRotation) =>
            Physics.ComputePenetration(capsule.Shape, capsulePosition, Quaternion.identity,
                box.Shape, boxPosition, boxRotation, out _, out _);

        public bool IsFree(bool upright, Vector3 center, Quaternion rotation, int mask)
        {
            if ((mask & (1 << PlayerLayer)) != 0 &&
                Physics.OverlapBoxNonAlloc(center, Vector3.one * CrateHalf, overlaps,
                    rotation, 1 << PlayerLayer, QueryTriggerInteraction.Ignore) != 0)
            {
                return false;
            }

            var count = upright
                ? Physics.OverlapCapsuleNonAlloc(center - Vector3.up * CapsuleStem, center + Vector3.up * CapsuleStem,
                    BodyRadius - Skin / 2, overlaps, mask, QueryTriggerInteraction.Ignore)
                : Physics.OverlapBoxNonAlloc(center, Vector3.one * (CrateHalf - Skin / 2), overlaps,
                    rotation, mask, QueryTriggerInteraction.Ignore);
            return count == 0;
        }

        private bool Cast(Body body, Vector3 direction, float length, int mask, Collider ignore, out RaycastHit nearest)
        {
            var center = body.Position;
            int count;
            while (true)
            {
                count = body.Upright
                    ? Physics.CapsuleCastNonAlloc(center - Vector3.up * CapsuleStem, center + Vector3.up * CapsuleStem,
                        BodyRadius, direction, hits, length, mask, QueryTriggerInteraction.Ignore)
                    : Physics.BoxCastNonAlloc(center, Vector3.one * CrateHalf, direction, hits, body.Rotation,
                        length, mask, QueryTriggerInteraction.Ignore);
                if (count < hits.Length)
                {
                    break;
                }

                System.Array.Resize(ref hits, hits.Length * 2);
            }

            nearest = default;
            var distance = float.PositiveInfinity;
            for (var i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (hit.collider == ignore || hit.distance >= distance || Vector3.Dot(hit.normal, direction) >= -0.0001f)
                {
                    continue;
                }

                distance = hit.distance;
                nearest = hit;
            }

            return distance < float.PositiveInfinity;
        }
    }
}
