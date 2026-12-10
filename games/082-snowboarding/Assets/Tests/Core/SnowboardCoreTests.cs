using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;
using NUnit.Framework;

namespace Game.Core.Tests
{
    public sealed class SnowboardCoreTests
    {
        private static SnowboardRules DefaultRules() => new SnowboardConfig().BuildRules();

        [Test]
        public void SlopeGravityForce_FlatHasZeroThrust_SteeperHasMoreThrust()
        {
            var flatForce = SlopeSurface.ComputeSlopeGravityForce(Vec3i.UpNormal, 16);
            Assert.AreEqual(Vec3i.Zero, flatForce, "平地では斜面推進力が 0 であること。");

            var surface = new SlopeSurface(DefaultRules());
            var gentleNormal = surface.SampleNormal(0, 20 * Vec3i.Meter); // -180 permille
            var steepNormal = surface.SampleNormal(0, 200 * Vec3i.Meter); // -340 permille

            var gentleForce = SlopeSurface.ComputeSlopeGravityForce(gentleNormal, 16);
            var steepForce = SlopeSurface.ComputeSlopeGravityForce(steepNormal, 16);

            Assert.Greater(gentleForce.Z, 0, "下り斜面では +Z 方向に推進力が発生すること。");
            Assert.Greater(steepForce.Z, gentleForce.Z, "急斜面ほど強い推進力が発生すること。");

            // 右側の雪壁バンクでは中央（-X）向きの法線と横推進力が発生する
            var rightBankNormal = surface.SampleNormal(13 * Vec3i.Meter, 100 * Vec3i.Meter);
            var rightBankForce = SlopeSurface.ComputeSlopeGravityForce(rightBankNormal, 16);
            Assert.Less(rightBankNormal.X, 0, "右バンクの法線は内側（-X）を向くこと。");
            Assert.Less(rightBankForce.X, 0, "右バンクでは中央向き（-X）の推進力が発生すること。");
        }

        [Test]
        public void Grounded_VelocityAlignsWithHeadingAndSlopeNormal()
        {
            var run = new SnowboardRun(DefaultRules(), 8201u);

            // まず直進加速
            var initialSpeed = run.Velocity.Z;
            for (var i = 0; i < 60; i++)
            {
                run.Step(RiderCommand.None);
            }

            Assert.AreEqual(RiderState.Grounded, run.State);
            Assert.Greater(run.Velocity.Z, initialSpeed + 100, "斜面推進力で明確に加速していること。");

            // 右へカービング旋回
            var steerRight = new RiderCommand(1, false, false, false, false, false, false);
            for (var i = 0; i < 20; i++)
            {
                run.Step(steerRight);
            }

            // ステアを戻して数 Tick 滑走させ、速度方向とボード向き・斜面接線の整合を確認
            for (var i = 0; i < 6; i++)
            {
                run.Step(RiderCommand.None);
            }

            Assert.AreEqual(RiderState.Grounded, run.State);
            Assert.Greater(run.HeadingYaw, 0, "右カービングで HeadingYaw が正になっていること。");

            var velYaw = Vec3i.NormalizeSignedAngle(Trig.Atan2(run.Velocity.X, run.Velocity.Z, 0));
            var yawDiff = Math.Abs(velYaw - run.HeadingYaw);
            Assert.LessOrEqual(yawDiff, 900, $"進行方向と速度の水平角度差は 5°(900) 以内であること。実際: {yawDiff}");

            // 速度ベクトルが斜面接線に乗っている（v · n ≒ 0）
            var normalComponent = Math.Abs(Vec3i.Dot(run.Velocity, run.GroundNormal) / Vec3i.NormalOne);
            Assert.LessOrEqual(normalComponent, 20, $"速度の法線成分がほぼ 0 であること。実際: {normalComponent}");
        }

        [Test]
        public void Grounded_RejectsAllAirTricks_WithoutMutatingTrickState()
        {
            var run = new SnowboardRun(DefaultRules(), 8202u);

            var commands = new[]
            {
                new RiderCommand(0, false, false, false, true, false, false),
                new RiderCommand(0, false, false, false, false, true, false),
                new RiderCommand(0, false, false, false, false, false, true),
            };

            for (var i = 0; i < commands.Length; i++)
            {
                run.Step(commands[i]);
                Assert.AreEqual(RiderState.Grounded, run.State);
                Assert.AreEqual(TrickKind.None, run.Trick.ActiveGrab);
                Assert.AreEqual(0, run.Trick.AirPitch);
                Assert.AreEqual(0, run.Trick.AirYaw);
                Assert.AreEqual(0, run.Trick.PendingScore);
                Assert.AreEqual(0, run.Trick.TrickCountInAir);
                Assert.IsTrue(HasEvent(run.LastEvents, RunEventKind.TrickRejectedGrounded));
            }

            Assert.AreEqual(3, run.GroundedTrickRejectionCount);
        }

