using System;

namespace Game.Core
{
    public sealed class VerificationResult
    {
        private readonly ExecutionTrace[] _traces;

        public VerificationResult(
            bool allPassed,
            int totalCycles,
            int instructionCount,
            int failedCaseIndex,
            ExecutionTrace[] traces)
        {
            AllPassed = allPassed;
            TotalCycles = totalCycles;
            InstructionCount = instructionCount;
            FailedCaseIndex = failedCaseIndex;
            _traces = new ExecutionTrace[traces.Length];
            Array.Copy(traces, _traces, traces.Length);
        }

        public bool AllPassed { get; }
        public int TotalCycles { get; }
        public int InstructionCount { get; }
        public int FailedCaseIndex { get; }
        public int CaseCount => _traces.Length;

        public ExecutionTrace GetTrace(int caseIndex) => _traces[caseIndex];
    }

    /// <summary>問題の全テストケースを実行し、合否とスコア（合計サイクル数・命令数）を判定する。</summary>
    public static class Verifier
    {
        public static VerificationResult VerifyAll(ChipProgram program, PuzzleSpec puzzle, int stepLimit)
        {
            if (program == null) { throw new ArgumentNullException(nameof(program)); }
            if (puzzle == null) { throw new ArgumentNullException(nameof(puzzle)); }

            var traces = new ExecutionTrace[puzzle.CaseCount];
            var allPassed = true;
            var totalCycles = 0;
            var failedIndex = -1;

            for (int i = 0; i < puzzle.CaseCount; i++)
            {
                var trace = TraceRecorder.Run(program, puzzle.GetCase(i), stepLimit);
                traces[i] = trace;
                totalCycles += trace.FinalState.Cycles;
                if (!trace.Passed && allPassed)
                {
                    allPassed = false;
                    failedIndex = i;
                }
            }

            return new VerificationResult(allPassed, totalCycles, program.Count, failedIndex, traces);
        }
    }
}
