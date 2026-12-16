using System;
using Game.Core;
using NUnit.Framework;

namespace Game.Core.Tests
{
    /// <summary>地形との衝突・変位・状態ハッシュと、部品ごとの物理を分けて確かめる。</summary>
    public sealed class PhysicsTests
    {
        private const int Cell = 4096;
        private const int Radius = 1800;
        private static readonly string[] _pair = { "Cw" };
        private static readonly string[] _cart = { "wC", "OO" };
        private static readonly string[] _springBlock = { "CS", "ww" };
        private static readonly string[] _propellerCar = { "PPwCwPP", "wwwwwww", "OO   OO" };

        /// <summary>
        /// 溝の底を右の壁へ最大の速さで進む機械は、壁で止まり、地上へ持ち上げられない。
        /// </summary>
        [Test]
        public void DitchFloorMachineStopsAtTheWall()
        {
            var simulation = new Simulation(new ContraptionConfig(), SampleDesigns.Parse(_pair), 2);
            var core = simulation.Particles[0];
            var wood = simulation.Particles[1];
            Place(core, (29 * Cell) + (Cell / 2), (-8 * Cell) + Radius);
            Place(wood, (30 * Cell) + (Cell / 2), (-8 * Cell) + Radius);
            core.PrevX -= Simulation.MaxStep;
            wood.PrevX -= Simulation.MaxStep;
            for (var tick = 0; tick < 120; tick++)
            {
                simulation.Step(new DriveIntent(0, false));
                foreach (var particle in simulation.Particles)
                {
                    Assert.That(particle.X, Is.LessThan(31 * Cell), $"Tick {tick}：右の壁を越えない");
                    Assert.That(particle.Y, Is.LessThan(-6 * Cell), $"Tick {tick}：地上へ持ち上げない");
                }
            }
        }

        /// <summary>
        /// 中心が壁の角より下の質点は、対岸の地上の質点に拘束で引き上げられても、その Tick に壁を越えない。
        /// </summary>
        [Test]
        public void ParticleBelowTheCornerIsBlockedWhenPulled()
        {
            var simulation = new Simulation(new ContraptionConfig(), SampleDesigns.Parse(_pair), 2);
            var core = simulation.Particles[0];
            var wood = simulation.Particles[1];
            Place(wood, (30 * Cell) + (Cell * 9 / 10), -Cell * 6 / 10);
            Place(core, (31 * Cell) + (Cell * 6 / 10), Radius);
            simulation.Step(new DriveIntent(0, false));
            Assert.That(wood.X, Is.EqualTo((31 * Cell) - 1), "壁際で止まる");
            Assert.That(wood.Y, Is.LessThan(0), "縁へ持ち上げない");
        }

        /// <summary>壁の角より上を通る質点は、角に乗り上げて対岸へ出られる（持ち上げは半径以内）。</summary>
        [Test]
        public void ParticleAboveTheCornerClimbsOut()
        {
            var simulation = new Simulation(new ContraptionConfig(), SampleDesigns.Parse(_pair), 2);
            var core = simulation.Particles[0];
            var wood = simulation.Particles[1];
            Place(core, (30 * Cell) + (Cell * 9 / 10), Radius / 2);
            Place(wood, (31 * Cell) + (Cell * 9 / 10), Radius + 64);
            core.PrevX -= Simulation.MaxStep;
            wood.PrevX -= Simulation.MaxStep;
            simulation.Step(new DriveIntent(0, false));
            Assert.That(core.X, Is.GreaterThanOrEqualTo(31 * Cell), "角より上なら乗り上げる");
            Assert.That(core.Y, Is.InRange(Radius, Radius + Radius), "地面へは半径以内だけ持ち上げる");
        }

