using System.Numerics;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class PortalRulesTests
    {
        private const float Tolerance = 0.0001f;
        private static readonly PortalFrame _wall = new(Vector3.Zero, Vector3.UnitZ, Vector3.UnitY);
        private static readonly Vector2 _aperture = new(0.95f, 1.15f);

        [Test]
        public void OpposedWallsPreserveDirectionAndRelativeContact()
        {
            PortalFrame exit = new(new Vector3(1, 5, 10), -Vector3.UnitZ, Vector3.UnitY);
            AssertVector(_wall.MapPointTo(exit, new(0.2f, 0.3f, 0)), new(1.2f, 5.3f, 10));
            AssertVector(_wall.MapDirectionTo(exit, new(1, 2, -8)), new(1, 2, -8));
        }

        [Test]
        public void FloorConvertsFallingToHorizontalVelocity()
        {
            PortalFrame floor = new(new Vector3(0, 2, 0), Vector3.UnitY, Vector3.UnitZ);
            PortalFrame exit = new(new Vector3(9, 4, 8), Vector3.UnitX, Vector3.UnitY);
            Vector3 velocity = new(0.4f, -16, 1.1f);
            var mapped = floor.MapDirectionTo(exit, velocity);
            AssertVector(mapped, new(16, 1.1f, -0.4f));
            Assert.That(mapped.Length(), Is.EqualTo(velocity.Length()).Within(Tolerance));
            AssertVector(exit.MapDirectionTo(floor, mapped), velocity);
            AssertVector(floor.MapPointTo(exit, new(0.4f, 2, 1.1f)), new(9, 5.1f, 7.6f));
        }

        [Test]
        public void PlacementChecksWholeOpeningAndRejectsOverlap()
        {
            Vector2 face = new(3, 3);
            Assert.That(PortalRules.CanPlace(new(2.05f, 0), _aperture, face, null), Is.True);
            Assert.That(PortalRules.CanPlace(new(2.06f, 0), _aperture, face, null), Is.False);
            Assert.That(PortalRules.CanPlace(Vector2.Zero, _aperture, face, new Vector2(1.89f, 0)), Is.False);
            Assert.That(PortalRules.CanPlace(Vector2.Zero, _aperture, face, new Vector2(1.9f, 0)), Is.True);
        }

        [Test]
        public void SweepFindsLeadingSupportAcrossAFullTick()
        {
            Vector3 extent = new(0.25f, 0.75f, 0.3f);
            Assert.That(PortalRules.TryCross(_wall, new(0.69f, 0.39f, 3), new(0, 0, -9), extent, _aperture, out var t), Is.True);
            Assert.That(t, Is.EqualTo(0.3f).Within(Tolerance));
            Assert.That(PortalRules.TryCross(_wall, new(0.71f, 0, 3), new(0, 0, -9), extent, _aperture, out _), Is.False);
            Assert.That(PortalRules.TryCross(_wall, new(0, 0, -3), new(0, 0, 9), extent, _aperture, out _), Is.False);
            Assert.That(PortalRules.TryCross(_wall, new(0, 0, 3), new(0, -3, 0), extent, _aperture, out _), Is.False);
        }

        [Test]
        public void LockHoldsUntilWholeBodyClearsExit()
        {
            Assert.That(PortalRules.HasCleared(_wall, new(0, 0, 0.31f), 0.3f, 0.008f), Is.False);
            Assert.That(PortalRules.HasCleared(_wall, new(0, 0, 0.32f), 0.3f, 0.008f), Is.True);
        }

        private static void AssertVector(Vector3 actual, Vector3 expected) =>
            Assert.That(Vector3.Distance(actual, expected), Is.LessThan(Tolerance));
    }
}
