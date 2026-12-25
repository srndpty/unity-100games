using Game.Core;

namespace Game.App
{
    /// <summary>UI 表示用の日本語文言とエラー・トレース説明の整形。</summary>
    public static class Texts
    {
        public const string Subtitle = "命令列で複数ボットを同期させる自動化パズル";

        public const string HowToBody =
            "【目的】\n" +
            "各ボットに命令列を書いて実行し、素材を運搬・加工・組立して目標個数を納品口(OUT)へ届けます。\n" +
            "命令列の末尾まで実行すると、自動的に先頭へ戻ってループします。\n\n" +
            "【命令一覧（1行1命令、#以降はコメント、略記可）】\n" +
            "  UP / U     : 上へ 1 マス移動\n" +
            "  DOWN / D   : 下へ 1 マス移動\n" +
            "  LEFT / L   : 左へ 1 マス移動\n" +
            "  RIGHT / R  : 右へ 1 マス移動\n" +
            "  GRAB / G   : 足元のアイテムを掴む\n" +
            "  DROP / P   : 持っているアイテムを足元へ置く（加工・組立・納品）\n" +
            "  WAIT / W   : その場で 1 サイクル待機\n" +
            "  SYNC / S   : 全ボットが SYNC に揃うまで待機し、一斉に次へ進む\n\n" +
            "【衝突と同期のルール】\n" +
            "・全ボットは毎サイクル同時に動きます。\n" +
            "・2台が同じマスへ入る（同時占有）またはすれ違うと即座に停止します。\n" +
            "・失敗時はトレースの「1歩戻る／進む」で原因サイクルと赤枠マスを確認できます。\n\n" +
            "【スコア（最大 ★3）】\n" +
            "  ★1: 目標個数を納品 / ★2: 目標サイクル以内 / ★3: 目標手数(総命令数)以内";

        private const int MaxReasonLength = 160;

        /// <summary>OS の理由にはファイルのパスが入って長くなるので、画面に収まる長さで切る。</summary>
        public static string Shorten(string reason) =>
            reason.Length <= MaxReasonLength ? reason : reason.Substring(0, MaxReasonLength) + "…";

        public static string SaveConfirmTitle(AutomationFlow flow) =>
            flow.FoundProgress != null ? "別のセーブが見つかりました" : "既存のセーブを捨てますか？";

        public static string SaveConfirmBody(AutomationFlow flow)
        {
            if (flow.FoundProgress != null)
            {
                return "残せるのは、どちらか一方だけです。\n\n" +
                    $"見つかったセーブ：クリア {flow.FoundProgress.ClearedCount} / {PuzzleCatalog.Count} 問　★ {flow.FoundProgress.TotalStars}\n" +
                    $"今の進行：クリア {flow.Progress.ClearedCount} / {PuzzleCatalog.Count} 問　★ {flow.Progress.TotalStars}\n\n" +
                    "選ばなかったほうの、クリア・最良の解・編集中の命令は元に戻せません。";
            }

            return $"理由：{Shorten(flow.ExistingReason)}\n\n" +
                (flow.ExistingSave == SaveText.ExistingSave.Vanished
                    ? "保存すると、同じ場所に新しいセーブを作ります。"
                    : "上書きすると、このセーブの内容は元に戻せません。");
        }

        public static string ReplaceSaveLabel(AutomationFlow flow) =>
            flow.HasUnsavedWork ? "今の進行で上書きする" : "初期状態で作り直す";

        public static string ItemName(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.Raw: return "鉱石";
                case ItemKind.Refined: return "精錬鉄";
                case ItemKind.Part: return "部品";
                case ItemKind.Core: return "コア";
                case ItemKind.Unit: return "完成品";
                case ItemKind.Blue: return "青素材";
                case ItemKind.Amber: return "橙素材";
                default: return "なし";
            }
        }

