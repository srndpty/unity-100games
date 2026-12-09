using System;
using Game.Core;

namespace Game.App
{
    public sealed class PilotReport
    {
        public PilotReport(bool completedAll, int totalStars, string? failure)
        {
            CompletedAll = completedAll;
            TotalStars = totalStars;
            Failure = failure;
        }

        public bool CompletedAll { get; }
        public int TotalStars { get; }
        public string? Failure { get; }
    }

    /// <summary>Flow 経由で全 5 問を参照解で完走する操縦役。</summary>
    public static class Pilot
    {
        public static PilotReport SolveAll(AutomationFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }

            if (flow.Screen == ScreenId.Title)
            {
                if (!flow.Dispatch(AutomationIntent.OpenSelect()) || flow.Screen != ScreenId.Select)
                {
                    return new PilotReport(false, 0, "タイトルから問題一覧へ遷移できませんでした。");
                }
            }

            if (flow.Screen != ScreenId.Select)
            {
                return new PilotReport(false, 0, $"問題一覧画面ではありません（現在: {flow.Screen}）。");
            }

            for (int i = 0; i < PuzzleCatalog.Count; i++)
            {
                if (!flow.Dispatch(AutomationIntent.OpenPuzzle(i)) || flow.Screen != ScreenId.Workbench || flow.CurrentPuzzleIndex != i)
                {
                    return new PilotReport(false, flow.Progress.TotalStars, $"問題 {i + 1} を開けませんでした。");
                }

                var spec = PuzzleCatalog.Get(i);
                for (int b = 0; b < spec.Actuators.Count; b++)
                {
                    if (!flow.Dispatch(AutomationIntent.EditSource(b, spec.ReferenceSources[b])))
                    {
                        return new PilotReport(false, flow.Progress.TotalStars, $"問題 {i + 1} Bot {b} の入力に失敗しました。");
                    }
                }

                if (!flow.Dispatch(AutomationIntent.JumpToEnd()) || flow.Screen != ScreenId.Result || flow.LastClearedTrace == null || !flow.LastClearedTrace.Succeeded)
                {
                    return new PilotReport(false, flow.Progress.TotalStars, $"問題 {i + 1} の参照解でクリアできませんでした。");
                }

                if (flow.LastClearedTrace.Stars != 3)
                {
                    return new PilotReport(false, flow.Progress.TotalStars, $"問題 {i + 1} が星 3 未満でした（★{flow.LastClearedTrace.Stars}）。");
                }

                if (!flow.Dispatch(AutomationIntent.BackToSelect()) || flow.Screen != ScreenId.Select)
                {
                    return new PilotReport(false, flow.Progress.TotalStars, $"問題 {i + 1} の結果画面から一覧へ戻れませんでした。");
                }
            }

            return new PilotReport(flow.Progress.AllCleared, flow.Progress.TotalStars, flow.Progress.AllCleared ? null : "全問クリア状態になっていません。");
        }
    }
}
