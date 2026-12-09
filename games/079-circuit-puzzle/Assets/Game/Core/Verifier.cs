using System;

namespace Game.Core
{
    public sealed class VerificationResult
    {
        private readonly ExecutionTrace[] _traces;
        private readonly ExecutionTrace[] _hiddenTraces;

        public VerificationResult(
            bool allPassed,
            bool hiddenPassed,
            int totalCycles,
            int instructionCount,
            int failedCaseIndex,
            int failedHiddenCaseIndex,
            ExecutionTrace[] traces,
            ExecutionTrace[] hiddenTraces)
        {
            AllPassed = allPassed;
            HiddenPassed = hiddenPassed;
            TotalCycles = totalCycles;
            InstructionCount = instructionCount;
            FailedCaseIndex = failedCaseIndex;
            FailedHiddenCaseIndex = failedHiddenCaseIndex;
            _traces = new ExecutionTrace[traces.Length];
            Array.Copy(traces, _traces, traces.Length);
            _hiddenTraces = new ExecutionTrace[hiddenTraces.Length];
            Array.Copy(hiddenTraces, _hiddenTraces, hiddenTraces.Length);
        }

        public bool AllPassed { get; }
        public bool HiddenPassed { get; }
        public int TotalCycles { get; }
        public int InstructionCount { get; }
        public int FailedCaseIndex { get; }
        public int FailedHiddenCaseIndex { get; }
        public int CaseCount => _traces.Length;
        public int HiddenCaseCount => _hiddenTraces.Length;

        public ExecutionTrace GetTrace(int caseIndex) => _traces[caseIndex];
        public ExecutionTrace GetHiddenTrace(int hiddenIndex) => _hiddenTraces[hiddenIndex];
    }

    /// <summary>
    /// 問題の公開 3 ケース（スコア計算対象）と非表示検証ケース（境界・過適合防止）を実行し、合否とスコアを判定する。
    /// </summary>
    public static class Verifier
    {
        public static VerificationResult VerifyAll(ChipProgram program, PuzzleSpec puzzle, int stepLimit)
        {
            if (program == null) { throw new ArgumentNullException(nameof(program)); }
            if (puzzle == null) { throw new ArgumentNullException(nameof(puzzle)); }

            var traces = new ExecutionTrace[puzzle.CaseCount];
            var publicPassed = true;
            var totalCycles = 0;
            var failedIndex = -1;

            for (int i = 0; i < puzzle.CaseCount; i++)
            {
                var trace = TraceRecorder.Run(program, puzzle.GetCase(i), stepLimit);
                traces[i] = trace;
                totalCycles += trace.FinalState.Cycles;
                if (!trace.Passed && publicPassed)
                {
                    publicPassed = false;
                    failedIndex = i;
                }
            }

            var hiddenTraces = new ExecutionTrace[puzzle.HiddenCaseCount];
            var hiddenPassed = true;
            var failedHiddenIndex = -1;

            for (int i = 0; i < puzzle.HiddenCaseCount; i++)
            {
                var trace = TraceRecorder.Run(program, puzzle.GetHiddenCase(i), stepLimit);
                hiddenTraces[i] = trace;
                if (!trace.Passed && hiddenPassed)
                {
                    hiddenPassed = false;
                    failedHiddenIndex = i;
                }
            }

            return new VerificationResult(
                publicPassed && hiddenPassed,
                hiddenPassed,
                totalCycles,
                program.Count,
                failedIndex,
                failedHiddenIndex,
                traces,
                hiddenTraces);
        }
    }
}
