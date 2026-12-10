using Game.Core;

namespace Game.App
{
    public enum ScreenState
    {
        Title = 0,
        HowToPlay = 1,
        Playing = 2,
        Paused = 3,
        MatchEnd = 4,
    }

    public enum CommandKind
    {
        StartMatch = 0,
        OpenHowToPlay = 1,
        ReturnToTitle = 2,
        TogglePause = 3,
        RestartMatch = 4,
        BuyWeapon = 5,
        FinishBuyPhase = 6,
        SwitchPrimary = 7,
        SwitchSecondary = 8,
        StartReload = 9,
    }

    /// <summary>発生時刻付きの連続入力イベント。各イベントの時刻まで Tick を進めてから順に反映する。</summary>
    public enum TimedInputKind
    {
        MoveForwardPos = 0,
        MoveForwardNeg = 1,
        MoveRightPos = 2,
        MoveRightNeg = 3,
        Walk = 4,
        Fire = 5,
        LookDelta = 6,
    }

    public readonly struct TimedInput
    {
        public TimedInput(double timeSeconds, TimedInputKind kind, bool pressed = false, int yawDelta = 0, int pitchDelta = 0)
        {
            TimeSeconds = timeSeconds;
            Kind = kind;
            Pressed = pressed;
            YawDelta = yawDelta;
            PitchDelta = pitchDelta;
        }

        public double TimeSeconds { get; }

        public TimedInputKind Kind { get; }

        public bool Pressed { get; }

        public int YawDelta { get; }

        public int PitchDelta { get; }
    }

    /// <summary>Flow へ発行された離散コマンドとその結果の記録。</summary>
    public readonly struct CommandRecord
    {
        public CommandRecord(int sequence, CommandKind kind, WeaponId weaponArg, ActionResult result)
        {
            Sequence = sequence;
            Kind = kind;
            WeaponArg = weaponArg;
            Result = result;
        }

        public int Sequence { get; }

        public CommandKind Kind { get; }

        public WeaponId WeaponArg { get; }

        public ActionResult Result { get; }
    }
}
