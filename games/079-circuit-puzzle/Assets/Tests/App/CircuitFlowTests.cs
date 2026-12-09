using System;
using Game.App;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    public sealed class CircuitFlowTests
    {
        [Test]
        public void FullScreenTransitionsAndTraceCursorWork()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var store = new MemorySaveStore();
            var flow = new CircuitFlow(rules, catalog, store);

            Assert.AreEqual(ScreenId.Title, flow.Screen);
            Assert.IsTrue(flow.Apply(CircuitIntent.OpenHowTo()));
            Assert.AreEqual(ScreenId.HowTo, flow.Screen);
            Assert.IsTrue(flow.Apply(CircuitIntent.StartSelect()));
            Assert.AreEqual(ScreenId.Select, flow.Screen);

            // 未解放の問題 1 は開けない
            Assert.IsFalse(flow.Apply(CircuitIntent.OpenPuzzle(1)));
            Assert.AreEqual(ScreenId.Select, flow.Screen);

            // 問題 0 を開く
            Assert.IsTrue(flow.Apply(CircuitIntent.OpenPuzzle(0)));
            Assert.AreEqual(ScreenId.Bench, flow.Screen);

            // 空の原文では実行・検証できない
            Assert.IsFalse(flow.Apply(CircuitIntent.StepForward()));
            Assert.Greater(flow.DiagnosticCount, 0);

            // 正解を入力してステップ実行・巻き戻し・シーク・自動再生
            Assert.IsTrue(flow.Apply(CircuitIntent.EditSource("mov in0 out")));
            Assert.IsTrue(flow.Apply(CircuitIntent.StepForward()));
            Assert.AreEqual(ScreenId.Trace, flow.Screen);
            Assert.AreEqual(1, flow.TraceCursor);

            // トレース中の編集は拒否
            Assert.IsFalse(flow.Apply(CircuitIntent.EditSource("nop")));

            // 巻き戻し
            Assert.IsTrue(flow.Apply(CircuitIntent.StepBackward(flow.TraceVersion)));
            Assert.AreEqual(0, flow.TraceCursor);

            // 古い TraceVersion の意図は捨てる
            Assert.IsFalse(flow.Apply(CircuitIntent.StepForward(flow.TraceVersion - 1)));
            Assert.AreEqual(0, flow.TraceCursor);

            // シークと自動再生・フォーカス喪失
            Assert.IsTrue(flow.Apply(CircuitIntent.RunToggle(flow.TraceVersion)));
            Assert.IsTrue(flow.IsAutoPlaying);
            flow.Tick(0.5f);
            Assert.Greater(flow.TraceCursor, 0);
            flow.OnFocusLost();
            Assert.IsFalse(flow.IsAutoPlaying);

            Assert.IsTrue(flow.Apply(CircuitIntent.SeekTo(flow.ActiveTrace!.StepCount, flow.TraceVersion)));
            Assert.AreEqual(flow.ActiveTrace.StepCount, flow.TraceCursor);

            // 停止して編集へ戻る
            Assert.IsTrue(flow.Apply(CircuitIntent.StopTrace(flow.TraceVersion)));
            Assert.AreEqual(ScreenId.Bench, flow.Screen);

            // 検証して結果へ
            Assert.IsTrue(flow.Apply(CircuitIntent.VerifyAll()));
            Assert.AreEqual(ScreenId.Result, flow.Screen);
            Assert.IsTrue(flow.LastPassed);
            Assert.IsTrue(flow.Progress.Get(0).Solved);
            Assert.IsTrue(flow.Progress.IsUnlocked(1));

            // 結果画面での実行は拒否
            Assert.IsFalse(flow.Apply(CircuitIntent.RunToggle()));

            // 次の問題へ
            Assert.IsTrue(flow.Apply(CircuitIntent.NextPuzzle()));
            Assert.AreEqual(ScreenId.Bench, flow.Screen);
            Assert.AreEqual(1, flow.CurrentPuzzleIndex);

            // タイトルへ戻る
            Assert.IsTrue(flow.Apply(CircuitIntent.BackToTitle()));
            Assert.AreEqual(ScreenId.Title, flow.Screen);
        }

        [Test]
        public void SameFrameIntentsAfterScreenChangeAreDropped()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var store = new MemorySaveStore();
            var flow = new CircuitFlow(rules, catalog, store);

            flow.Apply(CircuitIntent.StartSelect());
            flow.Apply(CircuitIntent.OpenPuzzle(0));
            flow.Apply(CircuitIntent.EditSource("mov in0 out"));

            // 同一フレームに VerifyAll と BackToSelect が積まれても、VerifyAll で画面が変わった後の意図は捨てる
            flow.Enqueue(CircuitIntent.VerifyAll());
            flow.Enqueue(CircuitIntent.BackToSelect());
            flow.FlushIntents();

            Assert.AreEqual(ScreenId.Result, flow.Screen);
        }

        [Test]
        public void SaveFailureKeepsStateAndRecoversOnRetry()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var store = new MemorySaveStore();
            var flow = new CircuitFlow(rules, catalog, store);

            flow.Apply(CircuitIntent.StartSelect());
            flow.Apply(CircuitIntent.OpenPuzzle(0));
            flow.Apply(CircuitIntent.EditSource("mov in0 out"));

            store.WriteFailure = "disk full";
            Assert.IsFalse(flow.Apply(CircuitIntent.BackToSelect()));
            Assert.AreEqual(ScreenId.Bench, flow.Screen);
            Assert.IsTrue(flow.HasSaveFailure);
            Assert.IsNotEmpty(flow.Notice);

            // 障害復旧後に再保存すると一覧へ遷移できる
            store.WriteFailure = null;
            Assert.IsTrue(flow.Apply(CircuitIntent.RetrySave()));
            Assert.IsFalse(flow.HasSaveFailure);
            Assert.AreEqual(ScreenId.Select, flow.Screen);

            // 破損セーブからの起動は初期状態＋案内
            store.Content = "corrupted";
            var brokenFlow = new CircuitFlow(rules, catalog, store);
            Assert.AreEqual(0, brokenFlow.Progress.SolvedCount);
            Assert.IsNotEmpty(brokenFlow.Notice);
        }

        [Test]
        public void PilotSolvesAllTenPuzzlesWithinLimits()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var store = new MemorySaveStore();
            var flow = new CircuitFlow(rules, catalog, store);

            var report = Pilot.SolveAll(flow);
            Assert.IsTrue(report.CompletedAll, report.FailureReason);
            Assert.AreEqual(10, report.MetricCount);

            var maxInst = 0;
            var maxCaseSteps = 0;
            for (int i = 0; i < report.MetricCount; i++)
            {
                var m = report.GetMetric(i);
                if (m.InstructionCount > maxInst) { maxInst = m.InstructionCount; }
                if (m.MaxCaseSteps > maxCaseSteps) { maxCaseSteps = m.MaxCaseSteps; }
            }

            // 命令数上限 16、ステップ上限 2000 に対して十分な余裕がある
            Assert.LessOrEqual(maxInst, 10);
            Assert.LessOrEqual(maxCaseSteps, 600);
        }

        [Test]
        public void HowToCanOpenAndCloseFromBenchAndTracePreservingState()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var store = new MemorySaveStore();
            var flow = new CircuitFlow(rules, catalog, store);

            flow.Apply(CircuitIntent.StartSelect());
            flow.Apply(CircuitIntent.OpenPuzzle(0));
            flow.Apply(CircuitIntent.EditSource("mov in0 acc\nmov acc out"));

            // 作業台から命令表を開いて閉じると原文のまま作業台に戻る
            Assert.IsTrue(flow.Apply(CircuitIntent.OpenHowTo()));
            Assert.AreEqual(ScreenId.HowTo, flow.Screen);
            Assert.AreEqual(ScreenId.Bench, flow.HowToReturnScreen);
            Assert.IsTrue(flow.Apply(CircuitIntent.CloseHowTo()));
            Assert.AreEqual(ScreenId.Bench, flow.Screen);
            Assert.AreEqual("mov in0 acc\nmov acc out", flow.CurrentSource);

            // トレース中から命令表を開くと自動再生が止まり、閉じるとカーソル位置のまま戻る
            Assert.IsTrue(flow.Apply(CircuitIntent.RunToggle()));
            Assert.IsTrue(flow.IsAutoPlaying);
            Assert.IsTrue(flow.Apply(CircuitIntent.StepForward(flow.TraceVersion)));
            Assert.IsTrue(flow.Apply(CircuitIntent.OpenHowTo()));
            Assert.AreEqual(ScreenId.HowTo, flow.Screen);
            Assert.IsFalse(flow.IsAutoPlaying);
            Assert.IsTrue(flow.Apply(CircuitIntent.CloseHowTo()));
            Assert.AreEqual(ScreenId.Trace, flow.Screen);
            Assert.AreEqual(1, flow.TraceCursor);
        }

        [Test]
        public void HintsRevealProgressivelyAndResetOnNextPuzzle()
        {
            var rules = new CircuitConfig().ToRules();
            var catalog = PuzzleCatalog.CreateDefault();
            var store = new MemorySaveStore();
            var flow = new CircuitFlow(rules, catalog, store);

            // タイトルや一覧からは開けない
            Assert.IsFalse(flow.Apply(CircuitIntent.OpenHint()));

            flow.Apply(CircuitIntent.StartSelect());
            flow.Apply(CircuitIntent.OpenPuzzle(0));
            flow.Apply(CircuitIntent.EditSource("mov in0 out"));
            Assert.AreEqual(0, flow.RevealedHintCount);

            // 初回 OpenHint で自動的にヒント 1 を開示
            Assert.IsTrue(flow.Apply(CircuitIntent.OpenHint()));
            Assert.AreEqual(ScreenId.Hint, flow.Screen);
            Assert.AreEqual(ScreenId.Bench, flow.HintReturnScreen);
            Assert.AreEqual(1, flow.RevealedHintCount);

            // 2 → 3 と段階的に開示し、上限超過は拒否
            Assert.IsTrue(flow.Apply(CircuitIntent.RevealNextHint()));
            Assert.AreEqual(2, flow.RevealedHintCount);
            Assert.IsTrue(flow.Apply(CircuitIntent.RevealNextHint()));
            Assert.AreEqual(3, flow.RevealedHintCount);
            Assert.IsFalse(flow.Apply(CircuitIntent.RevealNextHint()));
            Assert.AreEqual(3, flow.RevealedHintCount);

            // 閉じると原文のまま作業台へ戻り、開示数は保持される
            Assert.IsTrue(flow.Apply(CircuitIntent.CloseHint()));
            Assert.AreEqual(ScreenId.Bench, flow.Screen);
            Assert.AreEqual("mov in0 out", flow.CurrentSource);
            Assert.AreEqual(3, flow.RevealedHintCount);

            // 次の問題を開くと開示数は 0 にリセット
            Assert.IsTrue(flow.Apply(CircuitIntent.VerifyAll()));
            Assert.IsTrue(flow.Apply(CircuitIntent.NextPuzzle()));
            Assert.AreEqual(1, flow.CurrentPuzzleIndex);
            Assert.AreEqual(0, flow.RevealedHintCount);
        }

        [Test]
        public void PlayabilityPassesDefaultAndRejectsBrokenConfig()
        {
            Assert.IsNull(Playability.Verify(new CircuitConfig()));
            Assert.IsNotNull(Playability.Verify(new CircuitConfig { StepLimit = 20 }));
            Assert.IsNotNull(Playability.Verify(new CircuitConfig { MaxInstructions = 4 }));
        }
    }
}