        /// <summary>
        /// ランダムな機械（全ての部品・前後の駆動・プロペラ）を溝の課題で走らせても、
        /// 溝の縁より下にいた質点は次の Tick に溝の外へ出ず、1 Tick の変位（ユークリッド距離）は 0.5m 以内に収まる。
        /// 0.2m の上限は積分の速度にだけ掛かり、拘束と衝突の補正を足した変位の実測は README に書く。
        /// </summary>
        [Test]
        public void RandomMachinesKeepWallsAndBoundedDisplacement()
        {
            var random = new XorShift(0x5EED094u);
            var config = new ContraptionConfig();
            var maxDisplacement = 0L;
            var deepSamples = 0;
            for (var n = 0; n < 80; n++)
            {
                var machine = RandomMachine(random);
                var simulation = new Simulation(config, machine, 2);
                var count = simulation.Particles.Count;
                var beforeX = new int[count];
                var beforeY = new int[count];
                for (var tick = 0; tick < 1200 && !simulation.ReachedGoal; tick++)
                {
                    for (var i = 0; i < count; i++)
                    {
                        beforeX[i] = simulation.Particles[i].X;
                        beforeY[i] = simulation.Particles[i].Y;
                    }

                    simulation.Step(new DriveIntent(random.Next(4) == 0 ? -1 : 1, random.Next(2) == 0));
                    for (var i = 0; i < count; i++)
                    {
                        var particle = simulation.Particles[i];
                        var dx = (long)(particle.X - beforeX[i]);
                        var dy = (long)(particle.Y - beforeY[i]);
                        maxDisplacement = Math.Max(maxDisplacement, (long)Math.Sqrt((dx * dx) + (dy * dy)));
                        var deep = beforeX[i] >= 27 * Cell && beforeX[i] < 31 * Cell && beforeY[i] < 0;
                        if (!deep)
                        {
                            continue;
                        }

                        deepSamples++;
                        Assert.That(
                            particle.X >= 27 * Cell && particle.X < 31 * Cell, Is.True,
                            $"機械 {n}・Tick {tick}・質点 {i}：縁より下から溝の外へ出ない");
                    }
                }
            }

            TestContext.Progress.WriteLine($"最大の変位 {maxDisplacement}・溝の中の標本 {deepSamples}");
            Assert.That(deepSamples, Is.GreaterThan(1000), "溝に落ちた質点を十分に調べた");
            Assert.That(maxDisplacement, Is.LessThanOrEqualTo(Cell / 2), "1 Tick の変位");
        }

        /// <summary>同じ位置でも、前の位置（速度）・接地・元のセル・拘束が違えば別のハッシュになる。</summary>
        [Test]
        public void HashCoversVelocityGroundingAndConstraints()
        {
            var config = new ContraptionConfig();
            var baseline = new Simulation(config, SampleDesigns.For(0), 0).Hash();

            var moving = new Simulation(config, SampleDesigns.For(0), 0);
            moving.Particles[0].PrevX -= 1;
            Assert.That(moving.Hash(), Is.Not.EqualTo(baseline), "前の位置（横）");

            var falling = new Simulation(config, SampleDesigns.For(0), 0);
            falling.Particles[0].PrevY += 1;
            Assert.That(falling.Hash(), Is.Not.EqualTo(baseline), "前の位置（縦）");

            var grounded = new Simulation(config, SampleDesigns.For(0), 0);
            grounded.Particles[0].Grounded = true;
            Assert.That(grounded.Hash(), Is.Not.EqualTo(baseline), "接地");
            Assert.That(new Simulation(config, SampleDesigns.For(0), 0).Hash(), Is.EqualTo(baseline));
        }

        /// <summary>同じ機械と入力なら、毎 Tick の完全な状態ハッシュが一致する。</summary>
        [Test]
        public void SameMachineSameInputSameHashEveryTick()
        {
            var config = new ContraptionConfig();
            for (var challenge = 0; challenge < Challenges.Count; challenge++)
            {
                var a = new Simulation(config, SampleDesigns.For(challenge), challenge);
                var b = new Simulation(config, SampleDesigns.For(challenge), challenge);
                for (var tick = 0; tick < 600; tick++)
                {
                    var intent = new DriveIntent(tick % 7 == 0 ? -1 : 1, tick % 5 == 0);
                    a.Step(intent);
                    b.Step(intent);
                    Assert.That(a.Hash(), Is.EqualTo(b.Hash()), $"課題 {challenge + 1}・Tick {tick}");
                }
            }
        }

        [Test]
        public void WheelDrivesOnlyOnTheGroundInTheChosenDirection()
        {
            var config = new ContraptionConfig();
            var still = Settled(config, _cart);
            var right = Settled(config, _cart);
            var left = Settled(config, _cart);
            for (var tick = 0; tick < 60; tick++)
            {
                still.Step(new DriveIntent(0, false));
                right.Step(new DriveIntent(1, false));
                left.Step(new DriveIntent(-1, false));
            }

            Assert.That(right.CoreParticle()!.X, Is.GreaterThan(still.CoreParticle()!.X + Cell), "→ で右へ");
            Assert.That(left.CoreParticle()!.X, Is.LessThan(still.CoreParticle()!.X - Cell), "← で左へ");

            var airborneStill = new Simulation(config, Row("CO"), 0);
            var airborneDrive = new Simulation(config, Row("CO"), 0);
            foreach (var simulation in new[] { airborneStill, airborneDrive })
            {
                foreach (var particle in simulation.Particles)
                {
                    Place(particle, particle.X, particle.Y + (6 * Cell));
                }
            }

            for (var tick = 0; tick < 20; tick++)
            {
                airborneStill.Step(new DriveIntent(0, false));
                airborneDrive.Step(new DriveIntent(1, false));
            }

            Assert.That(airborneDrive.Hash(), Is.EqualTo(airborneStill.Hash()), "宙に浮いた車輪はモーターで加速しない");
        }

