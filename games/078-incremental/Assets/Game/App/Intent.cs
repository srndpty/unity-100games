namespace Game.App
{
    public enum IntentKind
    {
        None = 0,
        StartNew = 1,
        ContinueSave = 2,
        OpenHowToPlay = 3,
        CloseHowToPlay = 4,
        ClickProduce = 5,
        BuyFacility = 6,
        BuyUpgrade = 7,
        ManualSave = 8,
        Pause = 9,
        Resume = 10,
        SaveAndReturnToTitle = 11,
        ReturnToTitle = 12,
        DismissBanner = 13,
        RereadSave = 14,
        ConfirmYes = 15,
        ConfirmNo = 16,

        /// <summary>フォーカス喪失・終了のときの保存。確認の画面を開かない。</summary>
        AutoSave = 17,
    }

    public readonly struct Intent
    {
        public Intent(IntentKind kind, int index = -1)
        {
            Kind = kind;
            Index = index;
        }

        public IntentKind Kind { get; }
        public int Index { get; }

        public static Intent StartNew() => new(IntentKind.StartNew);
        public static Intent ContinueSave() => new(IntentKind.ContinueSave);
        public static Intent OpenHowToPlay() => new(IntentKind.OpenHowToPlay);
        public static Intent CloseHowToPlay() => new(IntentKind.CloseHowToPlay);
        public static Intent ClickProduce() => new(IntentKind.ClickProduce);
        public static Intent BuyFacility(int index) => new(IntentKind.BuyFacility, index);
        public static Intent BuyUpgrade(int index) => new(IntentKind.BuyUpgrade, index);
        public static Intent ManualSave() => new(IntentKind.ManualSave);
        public static Intent Pause() => new(IntentKind.Pause);
        public static Intent Resume() => new(IntentKind.Resume);
        public static Intent SaveAndReturnToTitle() => new(IntentKind.SaveAndReturnToTitle);
        public static Intent ReturnToTitle() => new(IntentKind.ReturnToTitle);
        public static Intent DismissBanner() => new(IntentKind.DismissBanner);
        public static Intent RereadSave() => new(IntentKind.RereadSave);
        public static Intent ConfirmYes() => new(IntentKind.ConfirmYes);
        public static Intent ConfirmNo() => new(IntentKind.ConfirmNo);
        public static Intent AutoSave() => new(IntentKind.AutoSave);
    }
}
