using System;

namespace Game.App
{
    /// <summary>アプリの画面状態。</summary>
    public enum AppScreen
    {
        Title = 0,
        Playing = 1,
        Paused = 2,
        Finished = 3,
    }

    /// <summary>Unity 層から App へ渡す 1 フレーム分の入力意図。</summary>
    public readonly struct SnowboardIntent : IEquatable<SnowboardIntent>
    {
        public SnowboardIntent(
            int steer,
            bool crouch,
            bool brake,
            bool jumpHeld,
            bool jumpPressed,
            bool indyGrabHeld,
            bool methodGrabHeld,
            bool flipHeld,
            bool startOrRetryPressed,
            bool pauseTogglePressed,
            bool returnToTitlePressed)
        {
            Steer = steer < 0 ? -1 : steer > 0 ? 1 : 0;
            Crouch = crouch;
            Brake = brake;
            JumpHeld = jumpHeld;
            JumpPressed = jumpPressed;
            IndyGrabHeld = indyGrabHeld;
            MethodGrabHeld = methodGrabHeld;
            FlipHeld = flipHeld;
            StartOrRetryPressed = startOrRetryPressed;
            PauseTogglePressed = pauseTogglePressed;
            ReturnToTitlePressed = returnToTitlePressed;
        }

        public int Steer { get; }

        public bool Crouch { get; }

        public bool Brake { get; }

        public bool JumpHeld { get; }

        public bool JumpPressed { get; }

        public bool IndyGrabHeld { get; }

        public bool MethodGrabHeld { get; }

        public bool FlipHeld { get; }

        public bool StartOrRetryPressed { get; }

        public bool PauseTogglePressed { get; }

        public bool ReturnToTitlePressed { get; }

        public static SnowboardIntent None => default;

        public static bool operator ==(SnowboardIntent left, SnowboardIntent right) => left.Equals(right);

        public static bool operator !=(SnowboardIntent left, SnowboardIntent right) => !left.Equals(right);

        public bool Equals(SnowboardIntent other) =>
            Steer == other.Steer
            && Crouch == other.Crouch
            && Brake == other.Brake
            && JumpHeld == other.JumpHeld
            && JumpPressed == other.JumpPressed
            && IndyGrabHeld == other.IndyGrabHeld
            && MethodGrabHeld == other.MethodGrabHeld
            && FlipHeld == other.FlipHeld
            && StartOrRetryPressed == other.StartOrRetryPressed
            && PauseTogglePressed == other.PauseTogglePressed
            && ReturnToTitlePressed == other.ReturnToTitlePressed;

        public override bool Equals(object? obj) => obj is SnowboardIntent other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Steer);
            hash.Add(Crouch);
            hash.Add(Brake);
            hash.Add(JumpHeld);
            hash.Add(JumpPressed);
            hash.Add(IndyGrabHeld);
            hash.Add(MethodGrabHeld);
            hash.Add(FlipHeld);
            hash.Add(StartOrRetryPressed);
            hash.Add(PauseTogglePressed);
            hash.Add(ReturnToTitlePressed);
            return hash.ToHashCode();
        }
    }
}
