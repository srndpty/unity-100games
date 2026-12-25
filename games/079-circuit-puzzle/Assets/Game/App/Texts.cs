using System.Text;
using Game.Core;

namespace Game.App
{
    public static class Texts
    {
        public const string GameTitle = "TINY-16 回路設計工房";
        public const string GameSubtitle = "単一チップ・アセンブリパズル";

        private const int MaxReasonLength = 160;

        /// <summary>OS の理由にはファイルのパスが入って長くなるので、画面に収まる長さで切る。</summary>
        public static string Shorten(string reason) =>
            reason.Length <= MaxReasonLength ? reason : reason.Substring(0, MaxReasonLength) + "…";

        public static string SaveConfirmTitle(CircuitFlow flow) =>
            flow.FoundProgress != null ? "別のセーブが見つかりました" : "既存のセーブを捨てますか？";

        public static string SaveConfirmBody(CircuitFlow flow)
        {
            if (flow.FoundProgress != null)
            {
                return $"残せるのは、どちらか一方だけです。\n\n" +
                    $"見つかったセーブ：クリア {flow.FoundProgress.SolvedCount} / {flow.Catalog.Count} 問\n" +
                    $"今の進行：クリア {flow.Progress.SolvedCount} / {flow.Catalog.Count} 問\n\n" +
                    "選ばなかったほうの、クリア・最良の解・下書きは元に戻せません。";
            }

            return $"理由：{Shorten(flow.ExistingReason)}\n\n" +
                (flow.ExistingSave == SaveText.ExistingSave.Vanished
                    ? "保存すると、同じ場所に新しいセーブを作ります。"
                    : "上書きすると、このセーブの内容は元に戻せません。");
        }

        public static string ReplaceSaveLabel(CircuitFlow flow) =>
            flow.HasUnsavedWork ? "今の進行で上書きする" : "初期状態で作り直す";

        public static string FormatDiagnostic(Diagnostic d) =>
            $"行 {d.Line} 列 {d.Column}: {d.Message}";

        public static string FormatHalt(MachineState state)
        {
            switch (state.Halt)
            {
                case HaltReason.None:
                    return "実行中";
                case HaltReason.Passed:
                    return $"合格（{state.Cycles} サイクル）";
                case HaltReason.OutputMismatch:
                    return $"不合格：{state.OutputCount} 個目の出力が違う（期待 {state.ExpectedValue}・実際 {state.ActualValue}）";
                case HaltReason.InputExhausted:
                    return $"不合格：入力切れ（行 {state.FaultLine}）";
                case HaltReason.StepLimit:
                    return $"不合格：ステップ上限に到達（無限ループの疑い・{state.Cycles} サイクル）";
                case HaltReason.InvalidInstruction:
                    return $"不合格：無効命令（行 {state.FaultLine}）";
                default:
                    return "停止";
            }
        }

        public static string BuildInstructionReference(CircuitRules rules)
        {
            var sb = new StringBuilder();
            sb.AppendLine("【機械仕様】");
            sb.AppendLine("・レジスタ：acc（演算・分岐対象）, dat（退避用）。初期値 0、値域 -999〜999（飽和）。");
            sb.AppendLine("・ポート：in0, in1（読むと 1 つ消費）, out（書くたびに 1 つ出力）。");
            sb.AppendLine($"・最大 {rules.MaxInstructions} 命令／ステップ上限 {rules.StepLimit}。末尾の命令の次は先頭（PC=0）に戻る。コメントは # 以降。");
            sb.AppendLine();
            sb.AppendLine("【命令セット】");
            sb.AppendLine("  mov S D   : D <- S（D は acc / dat / out）");
            sb.AppendLine("  add S     : acc <- acc + S（飽和）");
            sb.AppendLine("  sub S     : acc <- acc - S（飽和）");
            sb.AppendLine("  mul S     : acc <- acc * S（飽和）");
            sb.AppendLine("  neg       : acc <- -acc");
            sb.AppendLine("  swp       : acc と dat を交換");
            sb.AppendLine("  jmp L     : ラベル L へ分岐");
            sb.AppendLine("  jez/jnz/jgz/jlz L : acc が 0 / ≠0 / >0 / <0 なら L へ");
            sb.AppendLine("  nop       : 何もしない");
            sb.AppendLine();
            sb.AppendLine("【操作】");
            sb.AppendLine("  F1: 命令表を開く・閉じる / F2: ヒントを見る（3 段階）");
            sb.AppendLine("  F5: 実行（自動再生） / F10: 1ステップ進む / F9: 1ステップ戻る");
            sb.AppendLine("  F6: 3ケース検証 / ←→・Home・End: トレース移動 / Esc: 停止・戻る");
            return sb.ToString();
        }
    }
}