        /// <summary>2×2 の斜めの拘束も、どちらかの端がバネなら柔らかい（縦横の拘束と同じ判定）。</summary>
        [Test]
        public void DiagonalWithSpringIsSoft()
        {
            var simulation = new Simulation(new ContraptionConfig(), SampleDesigns.Parse(_springBlock), 0);
            var diagonals = 0;
            foreach (var (a, b, _, spring) in simulation.Constraints)
            {
                var pa = simulation.Particles[a];
                var pb = simulation.Particles[b];
                if (pa.GridX == pb.GridX || pa.GridY == pb.GridY)
                {
                    continue;
                }

                diagonals++;
                Assert.That(spring, Is.EqualTo(pa.Part == Part.Spring || pb.Part == Part.Spring), $"{pa.Part}-{pb.Part}");
            }

            Assert.That(diagonals, Is.EqualTo(2));
        }

        [Test]
        public void SpringStretchesMoreThanWood()
        {
            Assert.That(StretchAfterPull("Cw"), Is.LessThan(Cell / 50), "木材はほぼ自然長に戻る");
            Assert.That(StretchAfterPull("CS"), Is.GreaterThan(Cell * 3 / 10), "バネは 1 Tick で伸びの 1/8 ほどしか戻らない");
        }

        [Test]
        public void BalloonFallsSlowerAndPropellerLiftsOnlyWithThrust()
        {
            var config = new ContraptionConfig();
            var wood = Falling(config, "Cw", false);
            var balloon = Falling(config, "CB", false);
            Assert.That(Height(balloon, Part.Balloon), Is.GreaterThan(Height(wood, Part.Wood)), "風船は浮力で落ちにくい");

            var idle = Falling(config, "CP", false);
            var thrust = Falling(config, "CP", true);
            var woodIdle = Falling(config, "Cw", false);
            Assert.That(Height(idle, Part.Propeller), Is.EqualTo(Height(woodIdle, Part.Wood)), "↑ なしでは推力がない");
            Assert.That(Height(thrust, Part.Propeller), Is.GreaterThan(Height(idle, Part.Propeller)), "↑ で推力");
        }

        [Test]
        public void WeightMovesLessUnderConstraintCorrection()
        {
            var simulation = new Simulation(new ContraptionConfig(), Row("WC"), 0);
            var weight = simulation.Particles[0];
            var core = simulation.Particles[1];
            Lift(simulation, 6 * Cell);
            Place(core, core.X + (Cell / 2), core.Y);
            var weightStart = weight.X;
            var coreStart = core.X;
            simulation.Step(new DriveIntent(0, false));
            var weightMoved = Math.Abs(weight.X - weightStart);
            var coreMoved = Math.Abs(core.X - coreStart);
            Assert.That(weightMoved, Is.GreaterThan(0));
            Assert.That(weightMoved, Is.LessThan(coreMoved), "質量 6 のおもりは質量 4 のコアより拘束の補正で動かない");
        }

        /// <summary>
        /// 第二の攻略例：短い車（車輪 2 組）でも、プロペラ 4 個で ↑ を押し続ければ溝を越える。
        /// ↑ を押さなければ越えられない（プロペラが効いている）。
        /// </summary>
        [Test]
        public void PropellerCarCrossesTheDitchOnlyWithThrust()
        {
            var config = new ContraptionConfig();
            var machine = SampleDesigns.Parse(_propellerCar);
            Assert.That(machine.TotalCost(), Is.LessThanOrEqualTo(Challenges.Budget(2)));
            foreach (var thrust in new[] { true, false })
            {
                var simulation = new Simulation(config, machine, 2);
                var highest = int.MinValue;
                while (simulation.Tick < config.TimeLimitTicks && !simulation.ReachedGoal)
                {
                    simulation.Step(new DriveIntent(1, thrust));
                    highest = Math.Max(highest, simulation.CoreParticle()!.Y);
                }

                Assert.That(simulation.ReachedGoal, Is.EqualTo(thrust), thrust ? "↑ を押し続けて越える" : "↑ なしでは越えない");
                Assert.That(highest, Is.LessThan(12 * Cell), "跳ね上がらない");
            }
        }