        [Test]
        public void BadLanding_GrabNotReleased_ClearsPendingScoreAndCrashes()
        {
            var run = new SnowboardRun(DefaultRules(), 8203u);

            // ジャンプして Indy Grab を押し続けたまま着地する
            run.Step(new RiderCommand(0, false, false, true, false, false, false));
            Assert.AreEqual(RiderState.Airborne, run.State);

            var peakPending = 0;
            var grabHold = new RiderCommand(0, false, false, false, true, false, false);
            for (var i = 0; i < 150 && run.State == RiderState.Airborne; i++)
            {
                run.Step(grabHold);
                if (run.Trick.PendingScore > peakPending)
                {
                    peakPending = run.Trick.PendingScore;
                }
            }

            Assert.Greater(peakPending, 0, "空中で Indy Grab の保留得点が加算されていること。");
            Assert.AreEqual(RiderState.Crashed, run.State, "グラブ保持着地で転倒すること。");
            Assert.AreEqual(LandingFailureReason.GrabNotReleased, run.LastFailureReason);
            Assert.AreEqual(0, run.Trick.PendingScore, "転倒で保留得点が 0 になること。");
            Assert.AreEqual(0, run.TrickScoreTotal, "着地失敗でトリック得点が合計に加算されないこと。");
            Assert.AreEqual(peakPending, run.LastLostScore, "失われた保留得点が記録されていること。");
            Assert.AreEqual(1, run.CrashCount);
        }

        [Test]
        public void BadLanding_IncompleteBackflip_ClearsPendingScoreAndCrashes()
        {
            var run = new SnowboardRun(DefaultRules(), 8204u);

            // ジャンプ後に Indy Grab を成立させて離し、さらに半回転だけバックフリップして頭から着地
            run.Step(new RiderCommand(0, false, false, true, false, false, false));
            for (var i = 0; i < 10; i++)
            {
                run.Step(new RiderCommand(0, false, false, false, true, false, false));
            }

            Assert.Greater(run.Trick.PendingScore, 0);

            // 180° 付近まで回転させて止める（約 24 Tick）
            for (var i = 0; i < 24 && run.State == RiderState.Airborne; i++)
            {
                run.Step(new RiderCommand(0, false, false, false, false, false, true));
            }

            // そのまま着地まで落下
            for (var i = 0; i < 150 && run.State == RiderState.Airborne; i++)
            {
                run.Step(RiderCommand.None);
            }

            Assert.AreEqual(RiderState.Crashed, run.State);
            Assert.AreEqual(LandingFailureReason.BadPitch, run.LastFailureReason);
            Assert.AreEqual(0, run.TrickScoreTotal, "不完全フリップ着地でトリック得点が消滅すること。");
            Assert.Greater(run.LastLostScore, 0);
        }

        [Test]
        public void BadLanding_SidewaysYaw_ClearsPendingScoreAndCrashes()
        {
            var run = new SnowboardRun(DefaultRules(), 8205u);

            run.Step(new RiderCommand(0, false, false, true, false, false, false));
            for (var i = 0; i < 10; i++)
            {
                run.Step(new RiderCommand(0, false, false, false, true, false, false));
            }

            // 90° 付近までスピンして止める（約 13 Tick）
            for (var i = 0; i < 13 && run.State == RiderState.Airborne; i++)
            {
                run.Step(new RiderCommand(1, false, false, false, false, false, false));
            }

            for (var i = 0; i < 150 && run.State == RiderState.Airborne; i++)
            {
                run.Step(RiderCommand.None);
            }

            Assert.AreEqual(RiderState.Crashed, run.State);
            Assert.AreEqual(LandingFailureReason.BadYaw, run.LastFailureReason);
            Assert.AreEqual(0, run.TrickScoreTotal);
            Assert.Greater(run.LastLostScore, 0);
        }

