using System;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>スノーボードのトリック 4 種。</summary>
    public enum TrickKind
    {
        None = 0,
        IndyGrab = 1,
        MethodGrab = 2,
        Spin360 = 3,
        Backflip = 4,
    }

    /// <summary>着地失敗または転倒の原因。</summary>
    public enum LandingFailureReason
    {
        None = 0,
        GrabNotReleased = 1,
        BadPitch = 2,
        BadYaw = 3,
        ObstacleHit = 4,
    }

    /// <summary>
    /// 空中姿勢（Spin / Flip / Grab）と未確定トリック得点の管理。
    /// 接地中はすべての値が初期状態（0 / None）に保たれる。
    /// </summary>
    public sealed class TrickState
    {
        public int AirTicks { get; private set; }

        /// <summary>空中での水平回転角（0 が進行方向正面、FullTurn = 65536）。</summary>
        public int AirYaw { get; private set; }

        /// <summary>空中での縦回転角（0 が水平、後方宙返りは負方向へ回転）。</summary>
        public int AirPitch { get; private set; }

        /// <summary>スピン成立判定用の符号付き回転進捗（±FullTurn で 1 回転成立）。</summary>
        public int SpinProgress { get; private set; }

        /// <summary>フリップ成立判定用の累積回転量（絶対値）。</summary>
        public int CumulativeFlip { get; private set; }

        public int SpinCompletedCount { get; private set; }

        public int FlipCompletedCount { get; private set; }

        /// <summary>現在ホールド中のグラブ種別（None / IndyGrab / MethodGrab）。</summary>
        public TrickKind ActiveGrab { get; private set; }

        /// <summary>現在のグラブの継続 Tick 数。</summary>
        public int GrabHoldTicks { get; private set; }

        /// <summary>現在のグラブで基礎点を付与済みか。</summary>
        public bool GrabScoredInCurrentHold { get; private set; }

        /// <summary>グラブを離してから着地可能姿勢に戻るまでの残り Tick 数。</summary>
        public int GrabRecoveryTicks { get; private set; }

        /// <summary>現在のジャンプで獲得した未確定（保留）得点。着地成功で確定、失敗で 0 に消滅。</summary>
        public int PendingScore { get; private set; }

        /// <summary>現在のジャンプ内で成立したトリック回数。</summary>
        public int TrickCountInAir { get; private set; }

        /// <summary>直近に成立したトリック。</summary>
        public TrickKind LastTrickKind { get; private set; }

        /// <summary>現在コンボ倍率のパーセント表示値（100 = ×1.0、150 = ×1.5、上限 400）。</summary>
        public int ComboMultiplierPercent => Math.Min(400, 100 + (Math.Max(0, TrickCountInAir - 1) * 50));

        /// <summary>現在の空中姿勢が着地可能範囲内にあるか。</summary>
        public bool IsLandingSafe(SnowboardRules rules) => EvaluateLandingFailure(rules) == LandingFailureReason.None;

        /// <summary>現在の空中姿勢での着地失敗理由を判定する（成功なら <see cref="LandingFailureReason.None"/>）。</summary>
        public LandingFailureReason EvaluateLandingFailure(SnowboardRules rules)
        {
            if (rules == null)
            {
                throw new ArgumentNullException(nameof(rules));
            }

            if (ActiveGrab != TrickKind.None || GrabRecoveryTicks > 0)
            {
                return LandingFailureReason.GrabNotReleased;
            }

            if (Vec3i.AngleErrorFromZero(AirPitch) > rules.MaxLandingPitchError)
            {
                return LandingFailureReason.BadPitch;
            }

            if (Vec3i.AngleErrorFromZero(AirYaw) > rules.MaxLandingYawError)
            {
                return LandingFailureReason.BadYaw;
            }

            return LandingFailureReason.None;
        }

        public void Reset()
        {
            AirTicks = 0;
            AirYaw = 0;
            AirPitch = 0;
            SpinProgress = 0;
            CumulativeFlip = 0;
            SpinCompletedCount = 0;
            FlipCompletedCount = 0;
            ActiveGrab = TrickKind.None;
            GrabHoldTicks = 0;
            GrabScoredInCurrentHold = false;
            GrabRecoveryTicks = 0;
            PendingScore = 0;
            TrickCountInAir = 0;
            LastTrickKind = TrickKind.None;
        }

        /// <summary>空中 1 Tick 分の姿勢とトリック判定を更新し、成立したトリックをコールバックで通知する。</summary>
        public void StepAirborne(
            in RiderCommand command,
            SnowboardRules rules,
            Action<TrickKind, int> onTrickScored)
        {
            AirTicks++;

            // 1. スピン（符号付き水平回転進捗：左右往復では成立しない）
            if (command.Steer != 0)
            {
                var deltaYaw = command.Steer * rules.AirSpinRate;
                AirYaw = Trig.Normalize(AirYaw + deltaYaw);
                SpinProgress += deltaYaw;

                while (Math.Abs(SpinProgress) >= Trig.FullTurn)
                {
                    SpinProgress -= Math.Sign(SpinProgress) * Trig.FullTurn;
                    SpinCompletedCount++;
                    var added = AddTrickScore(TrickKind.Spin360, rules.Spin360Score);
                    onTrickScored(TrickKind.Spin360, added);
                }
            }

            // 2. バックフリップ（後方 360° 宙返り）
            if (command.FlipHeld)
            {
                var deltaPitch = rules.AirFlipRate;
                AirPitch = Trig.Normalize(AirPitch - deltaPitch);
                CumulativeFlip += deltaPitch;

                var completed = CumulativeFlip / Trig.FullTurn;
                while (FlipCompletedCount < completed)
                {
                    FlipCompletedCount++;
                    var added = AddTrickScore(TrickKind.Backflip, rules.BackflipScore);
                    onTrickScored(TrickKind.Backflip, added);
                }
            }

            // 3. グラブ（Indy / Method）
            var requestedGrab = TrickKind.None;
            if (ActiveGrab == TrickKind.IndyGrab && command.IndyGrabHeld)
            {
                requestedGrab = TrickKind.IndyGrab;
            }
            else if (ActiveGrab == TrickKind.MethodGrab && command.MethodGrabHeld)
            {
                requestedGrab = TrickKind.MethodGrab;
            }
            else if (command.IndyGrabHeld)
            {
                requestedGrab = TrickKind.IndyGrab;
            }
            else if (command.MethodGrabHeld)
            {
                requestedGrab = TrickKind.MethodGrab;
            }

            if (requestedGrab != TrickKind.None)
            {
                if (ActiveGrab != requestedGrab)
                {
                    ActiveGrab = requestedGrab;
                    GrabHoldTicks = 0;
                    GrabScoredInCurrentHold = false;
                }

                GrabRecoveryTicks = 0;
                GrabHoldTicks++;

                var minHold = requestedGrab == TrickKind.IndyGrab
                    ? rules.IndyGrabMinHoldTicks
                    : rules.MethodGrabMinHoldTicks;
                var baseScore = requestedGrab == TrickKind.IndyGrab
                    ? rules.IndyGrabBaseScore
                    : rules.MethodGrabBaseScore;

                if (!GrabScoredInCurrentHold && GrabHoldTicks >= minHold)
                {
                    GrabScoredInCurrentHold = true;
                    var added = AddTrickScore(requestedGrab, baseScore);
                    onTrickScored(requestedGrab, added);
                }
                else if (GrabScoredInCurrentHold && (GrabHoldTicks - minHold) % 15 == 0)
                {
                    var bonus = requestedGrab == TrickKind.IndyGrab ? 50 : 80;
                    PendingScore += bonus;
                }
            }
            else
            {
                if (ActiveGrab != TrickKind.None)
                {
                    GrabRecoveryTicks = ActiveGrab == TrickKind.IndyGrab
                        ? rules.IndyGrabRecoveryTicks
                        : rules.MethodGrabRecoveryTicks;
                    ActiveGrab = TrickKind.None;
                    GrabHoldTicks = 0;
                    GrabScoredInCurrentHold = false;
                }
                else if (GrabRecoveryTicks > 0)
                {
                    GrabRecoveryTicks--;
                }
            }
        }

        public TrickState Clone() =>
            new()
            {
                AirTicks = AirTicks,
                AirYaw = AirYaw,
                AirPitch = AirPitch,
                SpinProgress = SpinProgress,
                CumulativeFlip = CumulativeFlip,
                SpinCompletedCount = SpinCompletedCount,
                FlipCompletedCount = FlipCompletedCount,
                ActiveGrab = ActiveGrab,
                GrabHoldTicks = GrabHoldTicks,
                GrabScoredInCurrentHold = GrabScoredInCurrentHold,
                GrabRecoveryTicks = GrabRecoveryTicks,
                PendingScore = PendingScore,
                TrickCountInAir = TrickCountInAir,
                LastTrickKind = LastTrickKind,
            };

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(AirTicks);
            hash.Mix(AirYaw);
            hash.Mix(AirPitch);
            hash.Mix(SpinProgress);
            hash.Mix(CumulativeFlip);
            hash.Mix(SpinCompletedCount);
            hash.Mix(FlipCompletedCount);
            hash.Mix((int)ActiveGrab);
            hash.Mix(GrabHoldTicks);
            hash.Mix(GrabScoredInCurrentHold);
            hash.Mix(GrabRecoveryTicks);
            hash.Mix(PendingScore);
            hash.Mix(TrickCountInAir);
            hash.Mix((int)LastTrickKind);
        }

        private int AddTrickScore(TrickKind kind, int baseScore)
        {
            TrickCountInAir++;
            LastTrickKind = kind;
            var multiplier = ComboMultiplierPercent;
            var added = IntMath.RoundDiv((long)baseScore * multiplier, 100);
            PendingScore += added;
            return added;
        }
    }
}
