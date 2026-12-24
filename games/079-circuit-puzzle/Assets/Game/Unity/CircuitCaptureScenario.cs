#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 証跡撮影台本。MemorySaveStore で決定論的に進行し、全 9 場面の成立を検証してから撮影する。
    /// </summary>
    public sealed class CircuitCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<CircuitGame>();
            if (game == null) { throw new InvalidOperationException("CircuitGame が見つかりません。"); }
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);

            await capture.WaitUntilAsync(() => game.Hud != null, 10f);

            var store = new MemorySaveStore();
            game.Reinitialize(store);
            capture.Record("seed", EvidenceCapture.Seed.ToString());
            capture.Record("stepLimit", game.Flow.Rules.StepLimit.ToString());
            capture.Record("maxInstructions", game.Flow.Rules.MaxInstructions.ToString());

            // 1. タイトル画面
            Ensure(game.Flow.Screen == ScreenId.Title, "01-title: タイトル画面ではありません。");
            await capture.ShootAsync("01-title", "タイトル画面");

            // 2. 遊び方・命令表
            Ensure(game.Dispatch(CircuitIntent.OpenHowTo()) && game.Flow.Screen == ScreenId.HowTo, "02-howto: 遊び方画面へ遷移できませんでした。");
            await capture.ShootAsync("02-howto", "遊び方・命令セットリファレンス");

            // 3. 問題一覧（初期状態：P01 のみ解放）
            Ensure(game.Dispatch(CircuitIntent.StartSelect()) && game.Flow.Screen == ScreenId.Select, "03-select: 問題一覧へ遷移できませんでした。");
            await capture.ShootAsync("03-select", "問題一覧（初期状態）");

            // 4. 作業台（構文エラー表示）
            Ensure(game.Dispatch(CircuitIntent.OpenPuzzle(0)) && game.Flow.Screen == ScreenId.Bench, "04-bench-error: P01 を開けませんでした。");
            Ensure(game.Dispatch(CircuitIntent.EditSource("mov out acc\njmp unknown_label")), "04-bench-error: エラー原文を入力できませんでした。");
            Ensure(!game.Dispatch(CircuitIntent.StepForward()) && game.Flow.DiagnosticCount >= 2, "04-bench-error: 構文エラーが検出されませんでした。");
            await capture.ShootAsync("04-bench-error", "作業台（アセンブラの行番号付きエラー表示）");

            // 5. トレース（ステップ実行中・レジスタと行ハイライト）
            Ensure(game.Dispatch(CircuitIntent.EditSource("mov in0 acc\nmov acc out")), "05-trace-step: 正解原文を入力できませんでした。");
            Ensure(game.Dispatch(CircuitIntent.StepForward()) && game.Flow.Screen == ScreenId.Trace, "05-trace-step: トレース開始失敗。");
            Ensure(game.Dispatch(CircuitIntent.StepForward(game.Flow.TraceVersion)), "05-trace-step: 2 ステップ目失敗。");
            Ensure(game.Dispatch(CircuitIntent.StepForward(game.Flow.TraceVersion)), "05-trace-step: 3 ステップ目失敗。");
            Ensure(game.Flow.TraceCursor == 3, "05-trace-step: カーソルが 3 になっていません。");
            await capture.ShootAsync("05-trace-step", "トレース（ステップ実行中・現在行強調とレジスタ表示）");

            // 6. 出力不一致で停止した履歴
            Ensure(game.Dispatch(CircuitIntent.StopTrace(game.Flow.TraceVersion)), "06-trace-mismatch: 編集へ戻れませんでした。");
            Ensure(game.Dispatch(CircuitIntent.EditSource("mov in0 acc\nadd 1\nmov acc out")), "06-trace-mismatch: 不一致コード入力失敗。");
            Ensure(game.Dispatch(CircuitIntent.StepForward()), "06-trace-mismatch: トレース開始失敗。");
            Ensure(game.Dispatch(CircuitIntent.SeekTo(int.MaxValue, game.Flow.TraceVersion)), "06-trace-mismatch: 末尾移動失敗。");
            Ensure(game.Flow.CurrentTraceState.Halt == HaltReason.OutputMismatch, "06-trace-mismatch: 出力不一致で停止していません。");
            await capture.ShootAsync("06-trace-mismatch", "トレース（出力不一致による停止）");

            // 7. 無限ループによるステップ上限停止
            Ensure(game.Dispatch(CircuitIntent.StopTrace(game.Flow.TraceVersion)), "07-trace-loop: 編集へ戻れませんでした。");
            Ensure(game.Dispatch(CircuitIntent.EditSource("loop:\njmp loop")), "07-trace-loop: 無限ループ入力失敗。");
            Ensure(game.Dispatch(CircuitIntent.StepForward()), "07-trace-loop: トレース開始失敗。");
            Ensure(game.Dispatch(CircuitIntent.SeekTo(int.MaxValue, game.Flow.TraceVersion)), "07-trace-loop: 末尾移動失敗。");
            Ensure(game.Flow.CurrentTraceState.Halt == HaltReason.StepLimit, "07-trace-loop: ステップ上限で停止していません。");
            await capture.ShootAsync("07-trace-loop", "トレース（最大ステップ数で無限ループ検出）");

            // 8. 検証合格の結果画面
            Ensure(game.Dispatch(CircuitIntent.StopTrace(game.Flow.TraceVersion)), "08-result-pass: 編集へ戻れませんでした。");
            Ensure(game.Dispatch(CircuitIntent.EditSource(game.Flow.CurrentPuzzle.ReferenceSource)), "08-result-pass: 参照解入力失敗。");
            Ensure(game.Dispatch(CircuitIntent.VerifyAll()) && game.Flow.Screen == ScreenId.Result && game.Flow.LastPassed, "08-result-pass: 検証合格しませんでした。");
            await capture.ShootAsync("08-result-pass", "結果画面（3ケース全合格・サイクル数と命令数）");

            // 9. 全 10 問クリア後の問題一覧
            Ensure(game.Dispatch(CircuitIntent.BackToSelect()), "09-select-progress: 一覧へ戻れませんでした。");
            var report = Pilot.SolveAll(game.Flow);
            Ensure(report.CompletedAll && game.Flow.Progress.AllSolved, "09-select-progress: 全 10 問の完走に失敗しました。");
            game.RenderAll();
            Ensure(game.Flow.Screen == ScreenId.Select, "09-select-progress: 一覧画面ではありません。");
            await capture.ShootAsync("09-select-progress", "全 10 問クリア後の問題一覧（全解放・最良スコア）");
        }

        private static void Ensure(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
