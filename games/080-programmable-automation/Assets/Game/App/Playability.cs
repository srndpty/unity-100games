using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>設定アセットの妥当性・全 5 問完走・競合/上限停止をまとめて検証する（ビルド前検証からも使用）。</summary>
    public static class Playability
    {
        public static string? Verify(AutomationConfig config)
        {
            if (config == null) { return "設定が null です。"; }
            var configError = config.Validate();
            if (configError != null) { return configError; }

            var store = new MemorySaveStore();
            var flow = new AutomationFlow(config, store);
            var report = Pilot.SolveAll(flow);
            if (!report.CompletedAll)
            {
                return report.Failure ?? "全 5 問の完走に失敗しました。";
            }

            // 保存されたデータで再構築しても全問クリア・最良スコア・最良解が復元されることを検証
            var reloaded = new AutomationFlow(config, store);
            if (reloaded.SaveLoadFailed || !reloaded.Progress.AllCleared || reloaded.Progress.TotalStars != PuzzleCatalog.Count * 3)
            {
                return $"セーブ復元検証に失敗しました: {reloaded.SaveLoadError}";
            }

            for (int p = 0; p < PuzzleCatalog.Count; p++)
            {
                var orig = flow.Progress.Entries[p];
                var copy = reloaded.Progress.Entries[p];
                if (!copy.Cleared || copy.BestCycles != orig.BestCycles || copy.BestOps != orig.BestOps || copy.BestStars != orig.BestStars)
                {
                    return $"問題 {p + 1} のセーブ復元スコアが一致しません。";
                }

                for (int b = 0; b < orig.BestSources.Count; b++)
                {
                    if (copy.BestSources[b] != orig.BestSources[b])
                    {
                        return $"問題 {p + 1} Bot {b} の最良解ソースが復元されていません。";
                    }
                }
            }

            // 同時占有競合が Flow 経由のトレースで検出されることを検証
            if (!reloaded.Dispatch(AutomationIntent.OpenSelect()) ||
                !reloaded.Dispatch(AutomationIntent.OpenPuzzle(2)) ||
                !reloaded.Dispatch(AutomationIntent.EditSource(0, "GRAB\nRIGHT\nRIGHT\nRIGHT\nRIGHT\nDROP")) ||
                !reloaded.Dispatch(AutomationIntent.EditSource(1, "GRAB\nDOWN\nDOWN\nDOWN\nDOWN\nDROP")) ||
                !reloaded.Dispatch(AutomationIntent.JumpToEnd()) ||
                !reloaded.IsAtFailureFrame ||
                reloaded.ActiveTrace?.Failure?.Kind != FailureKind.CellConflict)
            {
                return "P03 の同時占有競合トレース検証に失敗しました。";
            }

            // ステップ制限超過が Flow 経由のトレースで検出されることを検証
            if (!reloaded.Dispatch(AutomationIntent.BackToSelect()) ||
                !reloaded.Dispatch(AutomationIntent.OpenPuzzle(0)) ||
                !reloaded.Dispatch(AutomationIntent.EditSource(0, "WAIT")) ||
                !reloaded.Dispatch(AutomationIntent.JumpToEnd()) ||
                !reloaded.IsAtFailureFrame ||
                reloaded.ActiveTrace?.Failure?.Kind != FailureKind.StepLimitExceeded)
            {
                return "P01 のステップ制限停止検証に失敗しました。";
            }

            return null;
        }
    }
}
