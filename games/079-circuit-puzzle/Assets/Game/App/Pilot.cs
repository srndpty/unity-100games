using System;
using Game.Core;

namespace Game.App
{
    public readonly struct PuzzleMetric
    {
        public PuzzleMetric(int puzzleIndex, string code, int instructionCount, int totalCycles, int maxCaseSteps)
        {
            PuzzleIndex = puzzleIndex;
            Code = code;
            InstructionCount = instructionCount;
            TotalCycles = totalCycles;
            MaxCaseSteps = maxCaseSteps;
        }

        public int PuzzleIndex { get; }
        public string Code { get; }
        public int InstructionCount { get; }
        public int TotalCycles { get; }
        public int MaxCaseSteps { get; }
    }

    public sealed class PilotReport
    {
        private readonly PuzzleMetric[] _metrics;

        public PilotReport(bool completedAll, string? failureReason, PuzzleMetric[] metrics)
        {
            CompletedAll = completedAll;
            FailureReason = failureReason;
            _metrics = new PuzzleMetric[metrics.Length];
            Array.Copy(metrics, _metrics, metrics.Length);
        }

        public bool CompletedAll { get; }
        public string? FailureReason { get; }
        public int MetricCount => _metrics.Length;
        public PuzzleMetric GetMetric(int index) => _metrics[index];
    }

    /// <summary>
    /// 参照解を人間と同じ意図列で入力し、全 10 問を完走する操縦役。
    /// App テスト・PlayMode テスト・撮影台本で共有する。
    /// </summary>
    public static class Pilot
    {
        public static PilotReport SolveAll(CircuitFlow flow)
        {
            if (flow == null)
            {
                throw new ArgumentNullException(nameof(flow));
            }

            var metrics = new PuzzleMetric[flow.Catalog.Count];

            if (flow.Screen == ScreenId.Title)
            {
                if (!flow.Apply(CircuitIntent.StartSelect()))
                {
                    return new PilotReport(false, "タイトルから一覧へ遷移できませんでした。", Array.Empty<PuzzleMetric>());
                }
            }

            for (int i = 0; i < flow.Catalog.Count; i++)
            {
                if (flow.Screen == ScreenId.Select)
                {
                    if (!flow.Apply(CircuitIntent.OpenPuzzle(i)))
                    {
                        return new PilotReport(false, $"問題 {i + 1} を開けませんでした。", metrics);
                    }
                }

                var puzzle = flow.Catalog.GetPuzzle(i);
                if (!flow.Apply(CircuitIntent.EditSource(puzzle.ReferenceSource)))
                {
                    return new PilotReport(false, $"問題 {i + 1} の参照解を入力できませんでした。", metrics);
                }

                if (!flow.Apply(CircuitIntent.VerifyAll()))
                {
                    return new PilotReport(false, $"問題 {i + 1} の検証を開始できませんでした。", metrics);
                }

                if (!flow.LastPassed || flow.LastVerification == null)
                {
                    return new PilotReport(false, $"問題 {i + 1} の参照解が検証に不合格でした。", metrics);
                }

                if (flow.HasSaveFailure)
                {
                    return new PilotReport(false, $"問題 {i + 1} の合格後にセーブ保存が失敗しました。", metrics);
                }

                var maxCaseSteps = 0;
                for (int c = 0; c < flow.LastVerification.CaseCount; c++)
                {
                    var steps = flow.LastVerification.GetTrace(c).StepCount;
                    if (steps > maxCaseSteps)
                    {
                        maxCaseSteps = steps;
                    }
                }

                metrics[i] = new PuzzleMetric(
                    i,
                    puzzle.Code,
                    flow.LastVerification.InstructionCount,
                    flow.LastVerification.TotalCycles,
                    maxCaseSteps);

                if (i + 1 < flow.Catalog.Count)
                {
                    if (!flow.Apply(CircuitIntent.NextPuzzle()))
                    {
                        return new PilotReport(false, $"問題 {i + 1} から次の問題へ進めませんでした。", metrics);
                    }
                }
                else
                {
                    if (!flow.Apply(CircuitIntent.BackToSelect()))
                    {
                        return new PilotReport(false, "最終問題の結果から問題一覧へ戻れませんでした。", metrics);
                    }
                }
            }

            return new PilotReport(flow.Progress.AllSolved, flow.Progress.AllSolved ? null : "全問クリアになりませんでした。", metrics);
        }
    }
}
