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

namespace Game.Unity.Tests
{
    public sealed class TacticalPlayModeTests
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
        public IEnumerator SceneStartsAtTitleAndMatchesArenaMap()
        {
            yield return LoadGameScene();
            var game = UnityEngine.Object.FindAnyObjectByType<TacticalGame>();
            Assert.That(game, Is.Not.Null);
            Assert.That(game!.Flow, Is.Not.Null);
            Assert.That(game.Flow!.Screen, Is.EqualTo(ScreenState.Title));
            Assert.That(game.IsHudReady, Is.True);
            Assert.That(game.Hud!.OverlayHeadline, Is.EqualTo(TacticalTexts.GameTitle));

            Assert.That(game.Stage, Is.Not.Null);
            Assert.That(game.Stage!.FindMismatch(game.Flow.Map), Is.Null);
        }

        [UnityTest]
        public IEnumerator KeyboardStartBuyMoveShootAndReloadWorkInRealScene()
        {
            yield return LoadGameScene();
            var game = UnityEngine.Object.FindAnyObjectByType<TacticalGame>()!;
            var flow = game.Flow!;

            // Enter で試合開始 → BuyPhase
            yield return _keyboard!.Tap(Key.Enter);
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Playing));
            Assert.That(flow.CurrentMatch!.Phase, Is.EqualTo(RoundPhase.BuyPhase));

            // Enter で購入完了 → Combat
            yield return _keyboard.Tap(Key.Enter);
            Assert.That(flow.CurrentMatch.Phase, Is.EqualTo(RoundPhase.Combat));

            var startPos = flow.CurrentMatch.PlayerXY;
            var startAmmo = flow.CurrentMatch.AmmoInMagazine;

            // W で前進 + Space で射撃
            _keyboard.Hold(Key.W, Key.Space);
            for (var f = 0; f < 10; f++) { yield return null; }
            _keyboard.Hold();
            yield return null;

            Assert.That(flow.CurrentMatch.PlayerXY, Is.Not.EqualTo(startPos));
            Assert.That(flow.CurrentMatch.AmmoInMagazine, Is.LessThan(startAmmo));

            // R でリロード開始
            yield return _keyboard.Tap(Key.R);
            Assert.That(flow.CurrentMatch.ReloadTicksRemaining, Is.GreaterThan(0));
            Assert.That(game.Hud!.AmmoText, Does.Contain("RELOAD"));
        }

        [UnityTest]
        public IEnumerator PilotCompletesMultiRoundMatchAndTitleResetMatchesInitial()
        {
            yield return LoadGameScene();
            var game = UnityEngine.Object.FindAnyObjectByType<TacticalGame>()!;
            var flow = game.Flow!;
            var initialTitle = game.Hud!.OverlayHeadline;

            game.ExternalDriverActive = true;
            flow.CaptureMode = true;
            flow.StartNewMatch(8101);
            var pilot = new TacticalPilot(flow, preferAllWeapons: true);

            var tickTimesMs = new List<double>();
            var sw = new Stopwatch();
            var safetyTicks = 0;

            while (flow.Screen == ScreenState.Playing && safetyTicks < TacticalPilot.ComputeMaxMatchTicks(flow.Rules))
            {
                sw.Restart();
                var input = pilot.StepDecision();
                game.StepControlled(input);
                pilot.ObserveTickOutcome();
                sw.Stop();
                tickTimesMs.Add(sw.Elapsed.TotalMilliseconds);
                safetyTicks++;
                if (safetyTicks % 120 == 0) { yield return null; }
            }

            pilot.VerifyFinished();
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.MatchEnd));
            Assert.That(flow.CurrentMatch!.RoundNumber, Is.GreaterThanOrEqualTo(flow.Rules.RoundsToWin));

            tickTimesMs.Sort();
            var p50 = tickTimesMs[tickTimesMs.Count / 2];
            var p95 = tickTimesMs[(int)(tickTimesMs.Count * 0.95)];
            UnityEngine.Debug.Log($"[TacticalPlayModeTests] 完走 Tick={safetyTicks}, p50={p50:F3}ms, p95={p95:F3}ms, Hash={flow.CurrentMatch.ComputeStateHash()}");
            Assert.That(p95, Is.LessThan(5.0));

            // タイトルへ戻した表示が起動直後と一致する
            flow.ReturnToTitle();
            game.SyncVisualsNow();
            yield return null;
            Assert.That(flow.Screen, Is.EqualTo(ScreenState.Title));
            Assert.That(game.Hud.OverlayHeadline, Is.EqualTo(initialTitle));
            Assert.That(game.Hud.IsOverlayVisible, Is.True);
        }

        [UnityTest]
        public IEnumerator SpaceFinishBuyPhaseDoesNotAccidentallyFire()
        {
            yield return LoadGameScene();
            var game = UnityEngine.Object.FindAnyObjectByType<TacticalGame>()!;
            var flow = game.Flow!;

            // Enter で試合開始 → BuyPhase
            yield return _keyboard!.Tap(Key.Enter);
            Assert.That(flow.CurrentMatch!.Phase, Is.EqualTo(RoundPhase.BuyPhase));
            var magSize = flow.Rules.GetWeapon(WeaponId.Pistol).MagazineSize;

            // Space を押し続けて購入フェーズを出撃しても、離すまで射撃が発生しない
            _keyboard.Hold(Key.Space);
            for (var f = 0; f < 5; f++) { yield return null; }
            Assert.That(flow.CurrentMatch.Phase, Is.EqualTo(RoundPhase.Combat));
            Assert.That(flow.CurrentMatch.TotalShotsFired, Is.EqualTo(0));
            Assert.That(flow.CurrentMatch.AmmoInMagazine, Is.EqualTo(magSize));

            // Space を離して再度押すと射撃できる（実時間で最低 2 Tick 進むまで待機）
            _keyboard.Hold();
            yield return null;
            var tickBeforeFire = flow.CurrentMatch.TotalTick;
            _keyboard.Hold(Key.Space);
            var deadline = Time.realtimeSinceStartup + 1f;
            while (flow.CurrentMatch.TotalTick < tickBeforeFire + 2 && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            _keyboard.Hold();
            yield return null;
            Assert.That(flow.CurrentMatch.TotalShotsFired, Is.GreaterThanOrEqualTo(1));
        }

        private static IEnumerator LoadGameScene()
        {
            var op = SceneManager.LoadSceneAsync("BreachRange", LoadSceneMode.Single);
            while (op != null && !op.isDone)
            {
                yield return null;
            }

            // PanelRenderer の初回 UIReload 完了を待つ
            var deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var game = UnityEngine.Object.FindAnyObjectByType<TacticalGame>();
                if (game != null && game.IsHudReady)
                {
                    yield return null;
                    yield break;
                }

                yield return null;
            }

            Assert.Fail("TacticalGame の HUD 初期化がタイムアウトしました。");
        }
    }
}
