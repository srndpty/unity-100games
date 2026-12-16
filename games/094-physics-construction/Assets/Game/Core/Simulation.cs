using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>課題の地形と予算。</summary>
    public static class Challenges
    {
        public static string Name(int challenge) => challenge switch
        {
            0 => "平地を進め",
            1 => "坂を登れ",
            _ => "溝を越えろ",
        };

        public static int Budget(int challenge) => challenge switch
        {
            0 => 20,
            1 => 30,
            _ => 36,
        };

        /// <summary>ゴール旗の x（固定小数点）。</summary>
        public static int GoalX(int challenge) => (challenge == 0 ? 40 : 46) * 4096;

        /// <summary>地面の高さ（固定小数点）。x は固定小数点。</summary>
        public static int GroundHeight(int challenge, int x)
        {
            var meters = x / 4096;
            switch (challenge)
            {
                case 1:
                    // 20m から 35m へ 6m 登る坂。
                    if (meters < 20)
                    {
                        return 0;
                    }

                    if (meters >= 35)
                    {
                        return 6 * 4096;
                    }

                    return (x - (20 * 4096)) * 6 / 15;
                case 2:
                    // 25m から 33m の溝（深さ 8m）。
                    return meters is >= 25 and < 33 ? -8 * 4096 : 0;
                default:
                    return 0;
            }
        }
    }

    /// <summary>実行中の入力。</summary>
    public readonly struct DriveIntent
    {
        public DriveIntent(int drive, bool thrust)
        {
            Drive = drive;
            Thrust = thrust;
        }

        /// <summary>-1 / 0 / 1（車輪の回転方向）。</summary>
        public int Drive { get; }

        public bool Thrust { get; }
    }

    /// <summary>質点 1 つ（部品 1 個）。</summary>
    public sealed class Particle
    {
        internal Particle(Part part, int gridX, int gridY, int x, int y)
        {
            Part = part;
            GridX = gridX;
            GridY = gridY;
            X = x;
            Y = y;
            PrevX = x;
            PrevY = y;
        }

        public Part Part { get; }

        public int GridX { get; }

        public int GridY { get; }

        public int X { get; internal set; }

        public int Y { get; internal set; }

        internal int PrevX { get; set; }

        internal int PrevY { get; set; }

        public bool Grounded { get; internal set; }
    }

    /// <summary>
    /// 接続グラフから構築した拘束（Joint）で回す決定的シミュレーション。
    /// 質点＋距離拘束の Verlet 積分。編集側の機械はコピーで使うので、
    /// 編集に戻れば初期位置が必ず復元される。
    /// </summary>
    public sealed class Simulation
    {
        private const int Cell = 4096;
        private const int Radius = 1800;
        private readonly ContraptionConfig _config;
        private readonly List<Particle> _particles = new();
        private readonly List<(int A, int B, int RestLength, bool Spring)> _constraints = new();
        private readonly Dictionary<(int, int), int> _index = new();

        public Simulation(ContraptionConfig config, Machine machine, int challenge)
        {
            config.Validate();
            _config = config.Copy();
            Challenge = challenge;
            // 機械は左端 x=2m、グリッド下端が地面の少し上に来る位置に置く。
            for (var y = 0; y < Machine.Height; y++)
            {
                for (var x = 0; x < Machine.Width; x++)
                {
                    var part = machine.At(x, y);
                    if (part == Part.Empty)
                    {
                        continue;
                    }

                    _index[(x, y)] = _particles.Count;
                    _particles.Add(new Particle(
                        part, x, y, (2 + x) * Cell + (Cell / 2), (1 + y) * Cell + (Cell / 2)));
                }
            }

            foreach (var (a, b) in machine.Edges())
            {
                var spring = machine.At(a.X, a.Y) == Part.Spring ||
                    machine.At(b.X, b.Y) == Part.Spring;
                _constraints.Add((_index[a], _index[b], Cell, spring));
            }

            // 斜めの拘束で形を保つ（2x2 の四隅がそろった場所だけ）。
            var diagonal = (int)(Cell * 1.4142);
            for (var y = 0; y < Machine.Height - 1; y++)
            {
                for (var x = 0; x < Machine.Width - 1; x++)
                {
                    if (machine.At(x, y) == Part.Empty || machine.At(x + 1, y) == Part.Empty ||
                        machine.At(x, y + 1) == Part.Empty || machine.At(x + 1, y + 1) == Part.Empty)
                    {
                        continue;
                    }

                    _constraints.Add((_index[(x, y)], _index[(x + 1, y + 1)], diagonal, false));
                    _constraints.Add((_index[(x + 1, y)], _index[(x, y + 1)], diagonal, false));
                }
            }
        }

        public int Challenge { get; }

        public long Tick { get; private set; }

        public IReadOnlyList<Particle> Particles => _particles;

        public IReadOnlyList<(int A, int B, int RestLength, bool Spring)> Constraints => _constraints;

        public bool ReachedGoal
        {
            get
            {
                foreach (var particle in _particles)
                {
                    if (particle.Part == Part.Core && particle.X >= Challenges.GoalX(Challenge))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public Particle? CoreParticle()
        {
            foreach (var particle in _particles)
            {
                if (particle.Part == Part.Core)
                {
                    return particle;
                }
            }

            return null;
        }

        public void Step(DriveIntent intent)
        {
            Tick++;
            var gravityStep = _config.Gravity / 3600;
            foreach (var particle in _particles)
            {
                var velocityX = (particle.X - particle.PrevX) * 99 / 100;
                if (particle.Grounded)
                {
                    // 摩擦：横の速度を落とす（車輪は転がるので弱く）。
                    velocityX = particle.Part == Part.Wheel ? velocityX * 15 / 16 : velocityX * 3 / 8;
                }
                var velocityY = particle.Y - particle.PrevY;
                particle.PrevX = particle.X;
                particle.PrevY = particle.Y;
                var accelY = -gravityStep;
                if (particle.Part == Part.Balloon)
                {
                    accelY += _config.BalloonLift / 3600;
                }

                if (particle.Part == Part.Propeller && intent.Thrust)
                {
                    accelY += _config.PropellerThrust / 3600;
                }

                particle.X += velocityX;
                particle.Y += velocityY + accelY;
                if (particle.Part == Part.Wheel && intent.Drive != 0 && particle.Grounded)
                {
                    particle.PrevX -= intent.Drive * (_config.MotorAccel / 3600);
                }
            }

            for (var iteration = 0; iteration < 8; iteration++)
            {
                foreach (var (a, b, restLength, spring) in _constraints)
                {
                    Satisfy(_particles[a], _particles[b], restLength, spring);
                }

                foreach (var particle in _particles)
                {
                    CollideGround(particle);
                }
            }
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            hash.Mix(Challenge);
            hash.Mix(Tick);
            foreach (var particle in _particles)
            {
                hash.Mix((int)particle.Part);
                hash.Mix(particle.X);
                hash.Mix(particle.Y);
            }

            return hash.Value;
        }

        private static void Satisfy(Particle a, Particle b, int rest, bool spring)
        {
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var distance = (int)Math.Sqrt(((long)dx * dx) + ((long)dy * dy));
            if (distance == 0)
            {
                return;
            }

            var difference = distance - rest;
            if (spring)
            {
                // バネは弱く戻す（伸びの 1/8 だけ）。
                difference /= 8;
            }

            var massA = Parts.Mass(a.Part);
            var massB = Parts.Mass(b.Part);
            var total = massA + massB;
            var moveA = (int)((long)dx * difference * massB / ((long)distance * total));
            var moveAy = (int)((long)dy * difference * massB / ((long)distance * total));
            var moveB = (int)((long)dx * difference * massA / ((long)distance * total));
            var moveBy = (int)((long)dy * difference * massA / ((long)distance * total));
            a.X += moveA;
            a.Y += moveAy;
            b.X -= moveB;
            b.Y -= moveBy;
        }

        private void CollideGround(Particle particle)
        {
            var ground = Challenges.GroundHeight(Challenge, particle.X) + Radius;
            if (particle.Y < ground)
            {
                particle.Y = ground;
                particle.PrevY = ground;
                particle.Grounded = true;
            }
            else
            {
                particle.Grounded = particle.Y <= ground + 64;
            }
        }
    }
}