        [Test]
        public void AllFourTricks_ScoreAndCommitOnCleanLanding()
        {
            var rules = DefaultRules();

            // 1. Indy Grab
            var indyRun = new SnowboardRun(rules, 8210u);
            indyRun.Step(new RiderCommand(0, false, false, true, false, false, false));
            for (var i = 0; i < 10; i++)
            {
                indyRun.Step(new RiderCommand(0, false, false, false, true, false, false));
            }

            LandCleanly(indyRun);
            Assert.AreEqual(RiderState.Grounded, indyRun.State);
            Assert.GreaterOrEqual(indyRun.TrickScoreTotal, rules.IndyGrabBaseScore);

            // 2. Method Grab
            var methodRun = new SnowboardRun(rules, 8211u);
            methodRun.Step(new RiderCommand(0, false, false, true, false, false, false));
            for (var i = 0; i < 14; i++)
            {
                methodRun.Step(new RiderCommand(0, false, false, false, false, true, false));
            }

            LandCleanly(methodRun);
            Assert.AreEqual(RiderState.Grounded, methodRun.State);
            Assert.GreaterOrEqual(methodRun.TrickScoreTotal, rules.MethodGrabBaseScore);

            // 3. Spin 360
            var spinRun = new SnowboardRun(rules, 8212u);
            spinRun.Step(new RiderCommand(0, false, false, true, false, false, false));
            for (var i = 0; i < 52 && spinRun.State == RiderState.Airborne; i++)
            {
                var hold = spinRun.Trick.SpinCompletedCount == 0 ? 1 : 0;
                spinRun.Step(new RiderCommand(hold, false, false, false, false, false, false));
            }

            LandCleanly(spinRun);
            Assert.AreEqual(RiderState.Grounded, spinRun.State);
            Assert.GreaterOrEqual(spinRun.TrickScoreTotal, rules.Spin360Score);

            // 4. Backflip
            var flipRun = new SnowboardRun(rules, 8213u);
            flipRun.Step(new RiderCommand(0, false, false, true, false, false, false));
            for (var i = 0; i < 50 && flipRun.State == RiderState.Airborne; i++)
            {
                var flip = flipRun.Trick.FlipCompletedCount == 0;
                flipRun.Step(new RiderCommand(0, false, false, false, false, false, flip));
            }

            LandCleanly(flipRun);
            Assert.AreEqual(RiderState.Grounded, flipRun.State);
            Assert.GreaterOrEqual(flipRun.TrickScoreTotal, rules.BackflipScore);
        }

        [Test]
        public void Kicker_LaunchesRiderAirborne_WithoutJumpButton()
        {
            var run = new SnowboardRun(DefaultRules(), 8220u);
            var launchedByKicker = false;

            // X=0 のまま直進すると Z=70..82m の最初のキッカーを通過して自然離陸する
            for (var i = 0; i < 400 && !run.IsFinished; i++)
            {
                run.Step(new RiderCommand(0, true, false, false, false, false, false));
                if (HasEvent(run.LastEvents, RunEventKind.KickerLaunch))
                {
                    launchedByKicker = true;
                    break;
                }
            }

            Assert.IsTrue(launchedByKicker, "ジャンプ入力なしでもキッカーのリップから自然に離陸すること。");
            Assert.AreEqual(RiderState.Airborne, run.State);
        }

        [Test]
        public void ObstacleHit_TriggersCrashAndRecovers()
        {
            var rules = DefaultRules();
            var run = new SnowboardRun(rules, 8221u);
            var firstObs = rules.Obstacles[0];

            var hitObstacle = false;
            for (var i = 0; i < 600 && !run.IsFinished; i++)
            {
                var dx = firstObs.CenterX - run.Position.X;
                var targetYaw = IntMath.Clamp(dx / 2, -6000, 6000);
                var steer = run.HeadingYaw < targetYaw - 200
                    ? 1
                    : run.HeadingYaw > targetYaw + 200 ? -1 : 0;
                run.Step(new RiderCommand(steer, false, false, false, false, false, false));
                if (HasEvent(run.LastEvents, RunEventKind.ObstacleCrash))
                {
                    hitObstacle = true;
                    break;
                }
            }

            Assert.IsTrue(hitObstacle, "障害岩に接触して転倒すること。");
            Assert.AreEqual(RiderState.Crashed, run.State);
            Assert.AreEqual(LandingFailureReason.ObstacleHit, run.LastFailureReason);

            for (var i = 0; i < rules.CrashRecoveryTicks; i++)
            {
                run.Step(RiderCommand.None);
            }

            Assert.AreEqual(RiderState.Grounded, run.State, "規定 Tick 経過後に接地状態へ復帰すること。");
        }

