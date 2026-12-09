#nullable enable
using System.Collections;
using System.Diagnostics;
using Game.App;
using Game.Core;
using Game.Unity;
using NUnit.Framework;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Unity.Tests
{
    public sealed class AutomationSceneTests
    {
        private TestKeyboard? _keyboard;

        [TearDown]
        public void TearDown()
        {
            _keyboard?.Dispose();
            _keyboard = null;
        }

        private IEnumerator LoadAutomationScene(System.Action<AutomationGame> onLoaded)
        {
            var op = SceneManager.LoadSceneAsync("Automation", LoadSceneMode.Single);
            Assert.That(op, Is.Not.Null);
            while (!op!.isDone)
            {
                yield return null;
            }

            var game = Object.FindAnyObjectByType<AutomationGame>();
            Assert.That(game, Is.Not.Null, "AutomationGame がシーンにありません。");

            float elapsed = 0f;
            while (game!.Hud == null && elapsed < 5f)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            Assert.That(game.Hud, Is.Not.Null, "AutomationHud が初期化されませんでした。");
            Assert.That(game.Stage, Is.Not.Null, "AutomationStage がシーンにありません。");
            game.Reinitialize(new MemorySaveStore());
            onLoaded(game);
        }

        [UnityTest]
        public IEnumerator KeyboardEnterOpensSelectFromTitle()
        {
            AutomationGame? game = null;
            yield return LoadAutomationScene(g => game = g);

            Assert.That(game!.Flow.Screen, Is.EqualTo(ScreenId.Title));
            _keyboard = new TestKeyboard();
            yield return _keyboard.Tap(Key.Enter);

            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenId.Select));
        }

        [UnityTest]
        public IEnumerator PilotSolvesAllFivePuzzlesInLiveScene()
        {
            AutomationGame? game = null;
            yield return LoadAutomationScene(g => game = g);

            var report = Pilot.SolveAll(game!.Flow);
            Assert.That(report.CompletedAll, Is.True, report.Failure);
            Assert.That(report.TotalStars, Is.EqualTo(PuzzleCatalog.Count * 3));
            game.RenderAll();
            yield return null;

            Assert.That(game.Flow.Screen, Is.EqualTo(ScreenId.Select));
            Assert.That(game.Flow.Progress.AllCleared, Is.True);
        }

        [UnityTest]
        public IEnumerator ConflictHighlightsStageAndClearsOnStopTrace()
        {
            AutomationGame? game = null;
            yield return LoadAutomationScene(g => game = g);

            // P01・P02 クリアして P03 を開く
            Assert.That(Pilot.SolveAll(game!.Flow).CompletedAll, Is.True);
            Assert.That(game.Dispatch(AutomationIntent.OpenPuzzle(2)), Is.True);
            Assert.That(game.Dispatch(AutomationIntent.EditSource(0, "GRAB\nRIGHT\nRIGHT\nRIGHT\nRIGHT\nDROP")), Is.True);
            Assert.That(game.Dispatch(AutomationIntent.EditSource(1, "GRAB\nDOWN\nDOWN\nDOWN\nDOWN\nDROP")), Is.True);
            Assert.That(game.Dispatch(AutomationIntent.JumpToEnd()), Is.True);
            yield return null;

            Assert.That(game.Flow.IsAtFailureFrame, Is.True);
            Assert.That(game.Stage!.ConflictHighlighted, Is.True);
            Assert.That(game.Stage.ActiveBotCount, Is.EqualTo(2));

            Assert.That(game.Dispatch(AutomationIntent.StopTrace()), Is.True);
            yield return null;
            Assert.That(game.Stage.ConflictHighlighted, Is.False);
        }

        [UnityTest]
        public IEnumerator PaletteButtonsAppendSequentiallyAcrossFrames()
        {
            AutomationGame? game = null;
            yield return LoadAutomationScene(g => game = g);

            Assert.That(game!.Dispatch(AutomationIntent.OpenSelect()), Is.True);
            Assert.That(game.Dispatch(AutomationIntent.OpenPuzzle(0)), Is.True);
            yield return null;

            game.Hud!.InvokePaletteOp(OpCode.Grab);
            yield return null;
            yield return null;
            game.Hud.InvokePaletteOp(OpCode.Right);
            yield return null;
            yield return null;
            game.Hud.InvokePaletteOp(OpCode.Drop);
            yield return null;

            Assert.That(game.Flow.WorkingSources[0], Is.EqualTo("GRAB\nRIGHT\nDROP"));
        }

        [UnityTest]
        public IEnumerator FocusRestoreSuppressesClicksUntilNextFreshPointerDown()
        {
            AutomationGame? game = null;
            yield return LoadAutomationScene(g => game = g);

            Assert.That(game!.CanAcceptClick(), Is.True);

            // フォーカス喪失 -> 復帰直後は無条件に抑止
            game.NotifyFocusForTest(false);
            Assert.That(game.CanAcceptClick(), Is.False);
            game.NotifyFocusForTest(true);
            Assert.That(game.CanAcceptClick(), Is.False);

            // 復帰フレーム内の押下では解除されない
            game.NotifyPointerDownForTest();
            Assert.That(game.CanAcceptClick(), Is.False);

            // 次フレームに進んでも新しい押下が来るまでは抑止継続（復帰クリックの解放による誤発火を防止）
            yield return null;
            Assert.That(game.CanAcceptClick(), Is.False);

            // 次フレーム以降の新しい押下で初めて解除される
            game.NotifyPointerDownForTest();
            Assert.That(game.CanAcceptClick(), Is.True);
        }

        [UnityTest]
        public IEnumerator RendersEveryFrameOfP05WithinPerformanceBudget()
        {
            AutomationGame? game = null;
            yield return LoadAutomationScene(g => game = g);

            Assert.That(Pilot.SolveAll(game!.Flow).CompletedAll, Is.True);
            Assert.That(game.Dispatch(AutomationIntent.OpenPuzzle(4)), Is.True);
            var p05 = PuzzleCatalog.Get(4);
            Assert.That(game.Dispatch(AutomationIntent.EditSource(0, p05.ReferenceSources[0])), Is.True);
            Assert.That(game.Dispatch(AutomationIntent.EditSource(1, p05.ReferenceSources[1])), Is.True);
            Assert.That(game.Dispatch(AutomationIntent.StepForward()), Is.True);

            var trace = game.Flow.ActiveTrace!;
            var sw = new Stopwatch();
            double maxMs = 0.0;
            for (int f = 0; f < trace.Frames.Count - 1; f++)
            {
                sw.Restart();
                game.Dispatch(AutomationIntent.SeekTo(f));
                sw.Stop();
                if (sw.Elapsed.TotalMilliseconds > maxMs)
                {
                    maxMs = sw.Elapsed.TotalMilliseconds;
                }
            }

            yield return null;
            Assert.That(maxMs, Is.LessThan(50.0), $"描画/更新 1 フレームが 50ms を超過: {maxMs:F2} ms");
            UnityEngine.Debug.Log($"[AutomationSceneTests] P05 全 {trace.Frames.Count} フレーム描画最大: {maxMs:F3} ms");
        }
    }
}