        public static string ItemShort(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.Raw: return "鉱";
                case ItemKind.Refined: return "鉄";
                case ItemKind.Part: return "部";
                case ItemKind.Core: return "核";
                case ItemKind.Unit: return "完";
                case ItemKind.Blue: return "青";
                case ItemKind.Amber: return "橙";
                default: return "";
            }
        }

        public static string OpName(OpCode op)
        {
            switch (op)
            {
                case OpCode.Up: return "UP";
                case OpCode.Down: return "DOWN";
                case OpCode.Left: return "LEFT";
                case OpCode.Right: return "RIGHT";
                case OpCode.Grab: return "GRAB";
                case OpCode.Drop: return "DROP";
                case OpCode.Wait: return "WAIT";
                case OpCode.Sync: return "SYNC";
                default: return "WAIT";
            }
        }

        public static string BotName(PuzzleSpec spec, int botIndex) =>
            botIndex >= 0 && botIndex < spec.Actuators.Count ? spec.Actuators[botIndex].Name : $"Bot {botIndex}";

        public static string FormatFailure(PuzzleSpec spec, FailureInfo f)
        {
            string botA = BotName(spec, f.PrimaryBot);
            string botB = f.SecondaryBot >= 0 ? BotName(spec, f.SecondaryBot) : "";

            switch (f.Kind)
            {
                case FailureKind.OutOfBounds:
                    return $"[Cycle {f.Cycle}] 盤外移動: {botA} が盤外 {f.PrimaryPos} へ出ようとしました（{f.PrimaryLine}行目）。";
                case FailureKind.WallCollision:
                    return $"[Cycle {f.Cycle}] 壁衝突: {botA} が壁 {f.PrimaryPos} に衝突しました（{f.PrimaryLine}行目）。";
                case FailureKind.CellConflict:
                    return $"[Cycle {f.Cycle}] 同時占有競合: {botA}({f.PrimaryLine}行目) と {botB}({f.SecondaryLine}行目) が {f.PrimaryPos} へ同時進入しました。";
                case FailureKind.SwapConflict:
                    return $"[Cycle {f.Cycle}] すれ違い競合: {botA}({f.PrimaryLine}行目) と {botB}({f.SecondaryLine}行目) が {f.PrimaryPos}⇔{f.SecondaryPos} で交差しました。";
                case FailureKind.AlreadyHolding:
                    return $"[Cycle {f.Cycle}] 二重保持: {botA} は既に {ItemName(f.ActualItem)} を持っています（{f.PrimaryLine}行目）。";
                case FailureKind.NothingToGrab:
                    return $"[Cycle {f.Cycle}] 取得失敗: {botA} の足元 {f.PrimaryPos} にアイテムがありません（{f.PrimaryLine}行目）。";
                case FailureKind.NotHolding:
                    return $"[Cycle {f.Cycle}] 配置失敗: {botA} はアイテムを持っていません（{f.PrimaryLine}行目）。";
                case FailureKind.CellOccupied:
                    return $"[Cycle {f.Cycle}] 配置競合: {f.PrimaryPos} には既に {ItemName(f.ExpectedItem)} があり {botA} が {ItemName(f.ActualItem)} を置けません（{f.PrimaryLine}行目）。";
                case FailureKind.WrongOutput:
                    return $"[Cycle {f.Cycle}] 誤納品: {f.PrimaryPos} は {ItemName(f.ExpectedItem)} を要求していますが {botA} が {ItemName(f.ActualItem)} を納品しました（{f.PrimaryLine}行目）。";
                case FailureKind.StepLimitExceeded:
                    return $"[Cycle {f.Cycle}] ステップ制限超過: 上限サイクル内に目標個数を納品できませんでした（ループや SYNC 待ちを確認してください）。";
                default:
                    return $"[Cycle {f.Cycle}] 実行エラーが発生しました。";
            }
        }

        public static string FormatStars(int stars)
        {
            switch (stars)
            {
                case 3: return "★★★";
                case 2: return "★★☆";
                case 1: return "★☆☆";
                default: return "☆☆☆";
            }
        }
    }
}
