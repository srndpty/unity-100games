using System;

namespace Game.Core
{
    /// <summary>ライダーの物理・アクション状態。</summary>
    public enum RiderState
    {
        Grounded = 0,
        Airborne = 1,
        Crashed = 2,
        Finished = 3,
    }

    /// <summary>滑走（ラン）の勝敗・終了状態。</summary>
    public enum RunOutcome
    {
        InProgress = 0,
        Completed = 1,
        TimeExpired = 2,
    }

    /// <summary>1 Tick 分のライダー入力コマンド。</summary>
    public readonly struct RiderCommand : IEquatable<RiderCommand>
    {
        public RiderCommand(
            int steer,
            bool crouch,
            bool brake,
            bool jumpPressed,
            bool indyGrabHeld,
            bool methodGrabHeld,
            bool flipHeld)
        {
            Steer = steer < 0 ? -1 : steer > 0 ? 1 : 0;
            Crouch = crouch;
            Brake = brake;
            JumpPressed = jumpPressed;
            IndyGrabHeld = indyGrabHeld;
            MethodGrabHeld = methodGrabHeld;
            FlipHeld = flipHeld;
        }

        /// <summary>左右入力（-1: 左、0: なし、+1: 右）。接地時はカービング、空中時はスピン。</summary>
        public int Steer { get; }

        /// <summary>クラウチ（前傾加速）。</summary>
        public bool Crouch { get; }

        /// <summary>ブレーキ（減速）。</summary>
        public bool Brake { get; }

        /// <summary>ジャンプ（オーリー）押下。</summary>
        public bool JumpPressed { get; }

        /// <summary>Indy Grab（J キー）ホールド。</summary>
        public bool IndyGrabHeld { get; }

        /// <summary>Method Grab（K キー）ホールド。</summary>
        public bool MethodGrabHeld { get; }

        /// <summary>Backflip（L キー）ホールド。</summary>
        public bool FlipHeld { get; }

        public bool HasAirTrickRequest => IndyGrabHeld || MethodGrabHeld || FlipHeld;

        public static RiderCommand None => default;

        public static bool operator ==(RiderCommand left, RiderCommand right) => left.Equals(right);

        public static bool operator !=(RiderCommand left, RiderCommand right) => !left.Equals(right);

        public bool Equals(RiderCommand other) =>
            Steer == other.Steer
            && Crouch == other.Crouch
            && Brake == other.Brake
            && JumpPressed == other.JumpPressed
            && IndyGrabHeld == other.IndyGrabHeld
            && MethodGrabHeld == other.MethodGrabHeld
            && FlipHeld == other.FlipHeld;

        public override bool Equals(object? obj) => obj is RiderCommand other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(Steer, Crouch, Brake, JumpPressed, IndyGrabHeld, MethodGrabHeld, FlipHeld);
    }

    /// <summary>1 Tick 内に起きたイベントの種別。</summary>
    public enum RunEventKind
    {
        Jumped = 0,
        KickerLaunch = 1,
        TrickPerformed = 2,
        TrickRejectedGrounded = 3,
        LandedClean = 4,
        LandedCrash = 5,
        ObstacleCrash = 6,
        Recovered = 7,
        GatePassed = 8,
        RunCompleted = 9,
        TimeExpired = 10,
    }

    /// <summary>Core が通知する 1 件の出来事。</summary>
    public readonly struct RunEvent
    {
        public RunEvent(
            int tick,
            RunEventKind kind,
            TrickKind trick = TrickKind.None,
            LandingFailureReason failureReason = LandingFailureReason.None,
            int value = 0)
        {
            Tick = tick;
            Kind = kind;
            Trick = trick;
            FailureReason = failureReason;
            Value = value;
        }

        public int Tick { get; }

        public RunEventKind Kind { get; }

        public TrickKind Trick { get; }

        public LandingFailureReason FailureReason { get; }

        public int Value { get; }
    }
}
