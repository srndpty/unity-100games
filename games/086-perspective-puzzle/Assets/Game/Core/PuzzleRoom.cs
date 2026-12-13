using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    public enum RoomOutcome
    {
        Playing,
        Cleared,
        Failed,
    }

    public enum ActionKind
    {
        Grab,
        Release,
    }

    public enum ActionRefusal
    {
        None,
        NotPlaying,
        AlreadyHolding,
        NothingInReach,
        NotABox,
        StandingOnIt,
        TooClose,
        NotHolding,
        Blocked,
        OutOfRange,
    }

    /// <summary>1 Tick の入力。移動は -1・0・1、視点は角度の値そのもの。</summary>
    public readonly struct TickInput
    {
        public TickInput(int forward, int right, bool jumpPressed, int yaw, int pitch)
        {
            Forward = Math.Sign(forward);
            Right = Math.Sign(right);
            JumpPressed = jumpPressed;
            Yaw = yaw;
            Pitch = pitch;
        }

        public int Forward { get; }

        public int Right { get; }

        public bool JumpPressed { get; }

        public int Yaw { get; }

        public int Pitch { get; }
    }

    /// <summary>掴む・離す。受け付けた時点の視点を持つ。</summary>
    public readonly struct RoomCommand
    {
        public RoomCommand(ActionKind kind, int yaw, int pitch)
        {
            Kind = kind;
            Yaw = yaw;
            Pitch = pitch;
        }

        public ActionKind Kind { get; }

        public int Yaw { get; }

        public int Pitch { get; }
    }

    /// <summary>命令の結果。<see cref="Box"/> は対象の箱（無ければ -1）。</summary>
    public readonly struct ActionResult
    {
        public ActionResult(long tick, ActionKind kind, ActionRefusal refusal, int box)
        {
            Tick = tick;
            Kind = kind;
            Refusal = refusal;
            Box = box;
        }

        public long Tick { get; }

        public ActionKind Kind { get; }

        public ActionRefusal Refusal { get; }

        public int Box { get; }

        public bool Accepted => Refusal == ActionRefusal.None;
    }

    /// <summary>1 区画の進行。プレイヤーと箱の移動、掴む・離す、受け皿と扉、出口と落下を固定 Tick で進める。</summary>
    public sealed class PuzzleRoom
    {
        private const int DiagonalNumerator = 181;
        private const int DiagonalDenominator = 256;

        private readonly PerspectiveConfig _config;
        private readonly Box3i[] _boxes;
        private readonly int[] _boxSpeed;
        private readonly bool[] _lost;
        private readonly bool[] _doorOpen;
        private readonly List<ActionResult> _results = new();
        private readonly ReadOnlyCollection<ActionResult> _resultsView;
        private readonly List<Box3i> _obstacles = new();
        private readonly uint _fingerprint;

        public PuzzleRoom(RoomDefinition definition, PerspectiveConfig config)
        {
            _resultsView = _results.AsReadOnly();
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            config.ThrowIfInvalid();
            var errors = definition.Validate(config);
            if (errors.Count > 0)
            {
                throw new ArgumentException(string.Join(" / ", errors), nameof(definition));
            }

            _config = config.Clone();
            Feet = definition.Start;
            Yaw = ViewAngle.NormalizeYaw(definition.StartYaw);
            _boxes = new Box3i[definition.Boxes.Count];
            for (var i = 0; i < _boxes.Length; i++)
            {
                _boxes[i] = definition.Boxes[i].Box;
            }

            _boxSpeed = new int[_boxes.Length];
            _lost = new bool[_boxes.Length];
            _doorOpen = new bool[definition.Doors.Count];
            Held = -1;
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            definition.MixInto(ref hash);
            _fingerprint = hash.Value;
        }

        private PuzzleRoom(PuzzleRoom source)
        {
            _resultsView = _results.AsReadOnly();
            Definition = source.Definition;
            _config = source._config;
            _fingerprint = source._fingerprint;
            _boxes = (Box3i[])source._boxes.Clone();
            _boxSpeed = (int[])source._boxSpeed.Clone();
            _lost = (bool[])source._lost.Clone();
            _doorOpen = (bool[])source._doorOpen.Clone();
            _results.AddRange(source._results);
            Feet = source.Feet;
            FallSpeed = source.FallSpeed;
            Grounded = source.Grounded;
            Yaw = source.Yaw;
            Pitch = source.Pitch;
            Held = source.Held;
            Grip = source.Grip;
            HoldStatus = source.HoldStatus;
            Outcome = source.Outcome;
            Tick = source.Tick;
        }

        public RoomDefinition Definition { get; }

        /// <summary>規則の複製（書き換えても試合には効かない）。</summary>
        public PerspectiveConfig Config => _config.Clone();

        public Vec3i Feet { get; private set; }

        public int FallSpeed { get; private set; }

        public bool Grounded { get; private set; }

        public int Yaw { get; private set; }

        public int Pitch { get; private set; }

        public Vec3i Eye => new(Feet.X, Feet.Y + _config.EyeHeight, Feet.Z);

        public Box3i Body => RoomDefinition.BodyAt(Feet, _config);

        /// <summary>持っている箱の番号（持っていなければ -1）。</summary>
        public int Held { get; private set; }

        public Grip Grip { get; private set; }

        /// <summary>持っている箱を今の視点で置けるか（持っていなければ Ok）。</summary>
        public HoldStatus HoldStatus { get; private set; }

        public RoomOutcome Outcome { get; private set; }

        public long Tick { get; private set; }

        public int BoxCount => _boxes.Length;

        /// <summary>直前の Step で処理した命令の結果。</summary>
        public IReadOnlyList<ActionResult> Results => _resultsView;

        public Box3i BoxAt(int index) => _boxes[index];

        public bool IsLost(int index) => _lost[index];

        public bool IsDoorOpen(int index) => _doorOpen[index];

        public PuzzleRoom Clone() => new(this);

        /// <summary>立って足元にしている箱（無ければ -1）。</summary>
        public int StandingOn()
        {
            if (!Grounded)
            {
                return -1;
            }

            var body = Body;
            for (var i = 0; i < _boxes.Length; i++)
            {
                if (i != Held && !_lost[i] && _boxes[i].Max.Y == body.Min.Y && _boxes[i].OverlapsXZ(body))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>照準の視線の最初の当たり。箱なら番号、壁なら -2、何もなければ -1。</summary>
        public int Pick(int yaw, int pitch)
        {
            var direction = ViewAngle.Direction(yaw, pitch);
            var eye = Eye;
            var best = -1;
            long bestNum = 0;
            long bestDen = 1;
            CollectObstacles(-1, false, includeBoxes: false);
            foreach (var solid in _obstacles)
            {
                Consider(solid, -2);
            }

            for (var i = 0; i < _boxes.Length; i++)
            {
                if (i != Held && !_lost[i])
                {
                    Consider(_boxes[i], i);
                }
            }

            return best;

            void Consider(Box3i box, int id)
            {
                if (RayPick.Enter(eye, direction, box, _config.GrabReach, out var num, out var den)
                    && (best == -1 || (num * bestDen) < (bestNum * den)))
                {
                    best = id;
                    bestNum = num;
                    bestDen = den;
                }
            }
        }

        /// <summary>今の視点で、持っている箱を置く姿勢を求める（描画のプレビューにも使う）。</summary>
        public HoldPose SolveHold(int yaw, int pitch)
        {
            if (Held < 0)
            {
                throw new InvalidOperationException("箱を持っていません。");
            }

            CollectObstacles(Held, false, includeBoxes: true);
            return HoldSolver.Solve(Eye, ViewAngle.Direction(yaw, ViewAngle.ClampPitch(pitch)), Grip, Body, _obstacles, _config);
        }

        /// <summary>1 Tick 進める。終わった区画では命令を全て拒否し、何も変えない。</summary>
        public bool Step(TickInput input, IReadOnlyList<RoomCommand>? commands = null)
        {
            _results.Clear();
            if (Outcome != RoomOutcome.Playing)
            {
                if (commands != null)
                {
                    foreach (var command in commands)
                    {
                        _results.Add(new(Tick, command.Kind, ActionRefusal.NotPlaying, -1));
                    }
                }

                return false;
            }

            Yaw = ViewAngle.NormalizeYaw(input.Yaw);
            Pitch = ViewAngle.ClampPitch(input.Pitch);
            MovePlayer(input);
            if (commands != null)
            {
                foreach (var command in commands)
                {
                    _results.Add(command.Kind == ActionKind.Grab ? Grab(command) : Release(command));
                }
            }

            if (Held >= 0)
            {
                var pose = SolveHold(Yaw, Pitch);
                HoldStatus = pose.Status;
                if (pose.IsOk)
                {
                    _boxes[Held] = pose.Box;
                }
            }

            FallBoxes();
            UpdateDoors();
            if (Body.Overlaps(Definition.Exit))
            {
                Outcome = RoomOutcome.Cleared;
            }
            else if (Feet.Y < Definition.KillY)
            {
                Outcome = RoomOutcome.Failed;
            }

            Tick++;
            return true;
        }

        public uint ComputeHash()
        {
            var hash = new StateHash(_fingerprint);
            Feet.MixInto(ref hash);
            hash.Mix(FallSpeed);
            hash.Mix(Grounded);
            hash.Mix(Yaw);
            hash.Mix(Pitch);
            hash.Mix(Held);
            if (Held >= 0)
            {
                hash.Mix(Grip.Half);
                hash.Mix(Grip.Distance);
            }

            hash.Mix((int)HoldStatus);
            for (var i = 0; i < _boxes.Length; i++)
            {
                _boxes[i].MixInto(ref hash);
                hash.Mix(_boxSpeed[i]);
                hash.Mix(_lost[i]);
            }

            foreach (var open in _doorOpen)
            {
                hash.Mix(open);
            }

            hash.Mix((int)Outcome);
            hash.Mix(Tick);
            return hash.Value;
        }

        private ActionResult Grab(RoomCommand command)
        {
            if (Held >= 0)
            {
                return new(Tick, ActionKind.Grab, ActionRefusal.AlreadyHolding, Held);
            }

            var target = Pick(command.Yaw, command.Pitch);
            if (target == -1)
            {
                return new(Tick, ActionKind.Grab, ActionRefusal.NothingInReach, -1);
            }

            if (target == -2)
            {
                return new(Tick, ActionKind.Grab, ActionRefusal.NotABox, -1);
            }

            if (StandingOn() == target)
            {
                return new(Tick, ActionKind.Grab, ActionRefusal.StandingOnIt, target);
            }

            var direction = ViewAngle.Direction(command.Yaw, ViewAngle.ClampPitch(command.Pitch));
            var box = _boxes[target];
            var center = new Vec3i((box.Min.X + box.Max.X) / 2, (box.Min.Y + box.Max.Y) / 2, (box.Min.Z + box.Max.Z) / 2);

            // 中心を視線へ写した距離 s（e + D·s/One が中心に最も近い）。
            var distance = Vec3i.Dot(center - Eye, direction) * ViewAngle.One / direction.LengthSquared;
            if (distance < _config.NearDistance)
            {
                return new(Tick, ActionKind.Grab, ActionRefusal.TooClose, target);
            }

            // 掴んだ時点の視点で置ける姿勢が無いなら掴まない（持ったまま離せなくなるのを防ぐ）。
            Held = target;
            Grip = new((box.Max.X - box.Min.X) / 2, (int)distance);
            var pose = SolveHold(command.Yaw, command.Pitch);
            if (!pose.IsOk)
            {
                Held = -1;
                return new(Tick, ActionKind.Grab, pose.Status == HoldStatus.Blocked ? ActionRefusal.Blocked : ActionRefusal.OutOfRange, target);
            }

            HoldStatus = HoldStatus.Ok;
            _boxSpeed[target] = 0;
            return new(Tick, ActionKind.Grab, ActionRefusal.None, target);
        }

        private ActionResult Release(RoomCommand command)
        {
            if (Held < 0)
            {
                return new(Tick, ActionKind.Release, ActionRefusal.NotHolding, -1);
            }

            var pose = SolveHold(command.Yaw, command.Pitch);
            if (!pose.IsOk)
            {
                HoldStatus = pose.Status;
                return new(Tick, ActionKind.Release, pose.Status == HoldStatus.Blocked ? ActionRefusal.Blocked : ActionRefusal.OutOfRange, Held);
            }

            var released = Held;
            _boxes[released] = pose.Box;
            _boxSpeed[released] = 0;
            Held = -1;
            HoldStatus = HoldStatus.Ok;
            return new(Tick, ActionKind.Release, ActionRefusal.None, released);
        }

        private void MovePlayer(TickInput input)
        {
            var sin = (long)IntGeometry.Trig.Sin(Yaw);
            var cos = (long)IntGeometry.Trig.Cos(Yaw);

            // 前 = (sin, cos)、右 = (cos, −sin)。
            var x = (input.Forward * sin) + (input.Right * cos);
            var z = (input.Forward * cos) - (input.Right * sin);
            long scale = _config.WalkSpeed;
            if (input.Forward != 0 && input.Right != 0)
            {
                scale = Math.Max(1, scale * DiagonalNumerator / DiagonalDenominator);
            }

            var dx = (int)(x * scale / ViewAngle.One);
            var dz = (int)(z * scale / ViewAngle.One);
            CollectObstacles(Held, false, includeBoxes: true);
            Feet += new Vec3i(Clamp(Body, 0, dx), 0, 0);
            Feet += new Vec3i(0, 0, Clamp(Body, 2, dz));

            if (input.JumpPressed && Grounded)
            {
                FallSpeed = _config.JumpSpeed;
            }

            FallSpeed = Math.Max(FallSpeed - _config.Gravity, -_config.MaxFallSpeed);
            var dy = Clamp(Body, 1, FallSpeed);
            Grounded = FallSpeed < 0 && dy != FallSpeed;
            if (dy != FallSpeed)
            {
                FallSpeed = 0;
            }

            Feet += new Vec3i(0, dy, 0);
        }

        private void FallBoxes()
        {
            var lostBelow = Definition.KillY - (8 * Vec3i.Meter);
            for (var i = 0; i < _boxes.Length; i++)
            {
                if (i == Held || _lost[i])
                {
                    continue;
                }

                CollectObstacles(i, true, includeBoxes: true);
                var speed = Math.Max(_boxSpeed[i] - _config.Gravity, -_config.MaxFallSpeed);
                var dy = Clamp(_boxes[i], 1, speed);
                _boxSpeed[i] = dy == speed ? speed : 0;
                _boxes[i] = _boxes[i].Offset(new(0, dy, 0));
                if (_boxes[i].Max.Y < lostBelow)
                {
                    _lost[i] = true;
                }
            }
        }

        private void UpdateDoors()
        {
            var body = Body;
            for (var d = 0; d < _doorOpen.Length; d++)
            {
                var door = Definition.Doors[d];
                var plate = Definition.Plates[door.Plate];
                var pressed = false;
                var blocked = door.Box.Overlaps(body);
                for (var i = 0; i < _boxes.Length; i++)
                {
                    if (i == Held || _lost[i])
                    {
                        continue;
                    }

                    pressed |= plate.Supports(_boxes[i]);
                    blocked |= door.Box.Overlaps(_boxes[i]);
                }

                if (Held >= 0)
                {
                    blocked |= door.Box.Overlaps(_boxes[Held]);
                }

                // 閉じると何かに食い込むなら開いたままにする。
                _doorOpen[d] = pressed || (_doorOpen[d] && blocked);
            }
        }

        /// <summary>壁・閉じた扉・（必要なら）箱を集める。<paramref name="skip"/> の箱は除く。</summary>
        private void CollectObstacles(int skip, bool includeBody, bool includeBoxes)
        {
            _obstacles.Clear();
            _obstacles.AddRange(Definition.Solids);
            for (var d = 0; d < _doorOpen.Length; d++)
            {
                if (!_doorOpen[d])
                {
                    _obstacles.Add(Definition.Doors[d].Box);
                }
            }

            if (includeBoxes)
            {
                for (var i = 0; i < _boxes.Length; i++)
                {
                    if (i != skip && i != Held && !_lost[i])
                    {
                        _obstacles.Add(_boxes[i]);
                    }
                }
            }

            if (includeBody)
            {
                _obstacles.Add(Body);
            }
        }

        /// <summary>軸 <paramref name="axis"/> に <paramref name="delta"/> だけ動かすとき、障害物の手前で止めた移動量。</summary>
        private int Clamp(Box3i mover, int axis, int delta)
        {
            if (delta == 0)
            {
                return 0;
            }

            var a = (axis + 1) % 3;
            var b = (axis + 2) % 3;
            foreach (var obstacle in _obstacles)
            {
                if (!(mover.Min[a] < obstacle.Max[a] && obstacle.Min[a] < mover.Max[a]
                    && mover.Min[b] < obstacle.Max[b] && obstacle.Min[b] < mover.Max[b]))
                {
                    continue;
                }

                if (delta > 0 && obstacle.Min[axis] >= mover.Max[axis])
                {
                    delta = Math.Min(delta, obstacle.Min[axis] - mover.Max[axis]);
                }
                else if (delta < 0 && obstacle.Max[axis] <= mover.Min[axis])
                {
                    delta = Math.Max(delta, obstacle.Max[axis] - mover.Min[axis]);
                }
            }

            return delta;
        }
    }
}
