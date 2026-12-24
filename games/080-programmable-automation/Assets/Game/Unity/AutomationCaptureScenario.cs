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
    public sealed class AutomationCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public async Awaitable RunAsync(CaptureContext capture)
        {
            var game = FindAnyObjectByType<AutomationGame>();
            if (game == null) { throw new InvalidOperationException("AutomationGame が見つかりません。"); }
            SaveIsolation.VerifyCapture(capture, game.FirstStore is MemorySaveStore);

            await capture.WaitUntilAsync(() => game.Hud != null, 10f);

            var store = new MemorySaveStore();
            game.Reinitialize(store);
            capture.Record("seed", EvidenceCapture.Seed.ToString());
            capture.Record("maxCycles", game.Flow.Rules.MaxCycles.ToString());
            capture.Record("maxInstructionsPerBot", game.Flow.Rules.MaxInstructionsPerBot.ToString());

            // 1. タイトル画面
            Ensure(game.Flow.Screen == ScreenId.Title, "01-title: タイトル画面ではありません。");
            await capture.ShootAsync("01-title", "タイトル画面");

            // 2. 遊び方・命令セット
            Ensure(game.Dispatch(AutomationIntent.OpenHowTo()) && game.Flow.Screen == ScreenId.HowTo, "02-howto: 命令表を開けませんでした。");
            await capture.ShootAsync("02-howto", "遊び方・命令セットリファレンス");
            Ensure(game.Dispatch(AutomationIntent.CloseModal()) && game.Flow.Screen == ScreenId.Title, "02-howto: モーダルを閉じられませんでした。");

            // 3. 問題一覧（初期状態）
            Ensure(game.Dispatch(AutomationIntent.OpenSelect()) && game.Flow.Screen == ScreenId.Select, "03-select: 問題一覧へ遷移できませんでした。");
            await capture.ShootAsync("03-select", "問題一覧（初期状態：P01 解放）");

            // 4. P01 作業台（編集中）
            Ensure(game.Dispatch(AutomationIntent.OpenPuzzle(0)) && game.Flow.Screen == ScreenId.Workbench, "04-p01-edit: P01 を開けませんでした。");
            Ensure(game.Dispatch(AutomationIntent.EditSource(0, PuzzleCatalog.Get(0).ReferenceSources[0])), "04-p01-edit: P01 ソース入力失敗。");
            await capture.ShootAsync("04-p01-edit", "P01 基礎搬送（作業台・命令編集中）");

            // P01・P02 をクリアして P03 を解放
            Ensure(game.Dispatch(AutomationIntent.JumpToEnd()) && game.Flow.Screen == ScreenId.Result, "P01 クリア失敗。");
            Ensure(game.Dispatch(AutomationIntent.NextPuzzle()) && game.Flow.CurrentPuzzleIndex == 1, "P02 へ進めませんでした。");
            Ensure(game.Dispatch(AutomationIntent.EditSource(0, PuzzleCatalog.Get(1).ReferenceSources[0])), "P02 ソース入力失敗。");

            // 5. P02 精錬ライン実行中（Processed イベント発生フレームを検索して撮影）
            Ensure(game.Dispatch(AutomationIntent.StepForward()) && game.Flow.ActiveTrace != null, "05-p02-proc: トレース開始失敗。");
            int procFrame = FindEventFrame(game.Flow.ActiveTrace!, CycleEventKind.Processed);
            Ensure(procFrame > 0 && game.Dispatch(AutomationIntent.SeekTo(procFrame)) && game.Flow.TraceCursor == procFrame, "05-p02-proc: 加工イベントフレームへ移動できませんでした。");
            await capture.ShootAsync("05-p02-proc", "P02 精錬ライン（加工機で精錬鉄へ変換中）");

            Ensure(game.Dispatch(AutomationIntent.JumpToEnd()) && game.Flow.Screen == ScreenId.Result, "P02 クリア失敗。");
            Ensure(game.Dispatch(AutomationIntent.NextPuzzle()) && game.Flow.CurrentPuzzleIndex == 2, "P03 へ進めませんでした。");

            // 6. P03 交差レーン：同時占有競合の再現トレース表示
            Ensure(game.Dispatch(AutomationIntent.EditSource(0, "GRAB\nRIGHT\nRIGHT\nRIGHT\nRIGHT\nDROP")), "06-p03-conflict: Bot A 入力失敗。");
            Ensure(game.Dispatch(AutomationIntent.EditSource(1, "GRAB\nDOWN\nDOWN\nDOWN\nDOWN\nDROP")), "06-p03-conflict: Bot B 入力失敗。");
            Ensure(game.Dispatch(AutomationIntent.JumpToEnd()) && game.Flow.IsAtFailureFrame, "06-p03-conflict: 競合停止しませんでした。");
            Ensure(game.Flow.ActiveTrace!.Failure!.Kind == FailureKind.CellConflict, "06-p03-conflict: CellConflict ではありません。");
            await capture.ShootAsync("06-p03-conflict", "P03 交差レーン（同時占有競合の再現トレース・赤枠と失敗理由）");

            // P03・P04 をクリアして P05 へ
            var p03 = PuzzleCatalog.Get(2);
            Ensure(game.Dispatch(AutomationIntent.EditSource(0, p03.ReferenceSources[0])) && game.Dispatch(AutomationIntent.EditSource(1, p03.ReferenceSources[1])), "P03 参照解入力失敗。");
            Ensure(game.Dispatch(AutomationIntent.JumpToEnd()) && game.Flow.Screen == ScreenId.Result, "P03 クリア失敗。");
            Ensure(game.Dispatch(AutomationIntent.NextPuzzle()) && game.Flow.CurrentPuzzleIndex == 3, "P04 へ進めませんでした。");
            var p04 = PuzzleCatalog.Get(3);
            Ensure(game.Dispatch(AutomationIntent.EditSource(0, p04.ReferenceSources[0])) && game.Dispatch(AutomationIntent.EditSource(1, p04.ReferenceSources[1])), "P04 参照解入力失敗。");
            Ensure(game.Dispatch(AutomationIntent.JumpToEnd()) && game.Flow.Screen == ScreenId.Result, "P04 クリア失敗。");
            Ensure(game.Dispatch(AutomationIntent.NextPuzzle()) && game.Flow.CurrentPuzzleIndex == 4, "P05 へ進めませんでした。");

            // 7. P05 同期組立工場（Combined イベント発生フレームを検索して撮影）
            var p05 = PuzzleCatalog.Get(4);
            Ensure(game.Dispatch(AutomationIntent.EditSource(0, p05.ReferenceSources[0])) && game.Dispatch(AutomationIntent.EditSource(1, p05.ReferenceSources[1])), "P05 参照解入力失敗。");
            Ensure(game.Dispatch(AutomationIntent.StepForward()) && game.Flow.ActiveTrace != null, "07-p05-combine: トレース開始失敗。");
            int combFrame = FindEventFrame(game.Flow.ActiveTrace!, CycleEventKind.Combined);
            Ensure(combFrame > 0 && game.Dispatch(AutomationIntent.SeekTo(combFrame)) && game.Flow.TraceCursor == combFrame, "07-p05-combine: 組立イベントフレームへ移動できませんでした。");
            await capture.ShootAsync("07-p05-combine", "P05 同期組立工場（組立機で部品＋コアを完成品へ合成）");

            // 8. P05 クリア結果画面（★3）
            Ensure(game.Dispatch(AutomationIntent.JumpToEnd()) && game.Flow.Screen == ScreenId.Result, "08-result-clear: P05 クリア失敗。");
            Ensure(game.Flow.LastClearedTrace!.Stars == 3, "08-result-clear: ★3 ではありません。");
            await capture.ShootAsync("08-result-clear", "P05 クリア結果画面（速度・手数スコアと ★3 評価）");

            // 9. 全 5 問クリア後の問題一覧
            Ensure(game.Dispatch(AutomationIntent.BackToSelect()) && game.Flow.Screen == ScreenId.Select, "09-select-all-clear: 一覧へ戻れませんでした。");
            Ensure(game.Flow.Progress.AllCleared && game.Flow.Progress.TotalStars == 15, "09-select-all-clear: 全問 ★3 になっていません。");
            await capture.ShootAsync("09-select-all-clear", "全 5 問クリア後の問題一覧（全解放・★15/15）");
        }

        private static int FindEventFrame(ExecutionTrace trace, CycleEventKind kind)
        {
            for (int f = 0; f < trace.Frames.Count; f++)
            {
                var events = trace.Frames[f].Events;
                for (int e = 0; e < events.Count; e++)
                {
                    if (events[e].Kind == kind)
                    {
                        return f;
                    }
                }
            }

            return -1;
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