        [Test]
        public void Run_CompletesCourse_AndIgnoresPostFinishCommands()
        {
            var run = new SnowboardRun(DefaultRules(), 8230u);

            for (var i = 0; i < 3000 && !run.IsFinished; i++)
            {
                run.Step(new RiderCommand(0, true, false, false, false, false, false));
            }

            Assert.AreEqual(RunOutcome.Completed, run.Outcome);
            Assert.AreEqual(RiderState.Finished, run.State);
            Assert.GreaterOrEqual(run.StarRating, 1);

            var hashAtFinish = run.ComputeHash();
            var ticksAtFinish = run.ElapsedTicks;

            // 終了後の操作は完全に無視される
            run.Step(new RiderCommand(1, false, false, true, true, false, true));
            Assert.AreEqual(hashAtFinish, run.ComputeHash());
            Assert.AreEqual(ticksAtFinish, run.ElapsedTicks);
        }

        [Test]
        public void Run_TimeExpired_EndsAsDefeat()
        {
            var cfg = new SnowboardConfig { TimeLimitTicks = 900 }; // 15 秒
            var run = new SnowboardRun(cfg.BuildRules(), 8231u);

            // ブレーキを踏み続けて完走できないようにする
            var brakeCmd = new RiderCommand(0, false, true, false, false, false, false);
            for (var i = 0; i < 950 && !run.IsFinished; i++)
            {
                run.Step(brakeCmd);
            }

            Assert.AreEqual(RunOutcome.TimeExpired, run.Outcome);
            Assert.AreEqual(0, run.StarRating);
        }

        [Test]
        public void Config_RejectsInvalidValues()
        {
            var bad1 = new SnowboardConfig { GravityPerTick = 0 };
            Assert.Throws<ArgumentOutOfRangeException>(() => bad1.Validate());

            var bad2 = new SnowboardConfig { FlatHalfWidthMeters = 14, HalfWidthMeters = 14 };
            Assert.Throws<ArgumentOutOfRangeException>(() => bad2.Validate());

            var bad3 = new SnowboardConfig { Star3ScoreThreshold = 1000, Star2ScoreThreshold = 2000 };
            Assert.Throws<ArgumentOutOfRangeException>(() => bad3.Validate());

            var bad4 = new SnowboardConfig { CourseLengthMeters = 120 };
            Assert.Throws<ArgumentOutOfRangeException>(() => bad4.Validate());

            var bad5 = new SnowboardConfig { HalfWidthMeters = 40 };
            Assert.Throws<ArgumentOutOfRangeException>(() => bad5.Validate());
        }

        [Test]
        public void Rules_CourseListsAreImmutable()
        {
            var rules = DefaultRules();
            Assert.IsNull(rules.Kickers as KickerSpec[]);
            Assert.IsNull(rules.Gates as GateSpec[]);
            Assert.IsNull(rules.Obstacles as ObstacleSpec[]);
            Assert.Throws<NotSupportedException>(() => ((IList<KickerSpec>)rules.Kickers)[0] = default);
            Assert.Throws<NotSupportedException>(() => ((IList<GateSpec>)rules.Gates)[0] = default);
            Assert.Throws<NotSupportedException>(() => ((IList<ObstacleSpec>)rules.Obstacles)[0] = default);
        }

