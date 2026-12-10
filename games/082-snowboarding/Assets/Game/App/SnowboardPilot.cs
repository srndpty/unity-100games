using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>自動操縦の走行モード。</summary>
    public enum PilotMode
    {
        /// <summary>全 4 種トリックをクリーン着地させながら障害岩を避けて完走する。</summary>
        CleanTrickRun = 0,

        /// <summary>最初のキッカーでグラブを離さず着地し、着地失敗と保留得点消滅を再現する。</summary>
        IntentionalBadLanding = 1,
    }

    /// <summary>
    /// テスト・ビルド前検証・証跡撮影で共有する自動操縦役。
    /// プレイヤーと同一の入力（<see cref="RiderCommand"/>）のみを生成する。
    /// </summary>
    public sealed class SnowboardPilot
    {
        private readonly PilotMode _mode;
        private int _jumpCounter;
        private bool _wasAirborne;

        public SnowboardPilot(PilotMode mode = PilotMode.CleanTrickRun)
        {
            _mode = mode;
        }

        public RiderCommand Decide(SnowboardRun run)
        {
            if (run == null)
            {
                throw new ArgumentNullException(nameof(run));
            }

            if (run.IsFinished || run.State == RiderState.Crashed)
            {
                _wasAirborne = false;
                return RiderCommand.None;
            }

            if (run.State == RiderState.Airborne)
            {
                if (!_wasAirborne)
                {
                    _wasAirborne = true;
                    _jumpCounter++;
                }

                return DecideAirborne(run);
            }

            _wasAirborne = false;
            return DecideGrounded(run);
        }

        private static RiderCommand DecideGrounded(SnowboardRun run)
        {
            var rules = run.Rules;
            var pos = run.Position;

            // 次のキッカーまたは旗門を狙いつつ、障害岩を回避する目標 X を決定
            var targetX = 0;
            var nearKickerLip = false;

            for (var i = 0; i < rules.Kickers.Count; i++)
            {
                var k = rules.Kickers[i];
                if (pos.Z <= k.LipZ + Vec3i.Meter)
                {
                    targetX = k.CenterX;
                    if (pos.Z >= k.LipZ - (Vec3i.Meter * 3) && Math.Abs(pos.X - k.CenterX) <= k.HalfWidth)
                    {
                        nearKickerLip = true;
                    }

                    break;
                }
            }

            // 直近の障害岩が近ければ横へ避ける
            for (var i = 0; i < rules.Obstacles.Count; i++)
            {
                var obs = rules.Obstacles[i];
                var dz = obs.Z - pos.Z;
                if (dz > 0 && dz < 28 * Vec3i.Meter && Math.Abs(targetX - obs.CenterX) < 3 * Vec3i.Meter)
                {
                    targetX = obs.CenterX >= 0 ? obs.CenterX - (4 * Vec3i.Meter) : obs.CenterX + (4 * Vec3i.Meter);
                }
            }

            var dx = targetX - pos.X;
            var targetYaw = IntMath.Clamp(dx / 2, -7000, 7000);
            var steer = run.HeadingYaw < targetYaw - 220
                ? 1
                : run.HeadingYaw > targetYaw + 220 ? -1 : 0;

            return new RiderCommand(
                steer: steer,
                crouch: true,
                brake: false,
                jumpPressed: nearKickerLip,
                indyGrabHeld: false,
                methodGrabHeld: false,
                flipHeld: false);
        }

        private RiderCommand DecideAirborne(SnowboardRun run)
        {
            var trick = run.Trick;

            if (_mode == PilotMode.IntentionalBadLanding)
            {
                // グラブを離さず着地して意図的に着地失敗を起こす
                return new RiderCommand(0, false, false, false, true, false, false);
            }

            // 各ジャンプで 4 種のトリックを順番に成功させ、着地前に安全姿勢へ戻す
            var slot = (_jumpCounter - 1) % 4;
            switch (slot)
            {
                case 0:
                    // Indy Grab（14 Tick 保持して離す）
                    var holdIndy = trick.AirTicks >= 4 && trick.AirTicks <= 18;
                    return new RiderCommand(0, false, false, false, holdIndy, false, false);

                case 1:
                    // Method Grab（18 Tick 保持して離す）
                    var holdMethod = trick.AirTicks >= 4 && trick.AirTicks <= 22;
                    return new RiderCommand(0, false, false, false, false, holdMethod, false);

                case 2:
                    // Spin 360（1 回転完了したら止める）
                    var spin = trick.SpinCompletedCount == 0 && trick.AirTicks >= 2;
                    return new RiderCommand(spin ? 1 : 0, false, false, false, false, false, false);

                default:
                    // Backflip（1 回転完了したら止める）
                    var flip = trick.FlipCompletedCount == 0 && trick.AirTicks >= 2;
                    return new RiderCommand(0, false, false, false, false, false, flip);
            }
        }
    }

    /// <summary>ビルド前検証と回帰テストで共有するプレイアビリティ検証結果。</summary>
    public readonly struct PlayabilityReport
    {
        public PlayabilityReport(
            bool completed,
            int totalScore,
            int starRating,
            int crashCount,
            int elapsedTicks,
            uint finalHash,
            bool allFourTricksLanded,
            bool badLandingLostScore)
        {
            Completed = completed;
            TotalScore = totalScore;
            StarRating = starRating;
            CrashCount = crashCount;
            ElapsedTicks = elapsedTicks;
            FinalHash = finalHash;
            AllFourTricksLanded = allFourTricksLanded;
            BadLandingLostScore = badLandingLostScore;
        }

        public bool Completed { get; }

        public int TotalScore { get; }

        public int StarRating { get; }

        public int CrashCount { get; }

        public int ElapsedTicks { get; }

        public uint FinalHash { get; }

        public bool AllFourTricksLanded { get; }

        public bool BadLandingLostScore { get; }
    }

    /// <summary>設定アセットが完走可能かつ 4 種トリック・着地失敗を満たすか検証する。</summary>
    public static class SnowboardPlayability
    {
        public static PlayabilityReport Verify(SnowboardConfig config, uint seed = 82001u)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            // 1. クリーン完走＋4 種トリック成功検証
            var flow = new SnowboardFlow(config, seed);
            flow.StartRun(seed);
            var pilot = new SnowboardPilot(PilotMode.CleanTrickRun);
            var performedTricks = new HashSet<TrickKind>();
            var landedTricks = new HashSet<TrickKind>();
            var currentAirTricks = new List<TrickKind>();

            var maxTicks = flow.Rules.TimeLimitTicks + 10;
            for (var i = 0; i < maxTicks && flow.Screen == AppScreen.Playing; i++)
            {
                var cmd = pilot.Decide(flow.Run);
                flow.StepSingleTick(cmd);

                for (var e = 0; e < flow.FrameEvents.Count; e++)
                {
                    var ev = flow.FrameEvents[e];
                    if (ev.Kind == RunEventKind.TrickPerformed)
                    {
                        performedTricks.Add(ev.Trick);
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

            var allFour = landedTricks.Contains(TrickKind.IndyGrab)
                && landedTricks.Contains(TrickKind.MethodGrab)
                && landedTricks.Contains(TrickKind.Spin360)
                && landedTricks.Contains(TrickKind.Backflip);

            // 2. 着地失敗で保留得点が消える検証
            var badFlow = new SnowboardFlow(config, seed + 100u);
            badFlow.StartRun(seed + 100u);
            var badPilot = new SnowboardPilot(PilotMode.IntentionalBadLanding);
            var badLandingLostScore = false;

            for (var i = 0; i < 600 && badFlow.Screen == AppScreen.Playing; i++)
            {
                var cmd = badPilot.Decide(badFlow.Run);
                badFlow.StepSingleTick(cmd);

                for (var e = 0; e < badFlow.FrameEvents.Count; e++)
                {
                    var ev = badFlow.FrameEvents[e];
                    if (ev.Kind == RunEventKind.LandedCrash && ev.Value > 0 && badFlow.Run.TrickScoreTotal == 0)
                    {
                        badLandingLostScore = true;
                        break;
                    }
                }

                if (badLandingLostScore)
                {
                    break;
                }
            }

            return new PlayabilityReport(
                completed: flow.Run.Outcome == RunOutcome.Completed,
                totalScore: flow.Run.TotalScore,
                starRating: flow.Run.StarRating,
                crashCount: flow.Run.CrashCount,
                elapsedTicks: flow.Run.ElapsedTicks,
                finalHash: flow.Run.ComputeHash(),
                allFourTricksLanded: allFour,
                badLandingLostScore: badLandingLostScore);
        }
    }
}
