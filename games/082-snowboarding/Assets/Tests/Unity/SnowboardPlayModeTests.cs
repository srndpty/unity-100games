#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Game.App;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace Game.Unity.Tests
{
    public sealed class SnowboardPlayModeTests
    {
        private TestKeyboard? _keyboard;

        [SetUp]
        public void SetUp()
        {
            _keyboard = new TestKeyboard();
        }

        [TearDown]
        public void TearDown()
        {
            _keyboard?.Dispose();
            _keyboard = null;
        }

        [UnityTest]
        public IEnumerator SceneLoads_TitleIsShown_AndEnterStartsSliding()
        {
            yield return LoadMainScene();
            var game = Object.FindAnyObjectByType<SnowboardGame>();
            Assert.IsNotNull(game);
            Assert.IsNotNull(game!.Flow);
            Assert.IsNotNull(game.Hud);
            Assert.AreEqual(AppScreen.Title, game.Flow!.Screen);
            Assert.IsTrue(game.Hud!.IsOverlayVisible);

            // Enter でプレイ開始
            yield return _keyboard!.Tap(Key.Enter);
            Assert.AreEqual(AppScreen.Playing, game.Flow.Screen);
            Assert.IsFalse(game.Hud.IsOverlayVisible);

            // 実時間で数 Tick 滑走して Z 座標が増えることを確認
            var deadline = Time.realtimeSinceStartupAsDouble + 1.0;
            while (game.Flow.Run.Position.Z <= 0 && Time.realtimeSinceStartupAsDouble < deadline)
            {
                yield return null;
            }

            Assert.Greater(game.Flow.Run.Position.Z, 0, "プレイ開始後に斜面を下っていること。");
        }

        [UnityTest]
        public IEnumerator StagePrefab_MatchesRules_InRealScene()
        {
            yield return LoadMainScene();
            var game = Object.FindAnyObjectByType<SnowboardGame>();
            Assert.IsNotNull(game);
            Assert.IsNotNull(game!.Stage);
            Assert.IsNotNull(game.Flow);

            var mismatch = game.Stage!.FindMismatch(game.Flow!.Rules);
            Assert.IsNull(mismatch, mismatch ?? string.Empty);

            // 変更した設定（古い地形メッシュ相当）では不一致を検出してビルド拒否できること
            var altered = new SnowboardConfig { CourseLengthMeters = 500 }.BuildRules();
            var alteredMismatch = game.Stage.FindMismatch(altered);
            Assert.IsNotNull(alteredMismatch, "設定が変化した古い地形メッシュを不一致として検出すること。");
        }

        [UnityTest]
        public IEnumerator Pilot_CompletesCourse_SyncsVisuals_AndMeasuresPerformance()
        {
            yield return LoadMainScene();
            var game = Object.FindAnyObjectByType<SnowboardGame>();
            Assert.IsNotNull(game);
            game!.ExternalDriverActive = true;

            var flow = game.Flow!;
            flow.StartRun(82001u);
            var pilot = new SnowboardPilot(PilotMode.CleanTrickRun);

            var timingsMs = new List<double>(2000);
            var sw = new Stopwatch();
            var maxTicks = flow.Rules.TimeLimitTicks + 10;

            for (var i = 0; i < maxTicks && flow.Screen == AppScreen.Playing; i++)
            {
                var cmd = pilot.Decide(flow.Run);
                sw.Restart();
                game.StepControlled(cmd);
                sw.Stop();
                timingsMs.Add(sw.Elapsed.TotalMilliseconds);

                // ライダー 3D 位置と Core 位置の一致を照合
                var expectedPos = SnowboardStageView.ToWorld(flow.Run.Position);
                var actualPos = game.Stage!.RiderRoot!.position;
                Assert.LessOrEqual(Vector3.Distance(expectedPos, actualPos), 0.001f);
            }

            Assert.AreEqual(AppScreen.Finished, flow.Screen);
            Assert.AreEqual(RunOutcome.Completed, flow.Run.Outcome);
            Assert.AreEqual(0, flow.Run.CrashCount);
            Assert.GreaterOrEqual(flow.Run.StarRating, 2);

            timingsMs.Sort();
            var p50 = timingsMs[timingsMs.Count / 2];
            var p95 = timingsMs[(int)(timingsMs.Count * 0.95)];
            Debug.Log($"[SnowboardPerf] Ticks={timingsMs.Count} p50={p50:0.000}ms p95={p95:0.000}ms Score={flow.Run.TotalScore} Hash=0x{flow.Run.ComputeHash():X8}");
            Assert.Less(p95, 16.0, "1 Tick + 描画同期の p95 が 16ms 未満であること。");
        }

        [UnityTest]
        public IEnumerator ReturnToTitle_ResetsVisualsToInitialState()
        {
            yield return LoadMainScene();
            var game = Object.FindAnyObjectByType<SnowboardGame>();
            Assert.IsNotNull(game);
            game!.ExternalDriverActive = true;

            var initialRiderPos = game.Stage!.RiderRoot!.position;
            var initialTitle = game.Hud!.OverlayTitleText;

            var flow = game.Flow!;
            flow.StartRun(82002u);
            for (var i = 0; i < 60; i++)
            {
                game.StepControlled(RiderCommand.None);
            }

            Assert.Greater(game.Stage.RiderRoot.position.z, initialRiderPos.z + 1f);

            flow.ReturnToTitle();
            game.SyncVisualsNow();

            Assert.AreEqual(AppScreen.Title, flow.Screen);
            Assert.IsTrue(game.Hud.IsOverlayVisible);
            Assert.AreEqual(initialTitle, game.Hud.OverlayTitleText);
            Assert.LessOrEqual(Vector3.Distance(initialRiderPos, game.Stage.RiderRoot.position), 0.001f);
        }

        private static IEnumerator LoadMainScene()
        {
            var op = SceneManager.LoadSceneAsync("SlopeLine", LoadSceneMode.Single);
            Assert.IsNotNull(op);
            while (!op!.isDone)
            {
                yield return null;
            }

            var game = Object.FindAnyObjectByType<SnowboardGame>();
            Assert.IsNotNull(game);
            var waited = 0;
            while (!game!.IsHudReady && waited < 60)
            {
                waited++;
                yield return null;
            }

            Assert.IsTrue(game.IsHudReady, "HUD が初期化されること。");
        }

        [UnityTest]
        public IEnumerator JumpOnNextFrameCannotRestart([Values(Key.Space, Key.Enter, Key.None)] Key retry)
        {
            yield return LoadMainScene();
            var game = Object.FindAnyObjectByType<SnowboardGame>()!;
            yield return _keyboard!.Tap(Key.Enter);
            var flow = game.Flow!;
            Assert.AreEqual(AppScreen.Playing, flow.Screen);
            _keyboard.Hold(Key.Space);
            var timeout = Time.realtimeSinceStartupAsDouble + 1;
            while (flow.Run.State == RiderState.Grounded && Time.realtimeSinceStartupAsDouble < timeout)
            {
                yield return null;
            }

            Assert.AreEqual(RiderState.Airborne, flow.Run.State);
            _keyboard.Hold();
            yield return null;

            // 最後の Tick は通常の Update で進め、決着直後の入力も実際のキーボード経路で送る。
            var pilot = new SnowboardPilot(PilotMode.CleanTrickRun);
            while (flow.Screen == AppScreen.Playing)
            {
                if (flow.Run.ProgressPermille < 990)
                {
                    flow.StepSingleTick(pilot.Decide(flow.Run));
                    continue;
                }

                // 最後の 1% は予測と実行を同じ無操作にそろえる。
                var probe = flow.Run.Clone();
                probe.Step(RiderCommand.None);
                if (probe.IsFinished) { break; }
                flow.StepSingleTick(RiderCommand.None);
            }

            Assert.AreEqual(AppScreen.Playing, flow.Screen);
            flow.SyncClock(Time.realtimeSinceStartupAsDouble - SnowboardFlow.FixedDeltaSeconds);
            yield return null;
            Assert.AreEqual(RunOutcome.Completed, flow.Run.Outcome);
            Assert.AreEqual(AppScreen.Finished, flow.Screen);
            var finished = flow.Run;
            _keyboard.Hold(Key.Space);
            yield return null;
            Assert.AreEqual(AppScreen.Finished, flow.Screen);
            Assert.AreSame(finished, flow.Run);
            if (retry == Key.Space)
            {
                var releaseAt = Time.realtimeSinceStartupAsDouble + .28;
                while (Time.realtimeSinceStartupAsDouble < releaseAt) { yield return null; }
                Assert.AreSame(finished, flow.Run, "長押しは再戦しない");
                _keyboard.Hold();
                yield return null;
                _keyboard.HoldAt(Time.realtimeSinceStartupAsDouble, Key.Space, Key.D);
            }
            else if (retry == Key.Enter)
            {
                _keyboard.Hold(Key.Enter, Key.Space, Key.D);
            }
            else
            {
                // ボタンのコールバックを、Space を離す前に実行する。
                game.SendMessage("OnPrimaryButton");
                _keyboard.HoldAt(Time.realtimeSinceStartupAsDouble, Key.Space, Key.D);
            }

            yield return null;
            Assert.AreEqual(AppScreen.Playing, flow.Screen);
            Assert.AreNotSame(finished, flow.Run);
            timeout = Time.realtimeSinceStartupAsDouble + 1;
            while (flow.Run.ElapsedTicks < 3 && Time.realtimeSinceStartupAsDouble < timeout) { yield return null; }
            Assert.AreEqual(RiderState.Grounded, flow.Run.State);
            Assert.AreNotEqual(0, flow.Run.CurrentSteer);
            _keyboard.Hold();
            timeout = Time.realtimeSinceStartupAsDouble + 1;
            while (flow.Run.CurrentSteer != 0 && Time.realtimeSinceStartupAsDouble < timeout) { yield return null; }
            Assert.AreEqual(0, flow.Run.CurrentSteer);
        }

        [Test]
        public void RetryDeadline([Values(0d, 60d, 300d, 1000d)] double start, [Values(9, 15, 24)] int ticks)
        {
            var settings = ScriptableObject.CreateInstance<SnowboardSettings>();
            try
            {
                settings.GuardTicks = ticks;
                var end = start + 3.9;
                var at = end + (ticks / 60.0);
                Assert.IsFalse(settings.CanRetryWithSpace(end, BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(at) - 1)));
                Assert.IsTrue(settings.CanRetryWithSpace(end, at));
                Assert.IsTrue(settings.CanRetryWithSpace(end, at + .001));
            }
            finally
            {
                Object.Destroy(settings);
            }
        }

        [UnityTest]
        public IEnumerator DelayedResultKey([Values(Key.Enter, Key.Backspace)] Key key, [Values(0, 1, 2)] int boundary)
        {
            yield return LoadMainScene();
            var game = Object.FindAnyObjectByType<SnowboardGame>()!;
            yield return _keyboard!.Tap(Key.Enter);
            var flow = game.Flow!;
            var pilot = new SnowboardPilot();
            while (flow.Run.ProgressPermille < 990 && !flow.Run.IsFinished)
            {
                flow.StepSingleTick(pilot.Decide(flow.Run));
            }

            while (!flow.Run.IsFinished)
            {
                var probe = flow.Run.Clone();
                probe.Step(RiderCommand.None);
                if (probe.IsFinished) { break; }
                flow.StepSingleTick(RiderCommand.None);
            }

            Assert.AreEqual(AppScreen.Playing, flow.Screen);
            var at = Time.realtimeSinceStartupAsDouble;
            game.StepControlled(RiderCommand.None);
            Assert.AreEqual(AppScreen.Finished, flow.Screen);
            if (boundary != 0)
            {
                at = Time.realtimeSinceStartupAsDouble;
                game.SendMessage("OnApplicationFocus", false);
                if (boundary == 2) { at = Time.realtimeSinceStartupAsDouble; }
                game.SendMessage("OnApplicationFocus", true);
            }

            _keyboard.HoldAt(at, key);
            yield return null;
            Assert.IsTrue(Keyboard.current[key].isPressed);
            Assert.AreEqual(AppScreen.Finished, flow.Screen);
            _keyboard.Hold();
            yield return null;
            yield return _keyboard.Tap(key);
            Assert.AreEqual(key == Key.Enter ? AppScreen.Playing : AppScreen.Title, flow.Screen);
        }

        [UnityTest]
        public IEnumerator LatePauseCannotResume([Values(Key.P, Key.Escape)] Key key)
        {
            yield return LoadMainScene();
            var game = Object.FindAnyObjectByType<SnowboardGame>()!;
            yield return _keyboard!.Tap(Key.Enter);
            var at = Time.realtimeSinceStartupAsDouble;
            game.SendMessage("OnApplicationFocus", false);
            game.SendMessage("OnApplicationFocus", true);
            _keyboard.HoldAt(at, key);
            yield return null;
            Assert.AreEqual(AppScreen.Paused, game.Flow!.Screen);
            _keyboard.Hold();
            yield return null;
            yield return _keyboard.Tap(key);
            Assert.AreEqual(AppScreen.Playing, game.Flow.Screen);
        }
    }
}
