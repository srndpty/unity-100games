using Game.Core;

namespace Game.App
{
    public enum ScreenId
    {
        Title = 0,
        Select = 1,
        Workbench = 2,
        Result = 3,
        HowTo = 4,
        Hint = 5,
    }

    public enum IntentKind
    {
        OpenSelect = 0,
        BackToTitle = 1,
        OpenHowTo = 2,
        OpenHint = 3,
        CloseModal = 4,
        OpenPuzzle = 5,
        SelectBot = 6,
        EditSource = 7,
        AppendOp = 8,
        ClearSource = 9,
        LoadBestSource = 10,
        RunAuto = 11,
        TogglePlay = 12,
        StepForward = 13,
        StepBackward = 14,
        SeekTo = 15,
        JumpToEnd = 16,
        StopTrace = 17,
        CycleSpeed = 18,
        RetryPuzzle = 19,
        NextPuzzle = 20,
        BackToSelect = 21,
        RevealNextHint = 22,
        RecoverResetSave = 23,
        RecoverReloadSave = 24,
        RetrySave = 25,
    }

    /// <summary>UI・入力から Game.App へ渡す操作意図。</summary>
    public readonly struct AutomationIntent
    {
        private AutomationIntent(IntentKind kind, int intArg, string textArg, OpCode opArg, int cursorStart = -1, int cursorEnd = -1)
        {
            Kind = kind;
            IntArg = intArg;
            TextArg = textArg;
            OpArg = opArg;
            CursorStart = cursorStart;
            CursorEnd = cursorEnd;
        }

        public IntentKind Kind { get; }
        public int IntArg { get; }
        public string TextArg { get; }
        public OpCode OpArg { get; }
        public int CursorStart { get; }
        public int CursorEnd { get; }

        public static AutomationIntent OpenSelect() => new(IntentKind.OpenSelect, 0, "", OpCode.Wait);
        public static AutomationIntent BackToTitle() => new(IntentKind.BackToTitle, 0, "", OpCode.Wait);
        public static AutomationIntent OpenHowTo() => new(IntentKind.OpenHowTo, 0, "", OpCode.Wait);
        public static AutomationIntent OpenHint() => new(IntentKind.OpenHint, 0, "", OpCode.Wait);
        public static AutomationIntent CloseModal() => new(IntentKind.CloseModal, 0, "", OpCode.Wait);
        public static AutomationIntent OpenPuzzle(int puzzleIndex) => new(IntentKind.OpenPuzzle, puzzleIndex, "", OpCode.Wait);
        public static AutomationIntent SelectBot(int botIndex) => new(IntentKind.SelectBot, botIndex, "", OpCode.Wait);
        public static AutomationIntent EditSource(int botIndex, string source) => new(IntentKind.EditSource, botIndex, source ?? "", OpCode.Wait);
        public static AutomationIntent AppendOp(int botIndex, OpCode op, int cursorStart = -1, int cursorEnd = -1) =>
            new(IntentKind.AppendOp, botIndex, "", op, cursorStart, cursorEnd);
        public static AutomationIntent ClearSource(int botIndex) => new(IntentKind.ClearSource, botIndex, "", OpCode.Wait);
        public static AutomationIntent LoadBestSource() => new(IntentKind.LoadBestSource, 0, "", OpCode.Wait);
        public static AutomationIntent RunAuto() => new(IntentKind.RunAuto, 0, "", OpCode.Wait);
        public static AutomationIntent TogglePlay() => new(IntentKind.TogglePlay, 0, "", OpCode.Wait);
        public static AutomationIntent StepForward() => new(IntentKind.StepForward, 0, "", OpCode.Wait);
        public static AutomationIntent StepBackward() => new(IntentKind.StepBackward, 0, "", OpCode.Wait);
        public static AutomationIntent SeekTo(int frameIndex) => new(IntentKind.SeekTo, frameIndex, "", OpCode.Wait);
        public static AutomationIntent JumpToEnd() => new(IntentKind.JumpToEnd, 0, "", OpCode.Wait);
        public static AutomationIntent StopTrace() => new(IntentKind.StopTrace, 0, "", OpCode.Wait);
        public static AutomationIntent CycleSpeed() => new(IntentKind.CycleSpeed, 0, "", OpCode.Wait);
        public static AutomationIntent RetryPuzzle() => new(IntentKind.RetryPuzzle, 0, "", OpCode.Wait);
        public static AutomationIntent NextPuzzle() => new(IntentKind.NextPuzzle, 0, "", OpCode.Wait);
        public static AutomationIntent BackToSelect() => new(IntentKind.BackToSelect, 0, "", OpCode.Wait);
        public static AutomationIntent RevealNextHint() => new(IntentKind.RevealNextHint, 0, "", OpCode.Wait);
        public static AutomationIntent RecoverResetSave() => new(IntentKind.RecoverResetSave, 0, "", OpCode.Wait);
        public static AutomationIntent RecoverReloadSave() => new(IntentKind.RecoverReloadSave, 0, "", OpCode.Wait);
        public static AutomationIntent RetrySave() => new(IntentKind.RetrySave, 0, "", OpCode.Wait);
    }
}