        [Test]
        public void MachineRejectsUndefinedParts()
        {
            var machine = new Machine();
            Assert.That(machine.Place(0, 0, (Part)99), Is.False);
            Assert.That(machine.Place(0, 0, (Part)(-1)), Is.False);
            Assert.That(machine.Place(0, 0, Part.Empty), Is.False);
            Assert.That(machine.PartCount(), Is.EqualTo(0));
            for (var part = 1; part <= Parts.KindCount; part++)
            {
                Assert.That(machine.Place(part, 0, (Part)part), Is.True);
            }

            Assert.That(Machine.FromBytes(machine.ToBytes()).ToBytes(), Is.EqualTo(machine.ToBytes()), "置ける部品は全て保存できる");
        }

        [Test]
        public void ChallengeCountIsFixedToTheBuiltChallenges()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ContraptionConfig { ChallengeCount = 2 }.Validate());
            Assert.Throws<ArgumentOutOfRangeException>(() => new ContraptionConfig { ChallengeCount = 4 }.Validate());
            Assert.DoesNotThrow(() => new ContraptionConfig().Validate());
            for (var challenge = 0; challenge < Challenges.Count; challenge++)
            {
                Assert.That(SampleDesigns.For(challenge).HasCore, Is.True, $"課題 {challenge + 1} の見本");
            }
        }

        private static Machine Row(string row) => SampleDesigns.Parse(new[] { row });

        private static void Place(Particle particle, int x, int y)
        {
            particle.X = x;
            particle.Y = y;
            particle.PrevX = x;
            particle.PrevY = y;
            particle.SafeX = x;
            particle.SafeY = y;
            particle.Grounded = false;
        }

        private static void Lift(Simulation simulation, int height)
        {
            foreach (var particle in simulation.Particles)
            {
                Place(particle, particle.X, particle.Y + height);
            }
        }

        private static Simulation Settled(ContraptionConfig config, string[] rows)
        {
            var simulation = new Simulation(config, SampleDesigns.Parse(rows), 0);
            for (var tick = 0; tick < 120; tick++)
            {
                simulation.Step(new DriveIntent(0, false));
            }

            return simulation;
        }

        /// <summary>2 つの質点を宙で 0.5m 引き離して 1 Tick 解いた後の、自然長からの伸び。</summary>
        private static int StretchAfterPull(string row)
        {
            var simulation = new Simulation(new ContraptionConfig(), Row(row), 0);
            Lift(simulation, 6 * Cell);
            var a = simulation.Particles[0];
            var b = simulation.Particles[1];
            Place(b, b.X + (Cell / 2), b.Y);
            simulation.Step(new DriveIntent(0, false));
            var dx = (long)(b.X - a.X);
            var dy = (long)(b.Y - a.Y);
            return (int)Math.Sqrt((dx * dx) + (dy * dy)) - Cell;
        }

        private static Simulation Falling(ContraptionConfig config, string row, bool thrust)
        {
            var simulation = new Simulation(config, Row(row), 0);
            Lift(simulation, 8 * Cell);
            for (var tick = 0; tick < 30; tick++)
            {
                simulation.Step(new DriveIntent(0, thrust));
            }

            return simulation;
        }

        private static int Height(Simulation simulation, Part part)
        {
            foreach (var particle in simulation.Particles)
            {
                if (particle.Part == part)
                {
                    return particle.Y;
                }
            }

            throw new InvalidOperationException(part.ToString());
        }

        /// <summary>コアから隣へ広げるランダムな機械（全ての部品を使う）。</summary>
        private static Machine RandomMachine(XorShift random)
        {
            var machine = new Machine();
            machine.Place(3 + random.Next(9), 1 + random.Next(4), Part.Core);
            var target = 4 + random.Next(22);
            for (var attempt = 0; attempt < 400 && machine.PartCount() < target; attempt++)
            {
                var x = random.Next(Machine.Width);
                var y = random.Next(7);
                if (machine.At(x, y) != Part.Empty)
                {
                    continue;
                }

                if (machine.At(x - 1, y) == Part.Empty && machine.At(x + 1, y) == Part.Empty &&
                    machine.At(x, y - 1) == Part.Empty && machine.At(x, y + 1) == Part.Empty)
                {
                    continue;
                }

                machine.Place(x, y, (Part)(2 + random.Next(Parts.KindCount - 1)));
            }

            return machine;
        }

        /// <summary>Mono と .NET で同じ系列になる乱数（System.Random は使わない）。</summary>
        private sealed class XorShift
        {
            private uint _state;

            public XorShift(uint seed) => _state = seed == 0 ? 1u : seed;

            public int Next(int bound)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return (int)(_state % (uint)bound);
            }
        }
    }
}
