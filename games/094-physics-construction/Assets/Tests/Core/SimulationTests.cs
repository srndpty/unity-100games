using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class SimulationTests
    {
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
            var machine = SampleDesigns.For(0);
            Assert.That(machine.Unconnected(), Is.Empty);
            // コアの周りを消すと、コア以外の部品がコアから切り離される。
            machine.Erase(4, 1);
            machine.Erase(3, 2);
            machine.Erase(5, 2);
            Assert.That(machine.Unconnected().Count, Is.EqualTo(machine.PartCount() - 1));
            var simulation = new Simulation(new ContraptionConfig(), machine, 0);
            Assert.That(simulation.Particles.Count, Is.EqualTo(machine.PartCount()));
            foreach (var (a, b, _, _) in simulation.Constraints)
            {
                Assert.That(a, Is.InRange(0, simulation.Particles.Count - 1));
                Assert.That(b, Is.InRange(0, simulation.Particles.Count - 1));
                var pa = simulation.Particles[a];
                var pb = simulation.Particles[b];
                Assert.That(machine.At(pa.GridX, pa.GridY), Is.EqualTo(pa.Part), "消した部品を指さない");
                Assert.That(machine.At(pb.GridX, pb.GridY), Is.EqualTo(pb.Part), "消した部品を指さない");
                Assert.That(
                    System.Math.Abs(pa.GridX - pb.GridX) <= 1 && System.Math.Abs(pa.GridY - pb.GridY) <= 1,
                    Is.True, "隣り合うマスだけをつなぐ");
                Assert.That(pa.Part == Part.Core || pb.Part == Part.Core, Is.False, "切り離したコアに拘束がない");
            }

            for (var i = 0; i < 120; i++)
            {
                simulation.Step(new DriveIntent(1, false));
            }

            Assert.That(simulation.Particles.Count, Is.EqualTo(machine.PartCount()));
        }

        [Test]
        public void RerunRestoresInitialPositions()
        {
            var machine = SampleDesigns.For(0);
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
        public void DesignsReachGoalsWithinBudget()
        {
            var config = new ContraptionConfig();
            for (var challenge = 0; challenge < 3; challenge++)
            {
                var machine = SampleDesigns.For(challenge);
                Assert.That(
                    machine.TotalCost(), Is.LessThanOrEqualTo(Challenges.Budget(challenge)),
                    $"課題 {challenge + 1} の予算");
                Assert.That(machine.Unconnected(), Is.Empty);
                var simulation = new Simulation(config, machine, challenge);
                var highest = int.MinValue;
                while (simulation.Tick < config.TimeLimitTicks && !simulation.ReachedGoal)
                {
                    simulation.Step(new DriveIntent(1, false));
                    foreach (var particle in simulation.Particles)
                    {
                        highest = System.Math.Max(highest, particle.Y);
                    }
                }

                Assert.That(simulation.ReachedGoal, Is.True, $"課題 {challenge + 1} に到達する");
                Assert.That(highest, Is.LessThan(12 * 4096), $"課題 {challenge + 1} で跳ね上がらない");
            }
        }

        /// <summary>
        /// 溝の課題は、ギミックのない普通の車（車輪 2 組・幅 5〜8・どのコアの位置でも）では越えられない。
        /// 溝に落ちた車は、右の壁を瞬間移動で登らずに溝に残る。
        /// </summary>
        [Test]
        public void DitchStopsShortCars()
        {
            var config = new ContraptionConfig();
            for (var width = 5; width <= 8; width++)
            {
                for (var core = 0; core < width; core++)
                {
                    var middle = new string('w', width).ToCharArray();
                    middle[core] = 'C';
                    var bottom = "OO" + new string(' ', width - 4) + "OO";
                    var machine = SampleDesigns.Parse(new[] { new string(middle), new string('w', width), bottom });
                    var simulation = new Simulation(config, machine, 2);
                    while (simulation.Tick < config.TimeLimitTicks && !simulation.ReachedGoal)
                    {
                        simulation.Step(new DriveIntent(1, false));
                    }

                    var name = $"幅 {width}・コア {core}";
                    Assert.That(simulation.ReachedGoal, Is.False, name);
                    Assert.That(simulation.CoreParticle()!.X, Is.LessThan(33 * 4096), $"{name} は対岸へ登らない");
                }
            }
        }

        [Test]
        public void SampleParserRejectsUnknownSymbols()
        {
            var unknown = new[] { "wXw" };
            Assert.Throws<ArgumentException>(() => SampleDesigns.Parse(unknown));
            Assert.Throws<ArgumentException>(() => SampleDesigns.Parse(new[] { new string('w', Machine.Width + 1) }));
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
            Assert.That(Challenges.GroundHeight(2, (27 * 4096) - 1), Is.EqualTo(0));
            Assert.That(Challenges.GroundHeight(2, 27 * 4096), Is.EqualTo(-8 * 4096));
            Assert.That(Challenges.GroundHeight(2, (31 * 4096) - 1), Is.EqualTo(-8 * 4096));
            Assert.That(Challenges.GroundHeight(2, 31 * 4096), Is.EqualTo(0));
            Assert.That(Challenges.Walls(0), Is.Empty);
            Assert.That(Challenges.Walls(1), Is.Empty, "坂は途切れない");
            Assert.That(Challenges.Walls(2), Is.EqualTo(new[] { 27 * 4096, 31 * 4096 }), "溝の左右の壁");
        }

        [Test]
        public void ConfigValidation()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new Simulation(new ContraptionConfig { Gravity = 0 }, SampleDesigns.For(0), 0));
        }
    }
}
