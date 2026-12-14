using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 Tick 分の入力。ジャンプの押し始めは、前の Tick との差（押していなかった → 押している）か、
    /// この Tick の間に押下が起きた印 <see cref="JumpPressed"/> で見分ける（押したまま着地し、同じ Tick の中で離して押し直しても消えない）。
    /// </summary>
    public readonly struct PlayerInput : IEquatable<PlayerInput>
    {
        public PlayerInput(int horizontal, bool jump, bool jumpPressed = false)
        {
            if (horizontal < -1 || horizontal > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(horizontal), horizontal, "-1・0・1 のいずれかにしてください。");
            }

            Horizontal = horizontal;
            Jump = jump;
            JumpPressed = jumpPressed;
        }

        public static PlayerInput None => default;

        /// <summary>左 -1・なし 0・右 1。</summary>
        public int Horizontal { get; }

        /// <summary>この Tick にジャンプを押している（この Tick の間に押して離した場合も含む）。</summary>
        public bool Jump { get; }

        /// <summary>この Tick の間にジャンプの押下が起きた（押したままのキーを離して押し直した場合も含む）。</summary>
        public bool JumpPressed { get; }

        public bool Equals(PlayerInput other) => Horizontal == other.Horizontal && Jump == other.Jump && JumpPressed == other.JumpPressed;

        public override bool Equals(object? obj) => obj is PlayerInput other && Equals(other);

        public override int GetHashCode() => (Horizontal * 4) + (Jump ? 1 : 0) + (JumpPressed ? 2 : 0);

        public override string ToString() => $"Input({Horizontal}{(Jump ? ", J" : string.Empty)}{(JumpPressed ? ", P" : string.Empty)})";

        public static bool operator ==(PlayerInput left, PlayerInput right) => left.Equals(right);

        public static bool operator !=(PlayerInput left, PlayerInput right) => !left.Equals(right);
    }

    /// <summary>上からだけ乗れる足場の、この Tick の動く前と動いた後の箱。</summary>
    public readonly struct Ledge
    {
        public Ledge(Box before, Box after)
        {
            Before = before;
            After = after;
        }

        public Box Before { get; }
        public Box After { get; }

        /// <summary>箱が足場の上にちょうど乗っているか（横に重なり、足元が足場の上面）。</summary>
        public static bool Supports(Box ledge, Box body) =>
            body.Bottom == ledge.Top && body.Left < ledge.Right && ledge.Left < body.Right;
    }

    /// <summary>
    /// 1 Tick の移動の経路。地形の解決と同じく、横に動いてから（<see cref="Start"/> → <see cref="Corner"/>）
    /// 縦に動く（<see cref="Corner"/> → <see cref="End"/>）。
    /// </summary>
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

        public Box HorizontalSweep => Box.Span(Start, Corner);

        public Box VerticalSweep => Box.Span(Corner, End);
    }

    /// <summary>
    /// 自機の制御（022 の型からダッシュと壁蹴りを除き、上からだけ乗れる足場を足した）。1 Tick の順序は
    /// 「接地の確認 → 押し始めの検出（バッファへ）→ 接地猶予 → ジャンプ → 横の加減速 → 可変ジャンプ → 重力 →
    /// 横移動 → 縦移動（足場に上から着地）→ 接地の確認」。
    /// </summary>
    public sealed class Player
    {
        public const int Width = 10 * Units.Pixel;
        public const int Height = 14 * Units.Pixel;

        private bool _jumpWasHeld;
        private bool _rising;
        private Countdown _coyote;
        private Countdown _buffer;

        public Player(Box box)
        {
            if (box.Width != Width || box.Height != Height)
            {
                throw new ArgumentException($"自機の大きさは {Width}×{Height} です。", nameof(box));
            }

            Body = box;
            LastMotion = new Motion(box, box, box);
            Facing = 1;

            // 押したままのキーで、始めた直後に跳ばない（一度離すまで受け付けない）。
            _jumpWasHeld = true;
        }

        public Box Body { get; private set; }

        /// <summary>直前の Tick の移動の経路（トゲ・敵・スイッチの掃引に使う）。</summary>
        public Motion LastMotion { get; private set; }

        public int VelocityX { get; private set; }

        public int VelocityY { get; private set; }

        /// <summary>直前の Tick の終わりに接地していたか（地形か足場）。</summary>
        public bool Grounded { get; private set; }

        /// <summary>向き（右 1・左 -1）。</summary>
        public int Facing { get; private set; }

        public Player Clone() => (Player)MemberwiseClone();

        /// <summary>以後の動きを決める状態を全て混ぜる（位置・速度・向き・猶予・バッファ・直前のキーの押下）。</summary>
        public void MixInto(ref StateHash hash)
        {
            hash.Mix(Body.X);
            hash.Mix(Body.Y);
            hash.Mix(VelocityX);
            hash.Mix(VelocityY);
            hash.Mix(Grounded);
            hash.Mix(Facing);
            hash.Mix(_jumpWasHeld);
            hash.Mix(_rising);
            hash.Mix(_coyote.Remaining);
            hash.Mix(_buffer.Remaining);
        }

        /// <summary>
        /// 足場に運ばれる。地形にぶつかればそこで止まる（速度は変えない）。
        /// 運ばれた経路（横 → 縦）を返す。トゲ・スイッチ・敵の掃引は、この経路と <see cref="LastMotion"/> の両方で行う。
        /// </summary>
        internal Motion Carry(ISolidGrid grid, int dx, int dy)
        {
            var start = Body;
            var body = Body;
            BodyMotion.MoveX(grid, ref body, dx);
            var corner = body;
            BodyMotion.MoveY(grid, ref body, dy);
            Body = body;
            return new Motion(start, corner, body);
        }

        /// <summary>1 Tick 進めて、跳んだら true。<paramref name="ledges"/> は動いた後の足場（この Tick の前後の箱）。</summary>
        internal bool Step(ISolidGrid grid, RewindConfig config, PlayerInput input, Ledge[] ledges)
        {
            if (grid == null) { throw new ArgumentNullException(nameof(grid)); }
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            if (ledges == null) { throw new ArgumentNullException(nameof(ledges)); }

            Grounded = VelocityY <= 0 && IsGrounded(grid, Body, ledges);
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
                VelocityY = config.JumpSpeed;
                _rising = true;
                Grounded = false;
                _buffer.Clear();
                _coyote.Clear();
                jumped = true;
            }

            _buffer.Tick();
            Steer(config, input.Horizontal);
            if (_rising && !input.Jump && VelocityY > config.JumpCutSpeed)
            {
                VelocityY = config.JumpCutSpeed;
            }

            VelocityY = Math.Max(VelocityY - config.Gravity, -config.MaxFallSpeed);
            if (VelocityY <= 0)
            {
                _rising = false;
            }

            var start = Body;
            var body = Body;
            if (BodyMotion.MoveX(grid, ref body, VelocityX))
            {
                VelocityX = 0;
            }

            var corner = body;
            var falling = VelocityY <= 0;
            if (BodyMotion.MoveY(grid, ref body, VelocityY))
            {
                VelocityY = 0;
                _rising = false;
            }

            if (falling && Land(grid, corner, ref body, ledges))
            {
                VelocityY = 0;
            }

            Body = body;
            LastMotion = new Motion(start, corner, body);
            Grounded = VelocityY <= 0 && IsGrounded(grid, Body, ledges);
            return jumped;
        }

        public static bool IsGrounded(ISolidGrid grid, Box body, Ledge[] ledges)
        {
            if (GroundProbe.IsGrounded(grid, body)) { return true; }
            foreach (var ledge in ledges)
            {
                if (Ledge.Supports(ledge.After, body)) { return true; }
            }

            return false;
        }

        /// <summary>
        /// 下へ動いたとき、足場の上面を上から越えたら上面に乗せる。「上から」は、動く前の足元が足場の動く前か
        /// 動いた後の上面以上だったこと。乗せた箱が地形と重なる足場は使わない。最も高い上面を選ぶ。
        /// </summary>
        private static bool Land(ISolidGrid grid, Box corner, ref Box body, Ledge[] ledges)
        {
            var best = int.MinValue;
            foreach (var ledge in ledges)
            {
                var top = ledge.After.Top;
                var horizontal = corner.Left < ledge.After.Right && ledge.After.Left < corner.Right;
                if (!horizontal || corner.Bottom < Math.Min(ledge.Before.Top, top) || body.Bottom >= top || top <= best)
                {
                    continue;
                }

                if (SolidQuery.Overlaps(grid, body.At(body.X, top)))
                {
                    continue;
                }

                best = top;
            }

            if (best == int.MinValue) { return false; }
            body = body.At(body.X, best);
            return true;
        }

        private void Steer(RewindConfig config, int direction)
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
                VelocityX = Toward(VelocityX, 0, decel);
            }
            else if (VelocityX * direction > max)
            {
                VelocityX = Toward(VelocityX, direction * max, decel);
            }
            else
            {
                VelocityX = Toward(VelocityX, direction * max, accel);
            }
        }

        private static int Toward(int value, int target, int step)
        {
            return value < target ? Math.Min(value + step, target) : Math.Max(value - step, target);
        }
    }
}
