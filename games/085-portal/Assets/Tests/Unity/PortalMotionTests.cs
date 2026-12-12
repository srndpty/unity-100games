using NUnit.Framework;
using UnityEngine;

namespace Game.Unity.Tests
{
    public sealed class PortalMotionTests
    {
        private static readonly Vector3 Origin = new(1000, 0, 0);

        [Test]
        public void ABoxKeepsSpeedAndSpinAndCannotBounceBackBeforeClearing()
        {
            var floor = Surface("Floor", Origin, Vector3.up, Vector3.forward);
            var wall = Surface("Wall", Origin + new Vector3(10, 2, 0), Vector3.right, Vector3.up);
            var settings = ScriptableObject.CreateInstance<PortalSettings>();
            try
            {
                var pair = new PlacedPortal?[] { new(floor, floor.Center), new(wall, wall.Center) };
                var motion = new PortalMotion(pair, settings);
                var body = new PortalMotion.Body
                {
                    Position = Origin + Vector3.up * (PortalMotion.CrateHalf + 0.1f),
                    Velocity = new Vector3(0, -12, 0),
                    Spin = new Vector3(2, 3, 4)
                };
                motion.Move(body, Vector3.down * 0.100001f, PortalMotion.World);
                Assert.That(body.Crossings, Is.EqualTo(1));
                Assert.That(Vector3.Distance(body.Velocity, new Vector3(12, 0, 0)), Is.LessThan(0.0001f));
                Assert.That(Vector3.Distance(body.Spin, new Vector3(-3, 4, -2)), Is.LessThan(0.0001f));
                Assert.That(body.LockedOpening, Is.EqualTo(1));

                motion.Move(body, Vector3.left * 0.04f, PortalMotion.World);
                Assert.That(body.Crossings, Is.EqualTo(1));
                motion.Move(body, Vector3.right * 0.12f, PortalMotion.World);
                Assert.That(body.LockedOpening, Is.Null);
                motion.Move(body, Vector3.left * 0.3f, PortalMotion.World);
                Assert.That(body.Crossings, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(floor.gameObject);
                Object.DestroyImmediate(wall.gameObject);
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void ClosedExitAndIncompletePairLeaveTheEntranceSolid()
        {
            var floor = Surface("Floor", Origin, Vector3.up, Vector3.forward);
            var wall = Surface("Wall", Origin + new Vector3(10, 2, 0), Vector3.right, Vector3.up);
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.transform.position = Origin + new Vector3(10.4f, 2, 0);
            block.layer = PortalMotion.SolidLayer;
            var settings = ScriptableObject.CreateInstance<PortalSettings>();
            try
            {
                Physics.SyncTransforms();
                var pair = new PlacedPortal?[] { new(floor, floor.Center), null };
                var motion = new PortalMotion(pair, settings);
                var body = new PortalMotion.Body { Position = Origin + Vector3.up, Velocity = Vector3.down * 20 };
                motion.Move(body, Vector3.down * 2, PortalMotion.World);
                Assert.That(body.Crossings, Is.Zero);
                Assert.That(body.Position.y, Is.GreaterThanOrEqualTo(PortalMotion.CrateHalf));
                pair[1] = new PlacedPortal(wall, wall.Center);
                motion.Move(body, Vector3.down, PortalMotion.World);
                Assert.That(body.Crossings, Is.Zero);
                Assert.That(body.Position.y, Is.GreaterThanOrEqualTo(PortalMotion.CrateHalf));
            }
            finally
            {
                Object.DestroyImmediate(floor.gameObject);
                Object.DestroyImmediate(wall.gameObject);
                Object.DestroyImmediate(block);
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void EarlierOpeningWinsWithEitherColor()
        {
            var side = Surface("Side", Origin, Vector3.right, Vector3.up);
            var front = Surface("Front", Origin, Vector3.forward, Vector3.up);
            side.Backing.enabled = front.Backing.enabled = false;
            var settings = ScriptableObject.CreateInstance<PortalSettings>();
            try
            {
                var sideOpening = new PlacedPortal(side, side.Center);
                var frontOpening = new PlacedPortal(front, front.Center + Vector3.right * 0.15f);
                var start = Origin + new Vector3(0.8f, 0, 0.803f);
                var delta = new Vector3(-0.55f, 0, -0.55f);
                var expected = sideOpening.MapDirection(frontOpening, delta);
                foreach (var reversed in new[] { false, true })
                {
                    var pair = reversed
                        ? new PlacedPortal?[] { frontOpening, sideOpening }
                        : new PlacedPortal?[] { sideOpening, frontOpening };
                    var body = new PortalMotion.Body { Position = start, Velocity = delta };
                    new PortalMotion(pair, settings).Move(body, delta, PortalMotion.World);
                    Assert.That(body.Crossings, Is.EqualTo(1));
                    Assert.That(Vector3.Distance(body.Velocity, expected), Is.LessThan(0.0001f));
                }
            }
            finally
            {
                Object.DestroyImmediate(side.gameObject);
                Object.DestroyImmediate(front.gameObject);
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void CapsuleBlocksBothTheBoxSweepAndItsExit()
        {
            var entry = Surface("Entry", Origin, Vector3.up, Vector3.forward);
            var exit = Surface("Exit", Origin + new Vector3(10, 2, 0), Vector3.right, Vector3.up);
            var obstacle = new GameObject("Player") { layer = PortalMotion.PlayerLayer };
            var capsule = obstacle.AddComponent<CapsuleCollider>();
            capsule.radius = PortalMotion.BodyRadius;
            capsule.height = 2 * PortalMotion.BodyHalfHeight;
            obstacle.transform.position = exit.Center + exit.Normal * 0.5f;
            var settings = ScriptableObject.CreateInstance<PortalSettings>();
            try
            {
                Physics.SyncTransforms();
                var motion = new PortalMotion(new PlacedPortal?[] { new(entry, entry.Center), new(exit, exit.Center) }, settings);
                var body = new PortalMotion.Body { Position = Origin + Vector3.up, Velocity = Vector3.down };
                motion.Move(body, Vector3.down * 2, PortalMotion.WorldAndPlayer);
                Assert.That(body.Crossings, Is.Zero);
                Assert.That(body.Position.y, Is.GreaterThan(PortalMotion.CrateHalf));

                body.Position = obstacle.transform.position + Vector3.forward * 2;
                motion.Move(body, Vector3.back * 4, PortalMotion.WorldAndPlayer);
                Assert.That(body.Position.z, Is.GreaterThan(0.54f));
            }
            finally
            {
                Object.DestroyImmediate(entry.gameObject);
                Object.DestroyImmediate(exit.gameObject);
                Object.DestroyImmediate(obstacle);
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void GroundContactBeforeWarpDoesNotFollowTheBody()
        {
            var floor = Surface("Floor", Origin, Vector3.up, Vector3.forward);
            var entry = Surface("Entry", Origin + Vector3.up * 0.28f, Vector3.forward, Vector3.up);
            var exit = Surface("Exit", Origin + new Vector3(10, 4, 0), Vector3.right, Vector3.up);
            var settings = ScriptableObject.CreateInstance<PortalSettings>();
            try
            {
                var motion = new PortalMotion(new PlacedPortal?[] { new(entry, entry.Center), new(exit, exit.Center) }, settings);
                var body = new PortalMotion.Body
                {
                    Position = Origin + new Vector3(0, 0.45f, 0.75f),
                    Velocity = new Vector3(0, -0.6f, -1)
                };
                motion.Move(body, body.Velocity, PortalMotion.World);
                Assert.That(body.Crossings, Is.EqualTo(1));
                Assert.That(body.Position.y, Is.GreaterThan(3));
                Assert.That(body.Grounded, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(floor.gameObject);
                Object.DestroyImmediate(entry.gameObject);
                Object.DestroyImmediate(exit.gameObject);
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void SaturatedSweepStillFindsTheFirstCollider()
        {
            var blockers = new GameObject[40];
            var settings = ScriptableObject.CreateInstance<PortalSettings>();
            try
            {
                for (var i = 0; i < blockers.Length; i++)
                {
                    var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    blockers[i] = block;
                    block.layer = PortalMotion.SolidLayer;
                    block.transform.position = Origin + Vector3.up * i;
                    block.transform.localScale = new Vector3(2, 0.2f, 2);
                }

                Physics.SyncTransforms();
                var body = new PortalMotion.Body { Position = Origin + Vector3.up * 45 };
                new PortalMotion(new PlacedPortal?[2], settings).Move(body, Vector3.down * 50, PortalMotion.World);
                Assert.That(body.Position.y, Is.EqualTo(39.368f).Within(0.002f));
            }
            finally
            {
                foreach (var blocker in blockers)
                {
                    Object.DestroyImmediate(blocker);
                }

                Object.DestroyImmediate(settings);
            }
        }

        private static PortalSurface Surface(string name, Vector3 center, Vector3 normal, Vector3 up)
        {
            var backing = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backing.name = name;
            backing.layer = PortalMotion.SolidLayer;
            backing.transform.SetPositionAndRotation(center - normal * 0.5f, Quaternion.LookRotation(normal, up));
            backing.transform.localScale = new Vector3(6, 6, 1);
            var surface = backing.AddComponent<PortalSurface>();
            surface.Configure(center, normal, up, new Vector2(3, 3));
            Physics.SyncTransforms();
            return surface;
        }
    }
}
