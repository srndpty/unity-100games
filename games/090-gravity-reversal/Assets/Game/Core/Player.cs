using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 Tick 分の入力。横・ジャンプ・重力の切り替えは、どれも重力から見たローカル（＝画面）の向き。
    /// ジャンプの押し始めは、前の Tick との差（押していなかった → 押している）か、この Tick の間に押下が起きた印
    /// <see cref="JumpPressed"/> で見分ける。
    /// </summary>
    public readonly struct PlayerInput : IEquatable<PlayerInput>
    {
        public PlayerInput(int horizontal, bool jump, bool jumpPressed = false, Turn turn = Turn.None)
        {
            if (horizontal < -1 || horizontal > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(horizontal), horizontal, "-1・0・1 のいずれかにしてください。");
            }

            if (turn < Turn.None || turn > Turn.Right)
            {
                throw new ArgumentOutOfRangeException(nameof(turn), turn, null);
            }

            Horizontal = horizontal;
            Jump = jump;
            JumpPressed = jumpPressed;
            Turn = turn;
        }

        public static PlayerInput None => default;

        /// <summary>ローカルの左 -1・なし 0・右 1。</summary>
        public int Horizontal { get; }

        /// <summary>この Tick にジャンプを押している（この Tick の間に押して離した場合も含む）。</summary>
        public bool Jump { get; }

        /// <summary>この Tick の間にジャンプの押下が起きた。</summary>
        public bool JumpPressed { get; }

        /// <summary>この Tick に押した重力の切り替え（画面の向き）。</summary>
        public Turn Turn { get; }

        public bool Equals(PlayerInput other) =>
            Horizontal == other.Horizontal && Jump == other.Jump && JumpPressed == other.JumpPressed && Turn == other.Turn;

        public override bool Equals(object? obj) => obj is PlayerInput other && Equals(other);

        public override int GetHashCode() => (Horizontal * 32) + ((int)Turn * 4) + (Jump ? 1 : 0) + (JumpPressed ? 2 : 0);

        public override string ToString() =>
            $"Input({Horizontal}{(Jump ? ", J" : string.Empty)}{(JumpPressed ? ", P" : string.Empty)}{(Turn != Turn.None ? ", T" + Turn : string.Empty)})";

        public static bool operator ==(PlayerInput left, PlayerInput right) => left.Equals(right);

        public static bool operator !=(PlayerInput left, PlayerInput right) => !left.Equals(right);
    }

    /// <summary>1 Tick の移動の経路（世界の箱）。ローカルの横に動いてから（Start → Corner）、ローカルの縦に動く（Corner → End）。</summary>
    public readonly struct Motion
    {
        public Motion(Box start, Box corner, Box end)
        {
            Start = start;
            Corner = corner;
            End = end;
        }

        public Box Start { get; }
        public Box Corner { get; }
        public Box End { get; }

        /// <summary>動かない経路。</summary>
        public static Motion Still(Box box) => new(box, box, box);

        public Box LateralSweep => Box.Span(Start, Corner);

        public Box VerticalSweep => Box.Span(Corner, End);
    }

    /// <summary>重力の切り替えの結果。</summary>
    public enum TurnOutcome
    {
        None,
        Turned,

        /// <summary>空中なので切り替えない。</summary>
        Airborne,

        /// <summary>灰色の床に立っているので切り替えない。</summary>
        Locked,

        /// <summary>回した体を押し出せる位置がないので切り替えない（壁へのめり込みを防ぐ）。</summary>
        Cramped,

        /// <summary>前の切り替えの回転の途中なので切り替えない。</summary>
        Turning,
    }

    /// <summary>
    /// 自機の制御。速度はローカル（右・上）の成分で持ち、重力の座標系 <see cref="GravityFrame"/> で世界に写して動かす。
    /// 重力を切り替えてから設定の TurnTicks の間は回転の途中で、自機は動かず入力も受けない（カメラが回り終えるまで、
    /// 画面の向きと操作の向きが食い違う Tick を作らない）。
    /// 1 Tick の順序は「接地の確認 → 重力の切り替え（成り立てばこの Tick はここで終わる）→ 押し始めの検出 → 接地猶予 →
    /// ジャンプ → 横の加減速 → 可変ジャンプ → 落下の加速 → ローカルの横に移動 → ローカルの縦に移動 → 接地の確認」。
    /// </summary>
    public sealed class Player
    {
        /// <summary>ローカルの幅（重力に垂直）。</summary>
        public const int Width = 10 * Units.Pixel;

        /// <summary>ローカルの高さ（重力に沿う）。</summary>
        public const int Height = 14 * Units.Pixel;

        private bool _jumpWasHeld;

        /// <summary>倒れて戻った自機は、移動を一度離すまで横に動かない（押したままのキーで同じトゲへ歩き戻らない）。</summary>
        private bool _moveBlocked;
        private bool _rising;
        private Countdown _coyote;
        private Countdown _buffer;

        public Player(Gravity gravity, Box box, int turnTicks, bool blockMove = false)
        {
            var (w, h) = GravityFrame.BodySize(gravity, Width, Height);
            if (box.Width != w || box.Height != h)
            {
                throw new ArgumentException($"重力が {gravity} の自機の大きさは {w}×{h} です。", nameof(box));
            }

            Gravity = gravity;
            PreviousGravity = gravity;
            Body = box;
            LastMotion = Motion.Still(box);
            Facing = 1;
            SinceTurn = turnTicks;

            // 押したままのキーで、始めた直後に跳ばない（一度離すまで受け付けない）。
            _jumpWasHeld = true;
            _moveBlocked = blockMove;
        }

        public Gravity Gravity { get; private set; }

        /// <summary>世界の箱。</summary>
        public Box Body { get; private set; }

        /// <summary>直前の Tick の移動の経路（トゲ・ゴールの掃引に使う）。</summary>
        public Motion LastMotion { get; private set; }

        /// <summary>ローカルの右向きの速さ。</summary>
        public int VelocityRight { get; private set; }

        /// <summary>ローカルの上向き（重力と反対）の速さ。</summary>
        public int VelocityUp { get; private set; }

        /// <summary>直前の Tick の終わりに接地していたか。</summary>
        public bool Grounded { get; private set; }

        /// <summary>ローカルの向き（右 1・左 -1）。</summary>
        public int Facing { get; private set; }

        /// <summary>最後に重力を切り替えてからの Tick 数（設定の TurnTicks で止まる。カメラの回転の進み）。TurnTicks 未満の間は回転の途中。</summary>
        public int SinceTurn { get; private set; }

        /// <summary>切り替える前の重力（カメラの回転の始め）。切り替えたことがなければ今の重力。</summary>
        public Gravity PreviousGravity { get; private set; }

        public Player Clone() => (Player)MemberwiseClone();

        /// <summary>以後の動きを決める状態を全て混ぜる。</summary>
        public void MixInto(ref StateHash hash)
        {
            hash.Mix((int)Gravity);
            hash.Mix((int)PreviousGravity);
            hash.Mix(Body.X);
            hash.Mix(Body.Y);
            hash.Mix(Body.Width);
            hash.Mix(VelocityRight);
            hash.Mix(VelocityUp);
            hash.Mix(Grounded);
            hash.Mix(Facing);
            hash.Mix(SinceTurn);
            hash.Mix(_jumpWasHeld);
            hash.Mix(_moveBlocked);
            hash.Mix(_rising);
            hash.Mix(_coyote.Remaining);
            hash.Mix(_buffer.Remaining);
        }

        /// <summary>重力の向きへ 1 単位先に固体があるか。</summary>
        public static bool IsGrounded(ISolidGrid grid, Box body, Gravity gravity)
        {
            var (x, y) = GravityFrame.Down(gravity);
            return SolidQuery.Overlaps(grid, body.Offset(x, y));
        }

        /// <summary>重力の向きへ 1 単位先に、指定の種類のマスがあるか（立っている面の種類）。</summary>
        public static bool StandsOn(Room room, Box body, Gravity gravity, TileKind kind)
        {
            var (x, y) = GravityFrame.Down(gravity);
            var probe = body.Offset(x, y);
            var c0 = Units.FloorDiv(probe.Left, Units.Tile);
            var c1 = Units.FloorDiv(probe.Right - 1, Units.Tile);
            var r0 = Units.FloorDiv(probe.Bottom, Units.Tile);
            var r1 = Units.FloorDiv(probe.Top - 1, Units.Tile);
            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    if (room.TileAt(c, r) == kind) { return true; }
                }
            }

            return false;
        }

        /// <summary>1 Tick 進める。跳んだか・切り替えの結果を返す。</summary>
        internal (bool Jumped, TurnOutcome Turn) Step(Room room, GravityConfig config, PlayerInput input)
        {
            if (room == null) { throw new ArgumentNullException(nameof(room)); }
            if (config == null) { throw new ArgumentNullException(nameof(config)); }

            // 移動を離すまで横の入力を使わない（離した Tick から解く）。
            var horizontal = input.Horizontal;
            if (_moveBlocked)
            {
                if (horizontal == 0) { _moveBlocked = false; }
                else { horizontal = 0; }
            }

            if (SinceTurn < config.TurnTicks)
            {
                // 回転の途中：動かず、入力も受けない。押したままのジャンプは、回り終えた後に押し直すまで跳ばない。
                SinceTurn++;
                _jumpWasHeld = input.Jump;
                LastMotion = Motion.Still(Body);
                return (false, input.Turn != Turn.None ? TurnOutcome.Turning : TurnOutcome.None);
            }

            Grounded = VelocityUp <= 0 && IsGrounded(room, Body, Gravity);
            var turn = TurnOutcome.None;
            if (input.Turn != Turn.None)
            {
                turn = TryTurn(room, config, GravityFrame.Apply(Gravity, input.Turn));
                if (turn == TurnOutcome.Turned)
                {
                    _jumpWasHeld = input.Jump;
                    return (false, turn);
                }
            }

            var jumpPressed = input.JumpPressed || (input.Jump && !_jumpWasHeld);
            _jumpWasHeld = input.Jump;
            if (jumpPressed)
            {
                _buffer.Arm(config.JumpBufferTicks + 1);
            }

            var canJump = Grounded || _coyote.IsActive;
            if (Grounded)
            {
                _coyote.Arm(config.CoyoteTicks);
            }
            else
            {
                _coyote.Tick();
            }

            var jumped = false;
            if (_buffer.IsActive && canJump)
            {
                VelocityUp = config.JumpSpeed;
                _rising = true;
                Grounded = false;
                _buffer.Clear();
                _coyote.Clear();
                jumped = true;
            }

            _buffer.Tick();
            Steer(config, horizontal);
            if (_rising && !input.Jump && VelocityUp > config.JumpCutSpeed)
            {
                VelocityUp = config.JumpCutSpeed;
            }

            VelocityUp = Math.Max(VelocityUp - config.Fall, -config.MaxFallSpeed);
            if (VelocityUp <= 0)
            {
                _rising = false;
            }

            var start = Body;
            var body = Body;
            var (lx, ly) = GravityFrame.ToWorld(Gravity, VelocityRight, 0);
            if (Move(room, ref body, lx, ly))
            {
                VelocityRight = 0;
            }

            var corner = body;
            var (vx, vy) = GravityFrame.ToWorld(Gravity, 0, VelocityUp);
            if (Move(room, ref body, vx, vy))
            {
                VelocityUp = 0;
                _rising = false;
            }

            Body = body;
            LastMotion = new Motion(start, corner, body);
            Grounded = VelocityUp <= 0 && IsGrounded(room, Body, Gravity);
            return (jumped, turn);
        }

        /// <summary>
        /// 重力を <paramref name="target"/> に切り替える。接地していて灰色の床に立っておらず、回した体を置ける位置があるときだけ。
        /// 成り立てば速度・接地猶予・先行入力を全て捨て、この Tick は動かない。
        /// </summary>
        private TurnOutcome TryTurn(Room room, GravityConfig config, Gravity target)
        {
            if (!Grounded) { return TurnOutcome.Airborne; }
            if (StandsOn(room, Body, Gravity, TileKind.Lock)) { return TurnOutcome.Locked; }
            var placed = Posture.Place(room, Body, target, config.PostureNudge);
            if (placed == null) { return TurnOutcome.Cramped; }

            PreviousGravity = Gravity;
            Gravity = target;
            Body = placed.Value;
            LastMotion = Motion.Still(Body);
            VelocityRight = 0;
            VelocityUp = 0;
            _rising = false;
            _coyote.Clear();
            _buffer.Clear();
            SinceTurn = 0;
            Grounded = IsGrounded(room, Body, Gravity);
            return TurnOutcome.Turned;
        }

        /// <summary>世界の 1 軸だけの移動（どちらかは 0）。壁で止まったら true。</summary>
        private static bool Move(ISolidGrid grid, ref Box body, int dx, int dy)
        {
            if (dx != 0) { return BodyMotion.MoveX(grid, ref body, dx); }
            if (dy != 0) { return BodyMotion.MoveY(grid, ref body, dy); }
            return false;
        }

        private void Steer(GravityConfig config, int direction)
        {
            if (direction != 0)
            {
                Facing = direction;
            }

            var max = config.MoveSpeed;
            var accel = Grounded ? config.GroundAccel : config.AirAccel;
            var decel = Grounded ? config.GroundDecel : config.AirDecel;
            if (direction == 0)
            {
                VelocityRight = Toward(VelocityRight, 0, decel);
            }
            else if (VelocityRight * direction > max)
            {
                VelocityRight = Toward(VelocityRight, direction * max, decel);
            }
            else
            {
                VelocityRight = Toward(VelocityRight, direction * max, accel);
            }
        }

        private static int Toward(int value, int target, int step)
        {
            return value < target ? Math.Min(value + step, target) : Math.Max(value - step, target);
        }
    }
}
