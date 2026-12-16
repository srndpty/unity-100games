using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>1 Tick の入力意図。</summary>
    public readonly struct MoveIntent
    {
        public MoveIntent(int forward, int strafe, int yawDelta, bool slow, bool ping)
        {
            Forward = forward;
            Strafe = strafe;
            YawDelta = yawDelta;
            Slow = slow;
            Ping = ping;
        }

        /// <summary>-1 / 0 / 1。</summary>
        public int Forward { get; }

        public int Strafe { get; }

        public int YawDelta { get; }

        public bool Slow { get; }

        public bool Ping { get; }
    }

    /// <summary>環境音源（目印）。</summary>
    public readonly struct Landmark
    {
        public Landmark(int x, int z, int kind)
        {
            X = x;
            Z = z;
            Kind = kind;
        }

        public int X { get; }

        public int Z { get; }

        /// <summary>0 = 水音、1 = 風音。</summary>
        public int Kind { get; }
    }

    /// <summary>
    /// 1 回の遊び。問ごとに迷路を持ち、移動・衝突・反響ピン・ゴールを進める。
    /// 位置は固定小数点（4096 = 1m）、向き yaw は 65536 で 1 回転（0 = +Z、右回り）。
    /// </summary>
    public sealed class EchoRun
    {
        private Landmark[] _landmarks;

        public EchoRun(EchoConfig config, int seed)
        {
            config.Validate();
            Config = config.Copy();
            Seed = seed;
            Stage = 0;
            Maze = Maze.Generate(seed, Stage);
            _landmarks = MakeLandmarks(Maze);
            ResetPlayer();
        }

        private EchoRun(EchoConfig config, int seed, int stage)
        {
            Config = config.Copy();
            Seed = seed;
            Stage = stage;
            Maze = Maze.Generate(seed, stage);
            _landmarks = MakeLandmarks(Maze);
            ResetPlayer();
        }

        public EchoConfig Config { get; }

        public int Seed { get; }

        public int Stage { get; private set; }

        public Maze Maze { get; private set; }

        public int PlayerX { get; private set; }

        public int PlayerZ { get; private set; }

        public int Yaw { get; private set; }

        public long Tick { get; private set; }

        public long StageTick { get; private set; }

        public int Collisions { get; private set; }

        public int TotalCollisions { get; private set; }

        /// <summary>前の Tick に移動が壁で止められたか。衝突は触れ始めた Tick だけ数える。</summary>
        public bool TouchingWall { get; private set; }

        public long TotalTicks { get; private set; }

        public bool Finished => Stage >= Config.StageCount;

        public bool JustClearedStage { get; private set; }

        /// <summary>この Tick に反響ピンを受け付けたか（クールダウン中の押下は false）。</summary>
        public bool JustPinged { get; private set; }

        public int PingCooldown { get; private set; }

        /// <summary>直近の反響ピンの壁までの距離（-1 = まだ）。</summary>
        public int LastPingDistance { get; private set; } = -1;

        public System.Collections.Generic.IReadOnlyList<Landmark> Landmarks => _landmarks;

        public int GoalX => Maze.CenterOf(Maze.GoalX);

        public int GoalZ => Maze.CenterOf(Maze.GoalZ);

        public SoundCue GoalCue() =>
            Acoustics.Cue(Config, Maze, PlayerX, PlayerZ, Yaw, GoalX, GoalZ);

        public SoundCue LandmarkCue(int index)
        {
            var mark = _landmarks[index];
            return Acoustics.Cue(Config, Maze, PlayerX, PlayerZ, Yaw, mark.X, mark.Z);
        }

        /// <summary>指定した向きの反響距離（操縦役と補助表示が使う）。</summary>
        public int Echo(int yaw) => Acoustics.EchoDistance(Maze, PlayerX, PlayerZ, yaw, Acoustics.PingRangeUnits);

        public void Step(MoveIntent intent)
        {
            JustClearedStage = false;
            JustPinged = false;
            if (Finished)
            {
                return;
            }

            Tick++;
            StageTick++;
            TotalTicks++;
            if (PingCooldown > 0)
            {
                PingCooldown--;
            }

            Yaw = Trig.Normalize(Yaw + intent.YawDelta);
            if (intent.Ping && PingCooldown == 0)
            {
                LastPingDistance = Echo(Yaw);
                PingCooldown = Config.PingCooldownTicks;
                JustPinged = true;
            }

            var speed = intent.Slow ? Config.SlowSpeed : Config.WalkSpeed;
            var forwardX = Trig.Sin(Yaw);
            var forwardZ = Trig.Cos(Yaw);
            var rightX = Trig.Cos(Yaw);
            var rightZ = -Trig.Sin(Yaw);
            // 向きの成分は Trig.One 倍のまま合成する（先に割ると軸に沿った向き以外で 0 に切り捨てられる）。
            var moveX = ((long)forwardX * intent.Forward) + ((long)rightX * intent.Strafe);
            var moveZ = ((long)forwardZ * intent.Forward) + ((long)rightZ * intent.Strafe);
            var length = (long)Math.Sqrt((double)((moveX * moveX) + (moveZ * moveZ)));
            var blocked = false;
            if (length > 0)
            {
                var stepX = (int)(moveX * speed / (60L * length));
                var stepZ = (int)(moveZ * speed / (60L * length));
                var beforeX = PlayerX;
                var beforeZ = PlayerZ;
                PlayerX = MoveAxis(PlayerX + stepX, PlayerZ, true);
                PlayerZ = MoveAxis(PlayerZ + stepZ, PlayerX, false);
                blocked = (stepX != 0 && PlayerX == beforeX) || (stepZ != 0 && PlayerZ == beforeZ);
            }

            // 壁沿いに歩き続けても、押し続けても、触れ始めの 1 回だけ数える。
            if (blocked && !TouchingWall)
            {
                Collisions++;
                TotalCollisions++;
            }

            TouchingWall = blocked;

            if (Maze.CellOf(PlayerX) == Maze.GoalX && Maze.CellOf(PlayerZ) == Maze.GoalZ)
            {
                JustClearedStage = true;
                Stage++;
                if (!Finished)
                {
                    Maze = Maze.Generate(Seed, Stage);
                    _landmarks = MakeLandmarks(Maze);
                    StageTick = 0;
                    Collisions = 0;
                    ResetPlayer();
                }
            }
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            Config.MixInto(ref hash);
            hash.Mix(Seed);
            hash.Mix(Stage);
            hash.Mix(PlayerX);
            hash.Mix(PlayerZ);
            hash.Mix(Yaw);
            hash.Mix(Tick);
            hash.Mix(TotalTicks);
            hash.Mix(TotalCollisions);
            hash.Mix(TouchingWall ? 1 : 0);
            hash.Mix(PingCooldown);
            return hash.Value;
        }

        public EchoRun Clone()
        {
            var clone = new EchoRun(Config, Seed, Math.Min(Stage, Config.StageCount - 1))
            {
                Stage = Stage,
                PlayerX = PlayerX,
                PlayerZ = PlayerZ,
                Yaw = Yaw,
                Tick = Tick,
                StageTick = StageTick,
                Collisions = Collisions,
                TotalCollisions = TotalCollisions,
                TouchingWall = TouchingWall,
                TotalTicks = TotalTicks,
                PingCooldown = PingCooldown,
                LastPingDistance = LastPingDistance,
            };
            if (Stage < Config.StageCount)
            {
                clone.Maze = Maze.Generate(Seed, Stage);
                clone._landmarks = MakeLandmarks(clone.Maze);
            }

            return clone;
        }

        /// <summary>保存からの復元。検証は App 側で行う。</summary>
        public static EchoRun Restore(
            EchoConfig config, int seed, int stage, int playerX, int playerZ, int yaw,
            long tick, long stageTick, int collisions, int totalCollisions, long totalTicks)
        {
            if (stage < 0 || stage > config.StageCount)
            {
                throw new ArgumentOutOfRangeException(nameof(stage));
            }

            var run = new EchoRun(config, seed, Math.Min(stage, config.StageCount - 1))
            {
                Stage = stage,
                PlayerX = playerX,
                PlayerZ = playerZ,
                Yaw = Trig.Normalize(yaw),
                Tick = tick,
                StageTick = stageTick,
                Collisions = collisions,
                TotalCollisions = totalCollisions,
                TotalTicks = totalTicks,
            };
            if (stage < config.StageCount)
            {
                run.Maze = Maze.Generate(seed, stage);
                run._landmarks = MakeLandmarks(run.Maze);
            }

            return run;
        }

        private void ResetPlayer()
        {
            PlayerX = Maze.CenterOf(Maze.StartX);
            PlayerZ = Maze.CenterOf(Maze.StartZ);
            Yaw = 0;
            TouchingWall = false;
            LastPingDistance = -1;
            PingCooldown = 0;
        }

        private int MoveAxis(int candidate, int other, bool isX)
        {
            var radius = Config.BodyRadius;
            var minCell = Maze.CellOf(candidate - radius);
            var maxCell = Maze.CellOf(candidate + radius);
            var otherMin = Maze.CellOf(other - radius);
            var otherMax = Maze.CellOf(other + radius);
            for (var a = minCell; a <= maxCell; a++)
            {
                for (var b = otherMin; b <= otherMax; b++)
                {
                    var wall = isX ? Maze.IsWall(a, b) : Maze.IsWall(b, a);
                    if (wall)
                    {
                        return isX ? PlayerX : PlayerZ;
                    }
                }
            }

            return candidate;
        }

        private static Landmark[] MakeLandmarks(Maze maze)
        {
            // 四隅寄りの床セルに水音と風音を置く（目印）。
            var spots = new[]
            {
                (1, maze.Size - 2, 0),
                (maze.Size - 2, 1, 1),
            };
            var marks = new Landmark[spots.Length];
            for (var i = 0; i < spots.Length; i++)
            {
                marks[i] = new Landmark(
                    Maze.CenterOf(spots[i].Item1), Maze.CenterOf(spots[i].Item2), spots[i].Item3);
            }

            return marks;
        }
    }
}