        [Test]
        public void Spin360_RejectsOscillationAndAlternatingInput_AcceptsLeftRightAnd720()
        {
            var rules = DefaultRules();

            // 1. 右 26 Tick（約 183°）→ 左 26 Tick（0° へ戻す）：Spin 360 は成立しない
            var oscTrick = new TrickState();
            var scored = 0;
            for (var i = 0; i < 26; i++)
            {
                oscTrick.StepAirborne(new RiderCommand(1, false, false, false, false, false, false), rules, (_, _) => scored++);
            }

            for (var i = 0; i < 26; i++)
            {
                oscTrick.StepAirborne(new RiderCommand(-1, false, false, false, false, false, false), rules, (_, _) => scored++);
            }

            Assert.AreEqual(0, oscTrick.SpinCompletedCount, "左右 180° 往復で Spin 360 が成立しないこと。");
            Assert.AreEqual(0, scored);

            // 2. 1 Tick ごとに左右交互入力（60 Tick）：Spin 360 は成立しない
            var altTrick = new TrickState();
            for (var i = 0; i < 60; i++)
            {
                var steer = (i % 2 == 0) ? 1 : -1;
                altTrick.StepAirborne(new RiderCommand(steer, false, false, false, false, false, false), rules, (_, _) => scored++);
            }

            Assert.AreEqual(0, altTrick.SpinCompletedCount, "左右交互入力で Spin 360 が成立しないこと。");
            Assert.AreEqual(0, scored);

            // 3. 左方向 360° 成立
            var leftTrick = new TrickState();
            for (var i = 0; i < 52; i++)
            {
                leftTrick.StepAirborne(new RiderCommand(-1, false, false, false, false, false, false), rules, (_, _) => { });
            }

            Assert.AreEqual(1, leftTrick.SpinCompletedCount, "左方向 360° で成立すること。");

            // 4. 右方向連続 720°（2 回転）成立
            var spin720 = new TrickState();
            for (var i = 0; i < 104; i++)
            {
                spin720.StepAirborne(new RiderCommand(1, false, false, false, false, false, false), rules, (_, _) => { });
            }

            Assert.AreEqual(2, spin720.SpinCompletedCount, "連続 720° で 2 回成立すること。");
        }

        [Test]
        public void Airborne_AscendingIntoKicker_ContactsSurfaceAndNeverStaysUnderground()
        {
            var run = new SnowboardRun(DefaultRules(), 8250u);

            // 第 1 キッカー（Z = 70..82m）の手前まで加速してから低空ジャンプし、上昇中にランプへ進入させる
            for (var i = 0; i < 400 && run.Position.Z < 66 * Vec3i.Meter; i++)
            {
                run.Step(new RiderCommand(0, true, false, false, false, false, false));
            }

            run.Step(new RiderCommand(0, true, false, true, false, false, false));
            Assert.AreEqual(RiderState.Airborne, run.State);

            for (var i = 0; i < 120 && !run.IsFinished; i++)
            {
                run.Step(RiderCommand.None);
                var surfaceY = run.Surface.SampleHeight(run.Position.X, run.Position.Z);
                Assert.GreaterOrEqual(run.Position.Y, surfaceY, $"Tick {run.ElapsedTicks} で雪面内部に潜り込んでいないこと。");
            }
        }

        [Test]
        public void AirborneGoal_DoesNotCommitUnlandedPendingScore()
        {
            var run = new SnowboardRun(DefaultRules(), 8251u);

            // ゴール直前（Z = 472m）まで滑走
            for (var i = 0; i < 3000 && run.Position.Z < 472 * Vec3i.Meter && !run.IsFinished; i++)
            {
                run.Step(new RiderCommand(0, true, false, false, false, false, false));
            }

            Assert.IsFalse(run.IsFinished);
            var trickScoreBeforeJump = run.TrickScoreTotal;

            // ゴール直前でジャンプし、空中で Indy Grab を成立させたまま着地せずにゴールを通過
            run.Step(new RiderCommand(0, false, false, true, false, false, false));
            var sawPending = false;
            for (var i = 0; i < 60 && !run.IsFinished; i++)
            {
                run.Step(new RiderCommand(0, false, false, false, true, false, false));
                if (run.Trick.PendingScore > 0)
                {
                    sawPending = true;
                }
            }

            Assert.AreEqual(RunOutcome.Completed, run.Outcome, "空中でゴールを通過したこと。");
            Assert.IsTrue(sawPending, "ゴール前に保留得点が発生していたこと。");
            Assert.AreEqual(trickScoreBeforeJump, run.TrickScoreTotal, "未着地の空中ゴールで保留得点が確定されないこと。");
            Assert.AreEqual(0, run.Trick.PendingScore);
        }

