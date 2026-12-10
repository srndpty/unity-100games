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
