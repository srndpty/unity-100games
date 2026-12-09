using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>ビルド前検証。設定の妥当性と、全 10 問の参照解完走・セーブ往復を保証する。</summary>
    public static class Playability
    {
        public static string? Verify(CircuitConfig config)
        {
            if (config == null)
            {
                return "設定が null です。";
            }

            var configError = config.Validate();
            if (configError != null)
            {
                return configError;
            }

            var rules = config.ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var store = new MemorySaveStore();
            var flow = new CircuitFlow(rules, catalog, store);

            var report = Pilot.SolveAll(flow);
            if (!report.CompletedAll)
            {
                return $"操縦役による全問完走に失敗しました: {report.FailureReason}";
            }

            if (flow.HasSaveFailure || store.Content == null)
            {
                return "完走後のセーブが書き込まれていません。";
            }

            var reloaded = new CircuitFlow(rules, catalog, store);
            if (reloaded.LoadState != SaveLoadState.Loaded ||
                !reloaded.Progress.AllSolved ||
                reloaded.Progress.ComputeHash() != flow.Progress.ComputeHash())
            {
                return "セーブの再読み込み後に進捗と最良スコアが一致しませんでした。";
            }

            return null;
        }
    }
}
