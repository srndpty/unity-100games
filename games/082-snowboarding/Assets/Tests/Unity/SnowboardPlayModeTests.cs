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
    }
}
