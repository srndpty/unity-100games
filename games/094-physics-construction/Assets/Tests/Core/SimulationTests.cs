using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class SimulationTests
    {
        internal static Machine Design(int challenge)
        {
            var machine = new Machine();
            machine.Place(2, 0, Part.Wheel);
            machine.Place(6, 0, Part.Wheel);
            for (var x = 3; x <= 5; x++)
            {
                machine.Place(x, 0, Part.Wood);
            }

            for (var x = 2; x <= 6; x++)
            {
                machine.Place(x, 1, Part.Wood);
            }

            machine.Place(3, 2, Part.Wood);
            machine.Place(5, 2, Part.Wood);
            machine.Place(4, 2, Part.Core);
            if (challenge == 1)
            {
                machine.Place(2, 2, Part.Wood);
                machine.Place(6, 2, Part.Wood);
                machine.Place(4, 0, Part.Wheel);
            }

            if (challenge == 2)
            {
                machine.Place(3, 2, Part.Balloon);
                machine.Place(5, 2, Part.Balloon);
                machine.Place(3, 3, Part.Balloon);
                machine.Place(4, 3, Part.Balloon);
                machine.Place(5, 3, Part.Balloon);
                machine.Place(4, 4, Part.Propeller);
            }

            return machine;
        }

        [Test]
        public void UnconnectedPartsAreDetected()
        {
            var machine = new Machine();
            machine.Place(4, 2, Part.Core);
            machine.Place(4, 1, Part.Wood);
            machine.Place(10, 5, Part.Wheel);
            var unconnected = machine.Unconnected();
            Assert.That(unconnected.Count, Is.EqualTo(1));
            Assert.That(unconnected[0], Is.EqualTo((10, 5)));
        }

        [Test]
        public void RemovingConnectionLeavesNoStaleReference()
        {
            var machine = Design(0);
            Assert.That(machine.Unconnected(), Is.Empty);
            // コアの下の木材を消すと、コアだけが切り離される。
            machine.Erase(4, 1);
            machine.Erase(3, 2);
            machine.Erase(5, 2);
            var unconnected = machine.Unconnected();
            Assert.That(unconnected.Count, Is.GreaterThan(0));
            var simulation = new Simulation(new ContraptionConfig(), machine, 0);
            for (var i = 0; i < 120; i++)
            {
                simulation.Step(new DriveIntent(1, false));
            }

            Assert.That(simulation.Particles.Count, Is.EqualTo(machine.PartCount()));
        }

        [Test]
        public void RerunRestoresInitialPositions()
        {
            var machine = Design(0);
            var config = new ContraptionConfig();
            var first = new Simulation(config, machine, 0);
            var initialHash = first.Hash();
            for (var i = 0; i < 600; i++)
            {
                first.Step(new DriveIntent(1, false));
            }

            Assert.That(first.Hash(), Is.Not.EqualTo(initialHash));
            var second = new Simulation(config, machine, 0);
            Assert.That(second.Hash(), Is.EqualTo(initialHash), "再実行で初期位置が復元される");
        }

        [Test]
        public void SameMachineSameInputSameHash()
        {
            var config = new ContraptionConfig();
            var a = new Simulation(config, Design(1), 1);
            var b = new Simulation(config, Design(1), 1);
            for (var i = 0; i < 900; i++)
            {
                a.Step(new DriveIntent(1, false));
                b.Step(new DriveIntent(1, false));
            }

            Assert.That(a.Hash(), Is.EqualTo(b.Hash()));
        }

        [Test]
        public void DesignsReachGoalsWithinBudget()
        {
            var config = new ContraptionConfig();
            for (var challenge = 0; challenge < 3; challenge++)
            {
                var machine = Design(challenge);
                Assert.That(
                    machine.TotalCost(), Is.LessThanOrEqualTo(Challenges.Budget(challenge)),
                    $"課題 {challenge + 1} の予算");
                Assert.That(machine.Unconnected(), Is.Empty);
                var simulation = new Simulation(config, machine, challenge);
                var reached = false;
                for (var t = 0; t < config.TimeLimitTicks && !reached; t++)
                {
                    var thrust = challenge == 2 && simulation.CoreParticle()!.X > 20 * 4096;
                    simulation.Step(new DriveIntent(1, thrust));
                    reached = simulation.ReachedGoal;
                }

                Assert.That(reached, Is.True, $"課題 {challenge + 1} に到達する");
            }
        }

        [Test]
        public void CoreIsUniqueAndBytesRoundTrip()
        {
            var machine = new Machine();
            machine.Place(1, 1, Part.Core);
            machine.Place(5, 5, Part.Core);
            Assert.That(machine.CorePosition(), Is.EqualTo((5, 5)));
            var loaded = Machine.FromBytes(machine.ToBytes());
            Assert.That(loaded.CorePosition(), Is.EqualTo((5, 5)));
            Assert.Throws<ArgumentException>(() => Machine.FromBytes(new byte[10]));
            var bad = machine.ToBytes();
            bad[0] = 99;
            Assert.Throws<ArgumentException>(() => Machine.FromBytes(bad));
        }

        [Test]
        public void GroundShapes()
        {
            Assert.That(Challenges.GroundHeight(0, 30 * 4096), Is.EqualTo(0));
            Assert.That(Challenges.GroundHeight(1, 10 * 4096), Is.EqualTo(0));
            Assert.That(Challenges.GroundHeight(1, 40 * 4096), Is.EqualTo(6 * 4096));
            Assert.That(Challenges.GroundHeight(2, 29 * 4096), Is.EqualTo(-8 * 4096));
            Assert.That(Challenges.GroundHeight(2, 40 * 4096), Is.EqualTo(0));
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new Simulation(new ContraptionConfig { Gravity = 0 }, Design(0), 0));
        }
    }
}
