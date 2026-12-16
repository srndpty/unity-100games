using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    /// <summary>課題の地形と予算。</summary>
    public static class Challenges
    {
        /// <summary>課題の数（地形・予算・見本の数）。</summary>
        public const int Count = 3;

        private static readonly int[] _noWalls = Array.Empty<int>();
        private static readonly int[] _ditchWalls = { 27 * 4096, 31 * 4096 };
        public static string Name(int challenge) => challenge switch
        {
            0 => "平地を進め",
            1 => "坂を登れ",
            _ => "溝を越えろ",
        };

        public static int Budget(int challenge) => challenge switch
        {
            0 => 24,
            1 => 30,
            _ => 40,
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
                    // 27m から 31m の溝（幅 4m・深さ 8m）。x = 27m は溝の中、31m は溝の外。
                    return meters is >= 27 and < 31 ? -8 * 4096 : 0;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// 地面の高さが途切れる x（垂直な壁、昇順）。壁の左は x &lt; w、右は x &gt;= w。
        /// 坂は途切れないので壁はない。
        /// </summary>
        public static IReadOnlyList<int> Walls(int challenge) =>
            challenge == 2 ? _ditchWalls : _noWalls;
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
            SafeX = x;
            SafeY = y;
        }

        public Part Part { get; }

        public int GridX { get; }

        public int GridY { get; }

        public int X { get; internal set; }

        public int Y { get; internal set; }

        internal int PrevX { get; set; }

        internal int PrevY { get; set; }

        /// <summary>
        /// 衝突を解いた最後の位置（壁の内側にあることが保証される）。Verlet の速度に使う
        /// <see cref="PrevX"/> とは別に持ち、壁を越えたかをここから今の位置への線分で判定する。
        /// </summary>
        internal int SafeX { get; set; }

        internal int SafeY { get; set; }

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

        /// <summary>
        /// Verlet の速度（1 Tick の積分で進む量）の上限（0.2m/Tick = 12m/秒）。
        /// 拘束と衝突の補正はこの後に位置を直接動かすので、1 Tick の変位全体の上限ではない
        /// （変位の実測は README とテスト）。
        /// </summary>
        public const int MaxStep = Cell / 5;

        /// <summary>拘束を解く反復の回数。少ないと骨組みが柔らかく垂れる。</summary>
        private const int Iterations = 24;
        private readonly ContraptionConfig _config;
        private readonly IReadOnlyList<int> _walls;
        private readonly List<Particle> _particles = new();
        private readonly List<(int A, int B, int RestLength, bool Spring)> _constraints = new();
        private readonly Dictionary<(int, int), int> _index = new();

        public Simulation(ContraptionConfig config, Machine machine, int challenge)
        {
            config.Validate();
            _config = config.Copy();
            Challenge = challenge;
            _walls = Challenges.Walls(challenge);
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

                    // 斜めも縦横と同じく、どちらかの端がバネなら柔らかい拘束にする。
                    _constraints.Add((
                        _index[(x, y)], _index[(x + 1, y + 1)], diagonal,
                        machine.At(x, y) == Part.Spring || machine.At(x + 1, y + 1) == Part.Spring));
                    _constraints.Add((
                        _index[(x + 1, y)], _index[(x, y + 1)], diagonal,
                        machine.At(x + 1, y) == Part.Spring || machine.At(x, y + 1) == Part.Spring));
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

                // 位置の補正（地面からの押し出し）がつながった質点に入れる速度で跳ね上がらないよう、
                // 1 Tick の移動量を抑える。
                velocityX = Math.Clamp(velocityX, -MaxStep, MaxStep);
                var velocityY = Math.Clamp(particle.Y - particle.PrevY, -MaxStep, MaxStep);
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

            // バネは 1 Tick に 1 回だけ、伸びの 1/8 を戻す。反復のたびに戻すと、24 回で伸びの 4% しか
            // 残らず固い拘束と変わらない。1 回にすると柔らかさが反復回数に依らない。
            foreach (var (a, b, restLength, spring) in _constraints)
            {
                if (spring)
                {
                    Satisfy(_particles[a], _particles[b], restLength, true);
                }
            }

            for (var iteration = 0; iteration < Iterations; iteration++)
            {
                foreach (var (a, b, restLength, spring) in _constraints)
                {
                    if (!spring)
                    {
                        Satisfy(_particles[a], _particles[b], restLength, false);
                    }
                }

                foreach (var particle in _particles)
                {
                    CollideGround(particle);
                }
            }
        }

        /// <summary>
        /// 次の Tick 以降の動きを決める状態の全て：規則、課題、Tick、質点の部品・元のセル・位置・
        /// 前の位置（Verlet の速度）・接地、拘束の組・自然長・バネ。安全な位置は Tick の境目では
        /// 位置と等しいので含めない。
        /// </summary>
        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            hash.Mix(Challenge);
            hash.Mix(Tick);
            hash.Mix(_particles.Count);
            foreach (var particle in _particles)
            {
                hash.Mix((int)particle.Part);
                hash.Mix(particle.GridX);
                hash.Mix(particle.GridY);
                hash.Mix(particle.X);
                hash.Mix(particle.Y);
                hash.Mix(particle.PrevX);
                hash.Mix(particle.PrevY);
                hash.Mix(particle.Grounded ? 1 : 0);
            }

            hash.Mix(_constraints.Count);
            foreach (var (a, b, restLength, spring) in _constraints)
            {
                hash.Mix(a);
                hash.Mix(b);
                hash.Mix(restLength);
                hash.Mix(spring ? 1 : 0);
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

        /// <summary>
        /// 地形との衝突。地形は水平な地面（坂を含む高さの関数）と、高さが途切れる所の垂直な壁に分ける。
        /// まず安全な位置から今の位置への線分が壁を下から越えたかを見て、越えたら安全な位置の側の
        /// 壁際へ横に戻す（持ち上げない。溝の底から地上へ移すと、つながった質点に大きな速度が入る）。
        /// その後に、今いる側の地面より下なら地面へ持ち上げる。壁で戻した質点は溝の側にいるので、
        /// 地面への持ち上げで壁を越えることはない。
        /// </summary>
        private void CollideGround(Particle particle)
        {
            var count = _walls.Count;
            var rightward = particle.X > particle.SafeX;
            for (var i = 0; i < count; i++)
            {
                var wall = _walls[rightward ? i : count - 1 - i];
                if (BlockedByWall(particle, wall))
                {
                    // 進む向きに近い壁から見るので、戻した後はそれより先の壁を越えない。
                    particle.X = particle.SafeX < wall ? wall - 1 : wall;
                    particle.PrevX = particle.X;
                    break;
                }
            }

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

            particle.SafeX = particle.X;
            particle.SafeY = particle.Y;
        }

        /// <summary>
        /// 安全な位置から今の位置への線分が、低い側から高い側へ壁 x = wall を、高い側の地面
        /// （段の角）より下で横切ったか。高い側から低い側へ（溝へ落ちる向き）は妨げない。
        /// 中心が角より上なら、半径の円は角に乗り上げられるので妨げない（その後の地面への
        /// 持ち上げは半径以内で、壁の下からの瞬間移動にはならない）。
        /// </summary>
        private bool BlockedByWall(Particle particle, int wall)
        {
            var fromLeft = particle.SafeX < wall;
            if (fromLeft == (particle.X < wall))
            {
                return false;
            }

            var left = Challenges.GroundHeight(Challenge, wall - 1);
            var right = Challenges.GroundHeight(Challenge, wall);
            var target = fromLeft ? right : left;
            var source = fromLeft ? left : right;
            if (target <= source)
            {
                return false;
            }

            // 壁の線を横切る高さ（線分の上の補間。分母は 0 にならない：両端は壁の反対側）。
            var crossY = particle.SafeY + ((long)(particle.Y - particle.SafeY) *
                (wall - particle.SafeX) / (particle.X - particle.SafeX));
            return crossY < target;
        }
    }
}