        [Test]
        public void GateCrossing_AndObstacleSweep_HandleBoundaryMotion()
        {
            // Sweep.Touches が外周をかすめる移動区間を検出できることを検証
            var obsCenter = new Vec2i(0, 0);
            var radius = (int)(1.8f * Vec3i.Meter);
            var start = new Vec2i(-radius, -radius);
            var end = new Vec2i(radius, -radius + (Vec3i.Meter / 4));
            Assert.IsTrue(Sweep.Touches(start, end, obsCenter, obsCenter, radius), "外周をかすめる移動区間を連続衝突で検出すること。");

            // 斜めに旗門 0（X=0, HalfWidth=4m, Z=45m）を通過するテスト
            var run = new SnowboardRun(DefaultRules(), 8252u);
            for (var i = 0; i < 400 && run.Position.Z < 47 * Vec3i.Meter; i++)
            {
                var steer = i < 45 ? 1 : -1;
                run.Step(new RiderCommand(steer, true, false, false, false, false, false));
            }

            Assert.GreaterOrEqual(run.Position.Z, 45 * Vec3i.Meter);
        }

        [Test]
        public void PropertyTest_RandomLegalInputs_PreserveAllInvariants()
        {
            var rules = DefaultRules();

            for (var trial = 0; trial < 8; trial++)
            {
                var rng = new SeededRandom(82000 + trial);
                var run = new SnowboardRun(rules, 82000u + (uint)trial);
                var seenGates = 0;

                for (var tick = 0; tick < 1800 && !run.IsFinished; tick++)
                {
                    var steer = rng.Next(3) - 1;
                    var crouch = rng.Next(4) == 0;
                    var brake = rng.Next(12) == 0;
                    var jump = rng.Next(25) == 0;
                    var indy = rng.Next(10) == 0;
                    var method = rng.Next(10) == 0;
                    var flip = rng.Next(12) == 0;

                    run.Step(new RiderCommand(steer, crouch, brake, jump, indy, method, flip));

                    // 1. コース幅を超えない
                    Assert.LessOrEqual(Math.Abs(run.Position.X), rules.HalfWidth);

                    // 2. 雪面内部に潜らない
                    var surfY = run.Surface.SampleHeight(run.Position.X, run.Position.Z);
                    Assert.GreaterOrEqual(run.Position.Y, surfY, $"Trial {trial} Tick {tick}: 雪面内部に留まっていないこと。");

                    // 3. 接地中・転倒中は保留得点が 0
                    if (run.State != RiderState.Airborne)
                    {
                        Assert.AreEqual(0, run.Trick.PendingScore);
                    }

                    // 4. 確定得点は内訳の合計と一致
                    Assert.AreEqual(run.TrickScoreTotal + run.GateScoreTotal + run.TimeBonusScore, run.TotalScore);

                    // 5. 同一旗門から重複取得しない
                    Assert.GreaterOrEqual(run.PassedGateCount, seenGates);
                    Assert.LessOrEqual(run.PassedGateCount, rules.Gates.Count);
                    Assert.AreEqual(run.PassedGateCount * rules.GateBonusScore, run.GateScoreTotal);
                    seenGates = run.PassedGateCount;
                }

                // 6. 終了後は入力でハッシュ不変
                if (run.IsFinished)
                {
                    var h = run.ComputeHash();
                    run.Step(new RiderCommand(1, true, false, true, true, false, true));
                    Assert.AreEqual(h, run.ComputeHash());
                }
            }
        }

        [Test]
        public void Determinism_CloneAndSameInputsMatchHash()
        {
            var rules = DefaultRules();
            var runA = new SnowboardRun(rules, 8240u);
            var runB = new SnowboardRun(rules, 8240u);

            for (var i = 0; i < 180; i++)
            {
                var cmd = new RiderCommand(
                    i % 40 < 15 ? 1 : i % 40 < 30 ? -1 : 0,
                    i % 3 == 0,
                    false,
                    i == 30 || i == 110,
                    i >= 35 && i <= 45,
                    i >= 115 && i <= 128,
                    false);
                runA.Step(cmd);
                runB.Step(cmd);
            }

            Assert.AreEqual(runA.ComputeHash(), runB.ComputeHash());

            var clone = runA.Clone();
            Assert.AreEqual(runA.ComputeHash(), clone.ComputeHash());

            for (var i = 0; i < 60; i++)
            {
                runA.Step(RiderCommand.None);
                clone.Step(RiderCommand.None);
            }

            Assert.AreEqual(runA.ComputeHash(), clone.ComputeHash());
        }

        private static void LandCleanly(SnowboardRun run)
        {
            for (var i = 0; i < 200 && run.State == RiderState.Airborne; i++)
            {
                run.Step(RiderCommand.None);
            }
        }

        private static bool HasEvent(IReadOnlyList<RunEvent> events, RunEventKind kind)
        {
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].Kind == kind)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
