using System;
using Game.App;
using Game.Core;
using NUnit.Framework;

namespace Game.App.Tests
{
    public sealed class SnowboardAppTests
    {
        [Test]
        public void ScreenTransitions_TitlePlayingPausedFinishedRetryTitle()
        {
            var flow = new SnowboardFlow(new SnowboardConfig(), 82100u);
            Assert.AreEqual(AppScreen.Title, flow.Screen);
            Assert.AreEqual(0, flow.MatchId);

            // Title -> Playing
            var startIntent = new SnowboardIntent(0, false, false, false, false, false, false, false, true, false, false);
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, startIntent);
            Assert.AreEqual(AppScreen.Playing, flow.Screen);
            Assert.AreEqual(1, flow.MatchId);

            // Playing -> Paused
            var pauseIntent = new SnowboardIntent(0, false, false, false, false, false, false, false, false, true, false);
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, pauseIntent);
            Assert.AreEqual(AppScreen.Paused, flow.Screen);

            // Paused -> Playing
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, pauseIntent);
            Assert.AreEqual(AppScreen.Playing, flow.Screen);

            // Playing -> Finished (Pilot で完走)
            var pilot = new SnowboardPilot(PilotMode.CleanTrickRun);
            for (var i = 0; i < flow.Rules.TimeLimitTicks && flow.Screen == AppScreen.Playing; i++)
            {
                flow.StepSingleTick(pilot.Decide(flow.Run));
            }

            Assert.AreEqual(AppScreen.Finished, flow.Screen);
            Assert.AreEqual(RunOutcome.Completed, flow.Run.Outcome);

            // Finished -> Retry (Playing, MatchId = 2)
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, startIntent);
            Assert.AreEqual(AppScreen.Playing, flow.Screen);
            Assert.AreEqual(2, flow.MatchId);
            Assert.AreEqual(0, flow.Run.ElapsedTicks);

            // Paused -> Title
            flow.Pause();
            var toTitleIntent = new SnowboardIntent(0, false, false, false, false, false, false, false, false, false, true);
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, toTitleIntent);
            Assert.AreEqual(AppScreen.Title, flow.Screen);
        }

        [Test]
        public void FocusLoss_PausesPlaying_AndRejectsResumeWhileUnfocused()
        {
            var flow = new SnowboardFlow(new SnowboardConfig(), 82101u);
            flow.StartRun();
            Assert.AreEqual(AppScreen.Playing, flow.Screen);

            flow.SetFocus(false);
            Assert.AreEqual(AppScreen.Paused, flow.Screen);
            Assert.IsFalse(flow.TryResume(), "フォーカス喪失中の再開は拒否されること。");
            Assert.AreEqual(AppScreen.Paused, flow.Screen);

            flow.SetFocus(true);
            Assert.IsTrue(flow.TryResume(), "フォーカス復帰後は再開できること。");
            Assert.AreEqual(AppScreen.Playing, flow.Screen);
        }

        [Test]
        public void Advance_RejectsNonFiniteOrNegativeDelta()
        {
            var flow = new SnowboardFlow(new SnowboardConfig(), 82102u);
            Assert.Throws<ArgumentOutOfRangeException>(() => flow.Advance(double.NaN, SnowboardIntent.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => flow.Advance(double.PositiveInfinity, SnowboardIntent.None));
            Assert.Throws<ArgumentOutOfRangeException>(() => flow.Advance(-0.01, SnowboardIntent.None));
        }

        [Test]
        public void StartWithJumpHeld_SuppressesImmediateJumpUntilReleased()
        {
            var flow = new SnowboardFlow(new SnowboardConfig(), 82103u);

            // Space を押したままタイトルから開始
            var startWithSpace = new SnowboardIntent(0, false, false, true, true, false, false, false, true, false, false);
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, startWithSpace);
            Assert.AreEqual(AppScreen.Playing, flow.Screen);

            // Space を押し続けたまま数フレーム進めても誤ジャンプしない
            var holdSpace = new SnowboardIntent(0, false, false, true, true, false, false, false, false, false, false);
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, holdSpace);
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, holdSpace);
            Assert.AreEqual(RiderState.Grounded, flow.Run.State, "開始時の Space 押下で即ジャンプしないこと。");

            // 一度離してから押せばジャンプする
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, SnowboardIntent.None);
            var jumpAgain = new SnowboardIntent(0, false, false, true, true, false, false, false, false, false, false);
            flow.Advance(SnowboardFlow.FixedDeltaSeconds, jumpAgain);
            Assert.AreEqual(RiderState.Airborne, flow.Run.State);
        }

        [Test]
        public void SubTickJumpPress_IsBufferedAndConsumedOnNextTick()
        {
            var flow = new SnowboardFlow(new SnowboardConfig(), 82104u);
            flow.StartRun();

            var halfTick = SnowboardFlow.FixedDeltaSeconds * 0.5;
            var jumpPress = new SnowboardIntent(0, false, false, true, true, false, false, false, false, false, false);

            var t1 = flow.Advance(halfTick, jumpPress);
            Assert.AreEqual(0, t1);
            Assert.AreEqual(RiderState.Grounded, flow.Run.State);

            var t2 = flow.Advance(halfTick, SnowboardIntent.None);
            Assert.AreEqual(1, t2);
            Assert.AreEqual(RiderState.Airborne, flow.Run.State, "サブ Tick で押されたジャンプが次 Tick で消費されること。");
        }

        [Test]
        public void FrameRateIndependence_60fpsAnd120fpsMatchHash()
        {
            var flow60 = new SnowboardFlow(new SnowboardConfig(), 82105u);
            var flow120 = new SnowboardFlow(new SnowboardConfig(), 82105u);
            flow60.StartRun(82105u);
            flow120.StartRun(82105u);

            var crouchRight = new SnowboardIntent(1, true, false, false, false, false, false, false, false, false, false);

            for (var i = 0; i < 60; i++)
            {
                flow60.Advance(SnowboardFlow.FixedDeltaSeconds, crouchRight);
            }

            for (var i = 0; i < 120; i++)
            {
                flow120.Advance(SnowboardFlow.FixedDeltaSeconds * 0.5, crouchRight);
            }

            Assert.AreEqual(60, flow60.Run.ElapsedTicks);
            Assert.AreEqual(60, flow120.Run.ElapsedTicks);
            Assert.AreEqual(flow60.Run.ComputeHash(), flow120.Run.ComputeHash());
        }

        [Test]
        public void Playability_CleanRunCompletesWithAllFourTricks_AndBadLandingLosesScore()
        {
            var report = SnowboardPlayability.Verify(new SnowboardConfig(), 82001u);

            Assert.IsTrue(report.Completed, "自動操縦役で 1 コースを完走できること。");
            Assert.AreEqual(0, report.CrashCount, "クリーンランで転倒 0 であること。");
            Assert.IsTrue(report.AllFourTricksLanded, "Indy / Method / Spin360 / Backflip の全 4 種が着地成功すること。");
            Assert.GreaterOrEqual(report.StarRating, 2, $"星 2 以上で完走すること。Score={report.TotalScore}, Stars={report.StarRating}");
            Assert.IsTrue(report.BadLandingLostScore, "着地失敗時に保留得点が消滅すること。");
            Assert.AreEqual(0xCB9B6455u, report.FinalHash, ".NET と Mono で固定ハッシュが完全一致すること。");
        }

        [Test]
        public void Advance_RealFrameInputPath_CompletesWithAllFourTricks()
        {
            var flow = new SnowboardFlow(new SnowboardConfig(), 82001u);
            flow.StartRun(82001u);
            var pilot = new SnowboardPilot(PilotMode.CleanTrickRun);
            var landedTricks = new System.Collections.Generic.HashSet<TrickKind>();
            var currentAirTricks = new System.Collections.Generic.List<TrickKind>();
            var prevJump = false;

            for (var i = 0; i < flow.Rules.TimeLimitTicks + 10 && flow.Screen == AppScreen.Playing; i++)
            {
                var cmd = pilot.Decide(flow.Run);
                var jumpPressedEdge = cmd.JumpPressed && !prevJump;
                prevJump = cmd.JumpPressed;

                var intent = new SnowboardIntent(
                    steer: cmd.Steer,
                    crouch: cmd.Crouch,
                    brake: cmd.Brake,
                    jumpHeld: cmd.JumpPressed,
                    jumpPressed: jumpPressedEdge,
                    indyGrabHeld: cmd.IndyGrabHeld,
                    methodGrabHeld: cmd.MethodGrabHeld,
                    flipHeld: cmd.FlipHeld,
                    startOrRetryPressed: false,
                    pauseTogglePressed: false,
                    returnToTitlePressed: false);

                flow.Advance(SnowboardFlow.FixedDeltaSeconds, intent);

                for (var e = 0; e < flow.FrameEvents.Count; e++)
                {
                    var ev = flow.FrameEvents[e];
                    if (ev.Kind == RunEventKind.TrickPerformed)
                    {
                        currentAirTricks.Add(ev.Trick);
                    }
                    else if (ev.Kind == RunEventKind.LandedClean)
                    {
                        for (var t = 0; t < currentAirTricks.Count; t++)
                        {
                            landedTricks.Add(currentAirTricks[t]);
                        }

                        currentAirTricks.Clear();
                    }
                    else if (ev.Kind == RunEventKind.LandedCrash || ev.Kind == RunEventKind.ObstacleCrash)
                    {
                        currentAirTricks.Clear();
                    }
                }
            }

            Assert.AreEqual(AppScreen.Finished, flow.Screen);
            Assert.AreEqual(RunOutcome.Completed, flow.Run.Outcome);
            Assert.AreEqual(0, flow.Run.CrashCount);
            Assert.GreaterOrEqual(flow.Run.StarRating, 2);
            Assert.IsTrue(landedTricks.Contains(TrickKind.IndyGrab));
            Assert.IsTrue(landedTricks.Contains(TrickKind.MethodGrab));
            Assert.IsTrue(landedTricks.Contains(TrickKind.Spin360));
            Assert.IsTrue(landedTricks.Contains(TrickKind.Backflip));
        }

        [Test]
        public void Advance_RecordsDroppedTicks_OnLargeDeltaSpike()
        {
            var flow = new SnowboardFlow(new SnowboardConfig(), 82106u);
            flow.StartRun(82106u);

            // 0.5 秒（30 Tick 相当）のスパイクで、上限 6 Tick だけ実行され 24 Tick が破棄記録される
            var executed = flow.Advance(0.5, SnowboardIntent.None);
            Assert.AreEqual(SnowboardFlow.MaxTicksPerAdvance, executed);
            Assert.AreEqual(24, flow.DroppedTicks);
        }

        [Test]
        public void Texts_FormatsTricksFailuresAndTime()
        {
            Assert.AreEqual("INDY GRAB", SnowboardTexts.FormatTrickName(TrickKind.IndyGrab));
            Assert.AreEqual("METHOD GRAB", SnowboardTexts.FormatTrickName(TrickKind.MethodGrab));
            Assert.AreEqual("SPIN 360", SnowboardTexts.FormatTrickName(TrickKind.Spin360));
            Assert.AreEqual("BACKFLIP", SnowboardTexts.FormatTrickName(TrickKind.Backflip));
            Assert.IsNotEmpty(SnowboardTexts.FormatFailureReason(LandingFailureReason.GrabNotReleased));
            Assert.IsNotEmpty(SnowboardTexts.FormatFailureReason(LandingFailureReason.BadPitch));
            Assert.IsNotEmpty(SnowboardTexts.FormatFailureReason(LandingFailureReason.BadYaw));
            Assert.AreEqual("01:05.5", SnowboardTexts.FormatTime((65 * 60) + 30));
            Assert.AreEqual("★★★", SnowboardTexts.FormatStars(3));
        }
    }
}
