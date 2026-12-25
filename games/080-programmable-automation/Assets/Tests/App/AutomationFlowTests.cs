using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class AutomationFlowTests
    {
        private static AutomationFlow CreateFlow(out MemorySaveStore store)
        {
            store = new MemorySaveStore();
            return new AutomationFlow(AutomationConfig.CreateDefault(), store);
        }

        [Test]
        public void PlayabilityVerifiesAllFivePuzzlesAndRejectsInvalidConfig()
        {
            Assert.That(Playability.Verify(AutomationConfig.CreateDefault()), Is.Null);

            var bad = new AutomationConfig { MaxCycles = 5 };
            Assert.That(Playability.Verify(bad), Is.Not.Null);
        }

        [Test]
        public void EnforcesScreenTransitionsAndRejectsPostResultEditing()
        {
            var flow = CreateFlow(out _);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Title));

            // タイトル画面で直接問題を開けない
            Assert.That(flow.Dispatch(AutomationIntent.OpenPuzzle(0)), Is.False);
            Assert.That(flow.Dispatch(AutomationIntent.OpenSelect()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Select));

            // 未解放の P02 は開けない
            Assert.That(flow.Dispatch(AutomationIntent.OpenPuzzle(1)), Is.False);
            Assert.That(flow.Dispatch(AutomationIntent.OpenPuzzle(0)), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Workbench));

            // 参照解でクリア -> Result へ
            var p01 = PuzzleCatalog.Get(0);
            Assert.That(flow.Dispatch(AutomationIntent.EditSource(0, p01.ReferenceSources[0])), Is.True);
            Assert.That(flow.Dispatch(AutomationIntent.JumpToEnd()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Result));

            // 結果画面での不正操作は拒否
            Assert.That(flow.Dispatch(AutomationIntent.EditSource(0, "WAIT")), Is.False);
            Assert.That(flow.Dispatch(AutomationIntent.StepForward()), Is.False);

            // 再挑戦で作業台へ、または次の問題へ進める
            Assert.That(flow.Dispatch(AutomationIntent.NextPuzzle()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Workbench));
            Assert.That(flow.CurrentPuzzleIndex, Is.EqualTo(1));
        }

        [Test]
        public void AutoPlayAndStepNavigationWorkOnPrecomputedTrace()
        {
            var flow = CreateFlow(out _);
            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));

            var p01 = PuzzleCatalog.Get(0);
            flow.Dispatch(AutomationIntent.EditSource(0, p01.ReferenceSources[0]));

            // 1 歩進む -> カーソル 1、戻る -> カーソル 0
            Assert.That(flow.Dispatch(AutomationIntent.StepForward()), Is.True);
            Assert.That(flow.TraceCursor, Is.EqualTo(1));
            Assert.That(flow.Dispatch(AutomationIntent.StepBackward()), Is.True);
            Assert.That(flow.TraceCursor, Is.EqualTo(0));
            Assert.That(flow.Dispatch(AutomationIntent.StepBackward()), Is.False);

            // 自動再生で完了まで進める
            Assert.That(flow.Dispatch(AutomationIntent.RunAuto()), Is.True);
            Assert.That(flow.IsPlaying, Is.True);
            Assert.That(flow.Dispatch(AutomationIntent.CycleSpeed()), Is.True);
            Assert.That(flow.SpeedMultiplier, Is.EqualTo(2));

            for (int i = 0; i < 60 && flow.Screen == ScreenId.Workbench; i++)
            {
                flow.Update(0.5f, 4f);
            }

            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Result));
            Assert.That(flow.LastClearedTrace!.Succeeded, Is.True);
        }

        [Test]
        public void FailureTraceStaysOnWorkbenchAndFormatsReason()
        {
            var flow = CreateFlow(out _);
            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));

            // 盤外移動で失敗
            flow.Dispatch(AutomationIntent.AppendOp(0, OpCode.Left));
            Assert.That(flow.Dispatch(AutomationIntent.JumpToEnd()), Is.True);

            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Workbench));
            Assert.That(flow.IsAtFailureFrame, Is.True);
            Assert.That(flow.ActiveTrace!.Failure!.Kind, Is.EqualTo(FailureKind.OutOfBounds));

            var msg = Texts.FormatFailure(flow.CurrentPuzzle, flow.ActiveTrace.Failure);
            Assert.That(msg, Does.Contain("盤外移動"));
            Assert.That(msg, Does.Contain("Cycle 1"));
        }

        [Test]
        public void ParseErrorsPreventTraceExecution()
        {
            var flow = CreateFlow(out _);
            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));
            flow.Dispatch(AutomationIntent.EditSource(0, "BAD_OP"));

            Assert.That(flow.Dispatch(AutomationIntent.RunAuto()), Is.False);
            Assert.That(flow.ActiveTrace, Is.Null);
            Assert.That(flow.Diagnostics.Count, Is.EqualTo(1));
        }

        [Test]
        public void ModalsPreserveWorkbenchStateAndTraceCursor()
        {
            var flow = CreateFlow(out _);
            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));
            flow.Dispatch(AutomationIntent.EditSource(0, PuzzleCatalog.Get(0).ReferenceSources[0]));
            flow.Dispatch(AutomationIntent.StepForward());
            flow.Dispatch(AutomationIntent.StepForward());
            Assert.That(flow.TraceCursor, Is.EqualTo(2));

            // HowTo を開いて閉じる
            Assert.That(flow.Dispatch(AutomationIntent.OpenHowTo()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.HowTo));
            Assert.That(flow.Dispatch(AutomationIntent.CloseModal()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Workbench));
            Assert.That(flow.TraceCursor, Is.EqualTo(2));

            // Hint を開いて段階開示して閉じる
            Assert.That(flow.Dispatch(AutomationIntent.OpenHint()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Hint));
            Assert.That(flow.RevealedHintCount, Is.EqualTo(1));
            Assert.That(flow.Dispatch(AutomationIntent.RevealNextHint()), Is.True);
            Assert.That(flow.RevealedHintCount, Is.EqualTo(2));
            Assert.That(flow.Dispatch(AutomationIntent.CloseModal()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Workbench));
            Assert.That(flow.TraceCursor, Is.EqualTo(2));
        }

        [Test]
        public void LoadFailedRequiresRecoveryOnTitleScreen()
        {
            var store = new MemorySaveStore { Content = "corrupted-save-data\n" };
            var flow = new AutomationFlow(AutomationConfig.CreateDefault(), store);

            Assert.That(flow.SaveLoadFailed, Is.True);
            Assert.That(flow.Dispatch(AutomationIntent.OpenSelect()), Is.False);
            Assert.That(flow.Dispatch(AutomationIntent.OpenHowTo()), Is.False);

            // 初期化を選んだだけでは消さず、確認で決めると初期状態を保存して復旧する
            Assert.That(flow.Dispatch(AutomationIntent.RecoverResetSave()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.SaveConfirm));
            Assert.That(flow.SaveLoadFailed, Is.True);
            Assert.That(store.Content, Is.EqualTo("corrupted-save-data\n"));
            while (!flow.CanDecideSave) { flow.Update(0.1f, 1f); }
            Assert.That(flow.Dispatch(AutomationIntent.ReplaceSave(flow.SaveConfirmVersion)), Is.True);
            Assert.That(flow.SaveLoadFailed, Is.False);
            Assert.That(store.Content, Is.EqualTo(new AutomationProgress().Serialize(flow.Rules)));
            Assert.That(flow.Dispatch(AutomationIntent.OpenSelect()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Select));
        }

        [Test]
        public void AppendOpInsertsAtCursorPositionAndReplacesSelection()
        {
            var flow = CreateFlow(out _);
            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));
            flow.Dispatch(AutomationIntent.EditSource(0, "GRAB\nRIGHT"));

            // 2 行目先頭 (index 5) に UP を挿入 -> "GRAB\nUP\nRIGHT", cursor = 8
            Assert.That(flow.Dispatch(AutomationIntent.AppendOp(0, OpCode.Up, 5, 5)), Is.True);
            Assert.That(flow.WorkingSources[0], Is.EqualTo("GRAB\nUP\nRIGHT"));
            Assert.That(flow.ConsumeInsertedCursor(), Is.EqualTo(8));
            // 消費後は -1 を返す（P2-1）
            Assert.That(flow.ConsumeInsertedCursor(), Is.EqualTo(-1));

            // 先頭 (index 0) に WAIT を挿入 -> "WAIT\nGRAB\nUP\nRIGHT", cursor = 5
            Assert.That(flow.Dispatch(AutomationIntent.AppendOp(0, OpCode.Wait, 0, 0)), Is.True);
            Assert.That(flow.WorkingSources[0], Is.EqualTo("WAIT\nGRAB\nUP\nRIGHT"));
            Assert.That(flow.ConsumeInsertedCursor(), Is.EqualTo(5));

            // "UP" (10..12) を選択して LEFT で置換 -> "WAIT\nGRAB\nLEFT\nRIGHT"
            Assert.That(flow.Dispatch(AutomationIntent.AppendOp(0, OpCode.Left, 10, 12)), Is.True);
            Assert.That(flow.WorkingSources[0], Is.EqualTo("WAIT\nGRAB\nLEFT\nRIGHT"));
        }

        [Test]
        public void RejectsSourceOverMaxLengthAndPreservesSaveCompatibility()
        {
            var config = new AutomationConfig { MaxCycles = 120, MaxInstructionsPerBot = 64, MaxSourceLength = 64 };
            var store = new MemorySaveStore();
            var flow = new AutomationFlow(config, store);
            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));

            // 上限ちょうど (64 文字) は受理され、保存・復元できる
            var exact = new string('W', 64);
            Assert.That(flow.Dispatch(AutomationIntent.EditSource(0, exact)), Is.True);
            Assert.That(flow.Dispatch(AutomationIntent.BackToSelect()), Is.True);

            var reloaded = new AutomationFlow(config, store);
            Assert.That(reloaded.SaveLoadFailed, Is.False);
            Assert.That(reloaded.Progress.Entries[0].DraftSources[0], Is.EqualTo(exact));

            // 上限 + 1 の EditSource とパレット挿入超過は拒否され、既存原文を維持する
            reloaded.Dispatch(AutomationIntent.OpenSelect());
            reloaded.Dispatch(AutomationIntent.OpenPuzzle(0));
            Assert.That(reloaded.Dispatch(AutomationIntent.EditSource(0, new string('W', 65))), Is.False);
            Assert.That(reloaded.WorkingSources[0], Is.EqualTo(exact));
            Assert.That(reloaded.Dispatch(AutomationIntent.AppendOp(0, OpCode.Wait)), Is.False);
            Assert.That(reloaded.WorkingSources[0], Is.EqualTo(exact));
        }

        [Test]
        public void LoadFailedBlocksRetrySaveAndPreservesCorruptedDataUntilReset()
        {
            const string raw = "corrupted-save-data\n";
            var store = new MemorySaveStore { Content = raw };
            var flow = new AutomationFlow(AutomationConfig.CreateDefault(), store);

            Assert.That(flow.SaveLoadFailed, Is.True);
            Assert.That(flow.Dispatch(AutomationIntent.RetrySave()), Is.False);
            Assert.That(flow.Dispatch(AutomationIntent.OpenSelect()), Is.False);
            Assert.That(store.Writes, Is.EqualTo(0));
            Assert.That(store.Content, Is.EqualTo(raw));
        }

        [Test]
        public void WorkbenchWriteFailureStaysOnWorkbenchUntilRetrySaveSucceeds()
        {
            var flow = CreateFlow(out var store);
            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));
            flow.Dispatch(AutomationIntent.EditSource(0, "WAIT"));

            store.WriteFailure = "io error";
            Assert.That(flow.Dispatch(AutomationIntent.BackToSelect()), Is.False);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Workbench));
            Assert.That(flow.SaveWriteFailed, Is.True);

            store.WriteFailure = null;
            Assert.That(flow.Dispatch(AutomationIntent.RetrySave()), Is.True);
            Assert.That(flow.SaveWriteFailed, Is.False);
            Assert.That(flow.Dispatch(AutomationIntent.BackToSelect()), Is.True);
            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Select));
        }

        [Test]
        public void NonFiniteTimeAndFocusLossHandleAutoPlaySafely()
        {
            var flow = CreateFlow(out _);
            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));
            flow.Dispatch(AutomationIntent.EditSource(0, PuzzleCatalog.Get(0).ReferenceSources[0]));
            flow.Dispatch(AutomationIntent.RunAuto());

            Assert.That(flow.Update(float.NaN, 4f), Is.False);
            Assert.That(flow.Update(float.PositiveInfinity, 4f), Is.False);
            Assert.That(flow.Update(0.5f, float.NaN), Is.False);
            Assert.That(flow.TraceCursor, Is.EqualTo(0));

            // 正常更新で進み、フォーカス喪失で自動再生が止まる
            Assert.That(flow.Update(0.5f, 4f), Is.True);
            int cursorBeforeLoss = flow.TraceCursor;
            Assert.That(cursorBeforeLoss, Is.GreaterThan(0));
            flow.OnFocusLost();
            Assert.That(flow.IsPlaying, Is.False);
            Assert.That(flow.TraceCursor, Is.EqualTo(cursorBeforeLoss));
        }

        [Test]
        public void WriteFailureSetsFlagAndRetrySaveRecovers()
        {
            var flow = CreateFlow(out var store);
            store.WriteFailure = "disk full";

            flow.Dispatch(AutomationIntent.OpenSelect());
            flow.Dispatch(AutomationIntent.OpenPuzzle(0));
            flow.Dispatch(AutomationIntent.EditSource(0, PuzzleCatalog.Get(0).ReferenceSources[0]));
            flow.Dispatch(AutomationIntent.JumpToEnd());

            Assert.That(flow.Screen, Is.EqualTo(ScreenId.Result));
            Assert.That(flow.SaveWriteFailed, Is.True);

            store.WriteFailure = null;
            Assert.That(flow.Dispatch(AutomationIntent.RetrySave()), Is.True);
            Assert.That(flow.SaveWriteFailed, Is.False);
            Assert.That(store.Writes, Is.GreaterThan(0));
        }
    }
}
