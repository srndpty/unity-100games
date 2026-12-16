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
                (long)config.FuelDeltaV * Spacecraft.Scale, 0);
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
        public void ConfigValidation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new Spacecraft(new OrbitConfig { Mu = 0 }));
        }
    }
}
