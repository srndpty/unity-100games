namespace Game.App
{
    public enum ScreenId
    {
        Title = 0,
        HowTo = 1,
        Select = 2,
        Bench = 3,
        Trace = 4,
        Result = 5,
        Hint = 6,

        /// <summary>既存のセーブを捨ててよいかの確認。</summary>
        SaveConfirm = 7,
    }

    public enum IntentKind
    {
        OpenHowTo = 1,
        StartSelect = 2,
        BackToTitle = 3,
        OpenPuzzle = 4,
        EditSource = 5,
        SelectCase = 6,
        RunToggle = 7,
        StepForward = 8,
        StepBackward = 9,
        SeekTo = 10,
        StopTrace = 11,
        VerifyAll = 12,
        RetryPuzzle = 13,
        NextPuzzle = 14,
        BackToSelect = 15,
        RetrySave = 16,
        CloseHowTo = 17,
        OpenHint = 18,
        RevealNextHint = 19,
        CloseHint = 20,
        ReloadSave = 21,
        /// <summary>読めないセーブの作り直しを選ぶ。読み直してから確かめるだけで、まだ書かない。</summary>
        AcknowledgeResetSave = 22,

        /// <summary>確認画面：今の進行で上書きする。</summary>
        ReplaceSave = 23,

        /// <summary>確認画面：今の進行を捨て、見つかったセーブを使う。</summary>
        UseFoundSave = 24,

        /// <summary>確認画面：やめる。</summary>
        CancelSaveConfirm = 25,
    }

    public enum SoundCue
    {
        None = 0,
        Click = 1,
        Step = 2,
        Output = 3,
        Pass = 4,
        Fail = 5,
        Error = 6,
    }

    public readonly struct CircuitIntent
    {
        public CircuitIntent(
            IntentKind kind,
            int intArg = 0,
            string? textArg = null,
            int traceVersion = -1)
        {
            Kind = kind;
            IntArg = intArg;
            TextArg = textArg;
            TraceVersion = traceVersion;
        }

        public IntentKind Kind { get; }
        public int IntArg { get; }
        public string? TextArg { get; }
        public int TraceVersion { get; }

        public static CircuitIntent OpenHowTo() => new(IntentKind.OpenHowTo);
        public static CircuitIntent StartSelect() => new(IntentKind.StartSelect);
        public static CircuitIntent BackToTitle() => new(IntentKind.BackToTitle);
        public static CircuitIntent OpenPuzzle(int puzzleIndex) => new(IntentKind.OpenPuzzle, puzzleIndex);
        public static CircuitIntent EditSource(string source) => new(IntentKind.EditSource, 0, source);
        public static CircuitIntent SelectCase(int caseIndex) => new(IntentKind.SelectCase, caseIndex);
        public static CircuitIntent RunToggle(int traceVersion = -1) => new(IntentKind.RunToggle, 0, null, traceVersion);
        public static CircuitIntent StepForward(int traceVersion = -1) => new(IntentKind.StepForward, 0, null, traceVersion);
        public static CircuitIntent StepBackward(int traceVersion = -1) => new(IntentKind.StepBackward, 0, null, traceVersion);
        public static CircuitIntent SeekTo(int stepIndex, int traceVersion = -1) => new(IntentKind.SeekTo, stepIndex, null, traceVersion);
        public static CircuitIntent StopTrace(int traceVersion = -1) => new(IntentKind.StopTrace, 0, null, traceVersion);
        public static CircuitIntent VerifyAll() => new(IntentKind.VerifyAll);
        public static CircuitIntent RetryPuzzle() => new(IntentKind.RetryPuzzle);
        public static CircuitIntent NextPuzzle() => new(IntentKind.NextPuzzle);
        public static CircuitIntent BackToSelect() => new(IntentKind.BackToSelect);
        public static CircuitIntent RetrySave() => new(IntentKind.RetrySave);
        public static CircuitIntent CloseHowTo() => new(IntentKind.CloseHowTo);
        public static CircuitIntent OpenHint() => new(IntentKind.OpenHint);
        public static CircuitIntent RevealNextHint() => new(IntentKind.RevealNextHint);
        public static CircuitIntent CloseHint() => new(IntentKind.CloseHint);
        public static CircuitIntent ReloadSave() => new(IntentKind.ReloadSave);
        public static CircuitIntent AcknowledgeResetSave() => new(IntentKind.AcknowledgeResetSave);

        /// <summary>確認画面の操作は、描いた確認の版（<see cref="CircuitFlow.SaveConfirmVersion"/>）を持つ。</summary>
        public static CircuitIntent ReplaceSave(int confirmVersion) => new(IntentKind.ReplaceSave, confirmVersion);
        public static CircuitIntent UseFoundSave(int confirmVersion) => new(IntentKind.UseFoundSave, confirmVersion);
        public static CircuitIntent CancelSaveConfirm(int confirmVersion) => new(IntentKind.CancelSaveConfirm, confirmVersion);
    }
}
