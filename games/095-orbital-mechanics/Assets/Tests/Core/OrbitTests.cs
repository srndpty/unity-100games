using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class OrbitTests
    {
        private static Spacecraft CircularOrbit(OrbitConfig config, double radius)
        {
            var speed = Math.Sqrt(config.Mu / radius);
            return Spacecraft.Restore(
                config, 0, (long)(radius * Spacecraft.Scale),
                (long)(speed * Spacecraft.Scale), 0, 0,
                (long)config.FuelDeltaV * Spacecraft.Scale, 1);
        }

        [Test]
        public void EnergyErrorStaysBounded()
        {
            var config = new OrbitConfig();
            var ship = CircularOrbit(config, 150);
            var initial = ship.SpecificEnergy();
            var maxDrift = 0.0;
            for (var i = 0; i < 60 * 300; i++)
            {
                ship.Step(new FlightIntent(0, 0, false));
                maxDrift = Math.Max(maxDrift, Math.Abs(ship.SpecificEnergy() - initial));
            }

            // 5 分（約 10 周）で相対誤差 0.1% 未満。
            Assert.That(maxDrift, Is.LessThan(Math.Abs(initial) * 0.001));
            Assert.That(ship.Altitude, Is.EqualTo(50).Within(1));
        }

        [Test]
        public void EccentricOrbitStaysWithinEnergyBudget()
        {
            var config = new OrbitConfig();
            var speed = Math.Sqrt(config.Mu * ((2.0 / 120) - (1.0 / 270)));
            var ship = Spacecraft.Restore(config, 0, 120L * Spacecraft.Scale,
                (long)(speed * Spacecraft.Scale), 0, 0, 0, 1);
            var initial = ship.SpecificEnergy();
            var maxDrift = 0.0;
            for (var i = 0; i < 60 * 300; i++)
            {
                ship.Step(default);
                maxDrift = Math.Max(maxDrift, Math.Abs(ship.SpecificEnergy() - initial));
            }

            Assert.That(ship.Stopped, Is.False);
            Assert.That(maxDrift, Is.LessThan(Math.Abs(initial) * 0.001));
        }

        [Test]
        public void GravityDoesNotReverseAcrossDirectionsAndScales()
        {
            uint seed = 95;
            double Sample()
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                return seed / (double)uint.MaxValue;
            }

            var config = new OrbitConfig { Mu = 10000000, PlanetRadius = 10 };
            for (var i = 0; i < 1024; i++)
            {
                var radius = 10.01 * Math.Pow(99000, Sample()) * Spacecraft.Scale;
                var angle = Sample() * Math.PI * 2;
                var x = (long)(radius * Math.Cos(angle));
                var y = (long)(radius * Math.Sin(angle));
                var ship = Spacecraft.Restore(config, x, y, 0, 0, 0, 0, 1);
                var gravity = ship.Gravity();
                Assert.That(((double)x * gravity.Ax) + ((double)y * gravity.Ay), Is.LessThan(0));
                ship.Step(default);
            }
        }

        [Test]
        public void NoThrustOrbitIsStable()
        {
            var config = new OrbitConfig();
            var ship = CircularOrbit(config, 180);
            for (var i = 0; i < 60 * 120; i++)
            {
                ship.Step(new FlightIntent(0, 0, false));
            }

            var elements = ship.Elements();
            Assert.That(elements.PeriapsisAlt, Is.EqualTo(80).Within(2));
            Assert.That(elements.ApoapsisAlt, Is.EqualTo(80).Within(2));
            Assert.That(elements.Eccentricity, Is.LessThan(0.01));
            Assert.That(ship.Crashed, Is.False);
        }

        [Test]
        public void FuelExhaustionStopsThrust()
        {
            var config = new OrbitConfig { FuelDeltaV = 10 };
            var ship = new Spacecraft(config);
            for (var i = 0; i < 60 * 30; i++)
            {
                ship.Step(new FlightIntent(0, 1000, true));
            }

            Assert.That(ship.Fuel, Is.EqualTo(0));
            Assert.That(ship.Thrusting, Is.False);
        }

        [Test]
        public void PredictionMatchesActual()
        {
            var config = new OrbitConfig();
            var ship = CircularOrbit(config, 160);
            var predicted = ship.Predict(60 * 60, 60);
            for (var i = 0; i < (60 * 59) + 1; i++)
            {
                ship.Step(new FlightIntent(0, 0, false));
            }

            var last = predicted[predicted.Count - 1];
            var dx = last.X - (ship.X / (double)Spacecraft.Scale);
            var dy = last.Y - (ship.Y / (double)Spacecraft.Scale);
            Assert.That(Math.Sqrt((dx * dx) + (dy * dy)), Is.LessThan(0.01));
        }

        [Test]
        public void SameInputSameHash()
        {
            var config = new OrbitConfig();
            var a = new Spacecraft(config);
            var b = new Spacecraft(config);
            for (var i = 0; i < 1800; i++)
            {
                var intent = new FlightIntent(i % 3 - 1, 800, i < 900);
                a.Step(intent);
                b.Step(intent);
            }

            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));
        }

        [Test]
        public void GrazingFlightStopsAtEntryEvenWhenBothEndpointsAreOutside()
        {
            const long unit = Spacecraft.Scale;
            var ship = Spacecraft.Restore(new OrbitConfig(), -unit / 5, (100 * unit) - 10,
                96 * unit, 0, 0, 0, 1);
            Assert.That(ship.Radius(), Is.GreaterThan(100));
            var prediction = ship.Predict(90 * 60, 15);
            Assert.That(prediction.Count, Is.EqualTo(1));
            Assert.That(ship.Crashed, Is.False);
            ship.Step(default);
            Assert.That(ship.Crashed, Is.True);
            Assert.That(ship.X, Is.LessThan(0), "惑星に進入する側で停止");
            Assert.That(ship.Radius(), Is.EqualTo(100).Within(1.0 / unit));
            Assert.That(prediction[0].X, Is.EqualTo(ship.X / (double)unit));
            Assert.That(prediction[0].Y, Is.EqualTo(ship.Y / (double)unit));
        }

        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(-1, true)]
        public void TangentAndAdjacentFixedPointPositions(long offset, bool crash)
        {
            const long unit = Spacecraft.Scale;
            var config = new OrbitConfig { PlanetRadius = 1000, Mu = 1000 };
            var ship = Spacecraft.Restore(config, unit / 5, (1000 * unit) + offset, -96 * unit, 0, 0, 0, 1);
            ship.Step(default);
            Assert.That(ship.Crashed, Is.EqualTo(crash));
        }

        [Test]
        public void FastPassThroughSmallPlanetStopsAtNearSurface()
        {
            const long unit = Spacecraft.Scale;
            var ship = Spacecraft.Restore(new OrbitConfig { PlanetRadius = 10 },
                0, 20 * unit, 0, -30000 * unit, 0, 0, 1);
            ship.Step(default);
            Assert.That(ship.Crashed, Is.True);
            Assert.That(ship.Y, Is.EqualTo(10 * unit));
        }

        [Test]
        public void CrashOnSurface()
        {
            var config = new OrbitConfig();
            var ship = new Spacecraft(config);
            for (var i = 0; i < 600 && !ship.Crashed; i++)
            {
                ship.Step(new FlightIntent(0, 0, false));
            }

            Assert.That(ship.Crashed, Is.True, "推力なしでは落ちる");
        }

        [Test]
        public void MissionConditions()
        {
            Assert.That(Missions.Satisfied(0, new OrbitalElements(30, 60, 0.1, 30)), Is.True);
            Assert.That(Missions.Satisfied(0, new OrbitalElements(10, 60, 0.1, 30)), Is.False);
            Assert.That(Missions.Satisfied(1, new OrbitalElements(30, 200, 0.3, 60)), Is.True);
            Assert.That(Missions.Satisfied(2, new OrbitalElements(100, 110, 0.02, 40)), Is.True);
            Assert.That(Missions.Satisfied(2, new OrbitalElements(100, 150, 0.2, 40)), Is.False);
        }

        [Test]
        public void EachTargetTracksItsOwnBoundary()
        {
            var low = Missions.Evaluate(0, new OrbitalElements(19.99, 90, 0.2, 30));
            Assert.That(low.Periapsis, Is.False);
            Assert.That(low.Apoapsis, Is.True);
            Assert.That(low.Eccentricity, Is.Null);
            var high = Missions.Evaluate(1, new OrbitalElements(20, 149.99, 0.2, 30));
            Assert.That(high.Periapsis, Is.True);
            Assert.That(high.Apoapsis, Is.False);
            Assert.That(Missions.Evaluate(1, new OrbitalElements(-100, double.PositiveInfinity, 2, 0)).Apoapsis, Is.False);
            var circular = Missions.Evaluate(2, new OrbitalElements(80, 170, 0.05, 30));
            Assert.That(circular.Eccentricity, Is.True);
            Assert.That(Missions.Evaluate(2, new OrbitalElements(80, 170, 0.05001, 30)).Eccentricity, Is.False);
        }

        [TestCase(2896)]
        [TestCase(2897)]
        [TestCase(3000)]
        [TestCase(4096)]
        [TestCase(6000)]
        public void GravityAlwaysPointsInward(int radius)
        {
            var config = new OrbitConfig();
            var distance = (long)radius * Spacecraft.Scale;
            var ship = Spacecraft.Restore(config, distance, 0, 0, 0, 0, 0, 1);
            var gravity = ship.Gravity();
            Assert.That(gravity.Ax, Is.LessThan(0));
            Assert.That(gravity.Ay, Is.Zero);
            Assert.That(gravity.Ax / (double)Spacecraft.Scale,
                Is.EqualTo(-config.Mu / (double)radius / radius).Within(1.0 / Spacecraft.Scale));
        }

        [Test]
        public void VerticalEscapePredictionSurvivesFormerOverflowRange()
        {
            var ship = new Spacecraft(new OrbitConfig());
            for (var i = 0; i < 600; i++)
            {
                ship.Step(new FlightIntent(0, 1000, true));
            }

            Assert.That(ship.Fuel, Is.Zero);
            var predicted = ship.Predict(5400, 1);
            Assert.That(predicted.Count, Is.EqualTo(5400));
            for (var i = 0; i < predicted.Count; i++)
            {
                var before = ship.Vy;
                ship.Step(default);
                Assert.That(ship.Vy, Is.LessThanOrEqualTo(before));
                Assert.That(predicted[i].Y, Is.EqualTo(ship.Y / (double)Spacecraft.Scale));
            }

            Assert.That(ship.Radius(), Is.GreaterThan(4096));
        }

        [TestCase(1000, 1000)]
        [TestCase(10000000, 10)]
        public void ExtremeSettingsRemainAttractive(int mu, int radius)
        {
            var config = new OrbitConfig { Mu = mu, PlanetRadius = radius, MaxThrustAccel = 200, FuelDeltaV = 10000 };
            var ship = Spacecraft.Restore(config, 0, (long)radius * Spacecraft.Scale, 0, 0, 0, 0, 1);
            Assert.That(ship.Gravity().Ay, Is.LessThan(0));
            ship.Step(default);
            Assert.That(ship.Vy, Is.LessThan(0));
            var edge = Spacecraft.Restore(config, (long)Spacecraft.MaxRadius * Spacecraft.Scale, 0,
                (long)Spacecraft.MaxSpeed * Spacecraft.Scale, 0, 0, 0, 1);
            Assert.That(edge.Predict(5400, 1).Count, Is.EqualTo(1));
            edge.Step(default);
            Assert.That(edge.LimitReached, Is.True);
            Assert.That(edge.Clone().Hash(), Is.EqualTo(edge.Hash()));
        }

        [TestCase(long.MinValue)]
        [TestCase(long.MaxValue)]
        public void RestoreRejectsInvalidState(long value)
        {
            var config = new OrbitConfig();
            const long y = 101L * Spacecraft.Scale;
            Assert.Throws<ArgumentOutOfRangeException>(() => Spacecraft.Restore(config, value, y, 0, 0, 0, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Spacecraft.Restore(config, 0, value, 0, 0, 0, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Spacecraft.Restore(config, 0, y, value, 0, 0, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Spacecraft.Restore(config, 0, y, 0, value, 0, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Spacecraft.Restore(config, 0, y, 0, 0, 0, 0, value));
            Assert.Throws<ArgumentOutOfRangeException>(() => Spacecraft.Restore(config, 0, y, 0, 0, 0, 0, 0));
        }

        [TestCase(2)]
        [TestCase(4)]
        [TestCase(10)]
        public void RejectsUnimplementedMissionCount(int count)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new OrbitConfig { MissionCount = count }.Validate());
        }

        [Test]
        public void ClonePreservesThrustAndCrash()
        {
            var ship = new Spacecraft(new OrbitConfig());
            ship.Step(new FlightIntent(0, 1000, true));
            Assert.That(ship.Clone().Thrusting, Is.True);
            for (var i = 0; i < 100; i++)
            {
                ship.Step(default);
            }

            Assert.That(ship.Clone().Crashed, Is.True);
            Assert.That(ship.Clone().Hash(), Is.EqualTo(ship.Hash()));
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new Spacecraft(new OrbitConfig { Mu = 0 }));
        }
    }
}
