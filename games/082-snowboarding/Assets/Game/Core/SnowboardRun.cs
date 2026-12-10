using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// スノーボード 1 回の滑走（ラン）の全状態と固定 Tick シミュレーション。
    /// 斜面法線からの推進力近似、進行方向と速度の整合、空中姿勢・トリック 4 種と着地成否を管理する。
    /// </summary>
    public sealed class SnowboardRun
    {
        private const int AirborneDropThreshold = Vec3i.Meter / 6; // 地形が 17cm 以上急落したら自然離陸
        private const int RiderCollisionRadius = Vec3i.Meter / 2; // ライダーの障害物接触半径 0.5m

        private readonly List<RunEvent> _lastEvents = new();
        private readonly bool[] _gatePassed;
        private readonly bool[] _obstacleTriggered; // 1 ランにつき各障害岩は 1 回だけ転倒（復帰直後の再衝突を防止）
        private bool _wasOnKicker;

        public SnowboardRun(SnowboardRules rules, uint seed)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Seed = seed;
            Surface = new SlopeSurface(rules);
            Trick = new TrickState();

            _gatePassed = new bool[rules.Gates.Count];
            _obstacleTriggered = new bool[rules.Obstacles.Count];

            var startY = Surface.SampleHeight(0, 0);
            Position = new Vec3i(0, startY, 0);
            Velocity = new Vec3i(0, 0, Vec3i.Meter / 8); // 初速 0.125m/tick (約 7.5m/s)
            GroundNormal = Surface.SampleNormal(0, 0);
            HeadingYaw = 0;
            State = RiderState.Grounded;
            Outcome = RunOutcome.InProgress;
            LastFailureReason = LandingFailureReason.None;
        }

        private SnowboardRun(
            SnowboardRules rules,
            uint seed,
            SlopeSurface surface,
            TrickState trick,
            bool[] gatePassed,
            bool[] obstacleTriggered)
        {
            Rules = rules;
            Seed = seed;
            Surface = surface;
            Trick = trick;
            _gatePassed = gatePassed;
            _obstacleTriggered = obstacleTriggered;
        }

        public SnowboardRules Rules { get; }

        public uint Seed { get; }

        public SlopeSurface Surface { get; }

        public TrickState Trick { get; }

        public int ElapsedTicks { get; private set; }

        public int RemainingTicks => Math.Max(0, Rules.TimeLimitTicks - ElapsedTicks);

        public RiderState State { get; private set; }

        public RunOutcome Outcome { get; private set; }

        public bool IsFinished => Outcome != RunOutcome.InProgress;

        public Vec3i Position { get; private set; }

        public Vec3i Velocity { get; private set; }

        /// <summary>直近に評価した足元の斜面法線（Q14）。</summary>
        public Vec3i GroundNormal { get; private set; }

        /// <summary>ボードの進行方向 Yaw 角（0 = +Z 下り方向、正 = +X 右向き）。</summary>
        public int HeadingYaw { get; private set; }

        /// <summary>現在のステア入力（描画のカービングロール用、-1 / 0 / +1）。</summary>
        public int CurrentSteer { get; private set; }

        /// <summary>現在クラウチ中か（描画用）。</summary>
        public bool IsCrouching { get; private set; }

        /// <summary>現在ブレーキ中か（描画用）。</summary>
        public bool IsBraking { get; private set; }

        /// <summary>転倒復帰までの残り Tick 数。</summary>
        public int CrashRecoveryTicks { get; private set; }

        /// <summary>確定済み合計スコア（トリック確定点 + 旗門ボーナス + タイムボーナス）。</summary>
        public int TotalScore { get; private set; }

        /// <summary>トリック着地成功で確定した得点累計。</summary>
        public int TrickScoreTotal { get; private set; }

        /// <summary>旗門通過ボーナス累計。</summary>
        public int GateScoreTotal { get; private set; }

        /// <summary>完走時のタイムボーナス。</summary>
        public int TimeBonusScore { get; private set; }

        /// <summary>直近の転倒で失われた保留得点。</summary>
        public int LastLostScore { get; private set; }

        /// <summary>着地成功したトリックの総数。</summary>
        public int LandedTrickCount { get; private set; }

        /// <summary>転倒回数。</summary>
        public int CrashCount { get; private set; }

        /// <summary>通過した旗門数。</summary>
        public int PassedGateCount { get; private set; }

        /// <summary>直近の失敗・転倒理由。</summary>
        public LandingFailureReason LastFailureReason { get; private set; }

        /// <summary>接地中にトリック入力が拒否された累計回数。</summary>
        public int GroundedTrickRejectionCount { get; private set; }

        /// <summary>直近 1 Tick で発生したイベント列。</summary>
        public IReadOnlyList<RunEvent> LastEvents => _lastEvents;

        /// <summary>現在の進行率（0〜1000 の千分率）。</summary>
        public int ProgressPermille =>
            IntMath.Clamp(IntMath.RoundDiv((long)Position.Z * 1000, Rules.CourseLength), 0, 1000);

        /// <summary>現在速度（km/h の整数近似）。</summary>
        public int SpeedKmh =>
            IntMath.RoundDiv((long)Velocity.Length * SnowboardConfig.TicksPerSecond * 36, Vec3i.Meter * 10);

        /// <summary>完走時の星評価（0〜3）。未完走時は 0。</summary>
        public int StarRating
        {
            get
            {
                if (Outcome != RunOutcome.Completed)
                {
                    return 0;
                }

                if (TotalScore >= Rules.Star3ScoreThreshold && CrashCount == 0)
                {
                    return 3;
                }

                if (TotalScore >= Rules.Star2ScoreThreshold)
                {
                    return 2;
                }

                return 1;
            }
        }

        public bool IsGatePassed(int index) =>
            index >= 0 && index < _gatePassed.Length && _gatePassed[index];

        /// <summary>1 Tick 分のシミュレーションを進める。</summary>
        public void Step(in RiderCommand command)
        {
            _lastEvents.Clear();

            // 終了後の操作は完全に無視する。
            if (IsFinished)
            {
                return;
            }

            ElapsedTicks++;
            CurrentSteer = command.Steer;
            IsCrouching = State == RiderState.Grounded && command.Crouch && !command.Brake;
            IsBraking = State == RiderState.Grounded && command.Brake;

            var prevPos = Position;

            switch (State)
            {
                case RiderState.Grounded:
                    StepGrounded(command);
                    break;
                case RiderState.Airborne:
                    StepAirborne(command);
                    break;
                case RiderState.Crashed:
                    StepCrashed();
                    break;
                default:
                    break;
            }

            CheckGates(prevPos, Position);
            if (State == RiderState.Grounded)
            {
                CheckObstacles(prevPos, Position);
            }

            // ゴール判定（完走）
            if (Position.Z >= Rules.CourseLength)
            {
                FinishCompleted();
                return;
            }

            // 制限時間切れ判定（敗北）
            if (ElapsedTicks >= Rules.TimeLimitTicks)
            {
                FinishTimeExpired();
            }
        }

        /// <summary>現在の全状態から決定論的ハッシュ値を計算する（.NET / Mono 一致）。</summary>
        public uint ComputeHash()
        {
            var hash = StateHash.Start();
            hash.Mix(Rules.Fingerprint);
            hash.Mix(Seed);
            hash.Mix(ElapsedTicks);
            hash.Mix((int)State);
            hash.Mix((int)Outcome);
            Position.MixInto(ref hash);
            Velocity.MixInto(ref hash);
            GroundNormal.MixInto(ref hash);
            hash.Mix(HeadingYaw);
            hash.Mix(CrashRecoveryTicks);
            hash.Mix(TotalScore);
            hash.Mix(TrickScoreTotal);
            hash.Mix(GateScoreTotal);
            hash.Mix(TimeBonusScore);
            hash.Mix(LastLostScore);
            hash.Mix(LandedTrickCount);
            hash.Mix(CrashCount);
            hash.Mix(PassedGateCount);
            hash.Mix((int)LastFailureReason);
            hash.Mix(GroundedTrickRejectionCount);
            hash.Mix(_wasOnKicker);
            Trick.MixInto(ref hash);

            for (var i = 0; i < _gatePassed.Length; i++)
            {
                hash.Mix(_gatePassed[i]);
            }

            for (var i = 0; i < _obstacleTriggered.Length; i++)
            {
                hash.Mix(_obstacleTriggered[i]);
            }

            return hash.Value;
        }

        /// <summary>現在のラン状態を完全に複製する。</summary>
        public SnowboardRun Clone()
        {
            var gatesCopy = new bool[_gatePassed.Length];
            Array.Copy(_gatePassed, gatesCopy, _gatePassed.Length);

            var obsCopy = new bool[_obstacleTriggered.Length];
            Array.Copy(_obstacleTriggered, obsCopy, _obstacleTriggered.Length);

            var copy = new SnowboardRun(Rules, Seed, Surface, Trick.Clone(), gatesCopy, obsCopy)
            {
                ElapsedTicks = ElapsedTicks,
                State = State,
                Outcome = Outcome,
                Position = Position,
                Velocity = Velocity,
                GroundNormal = GroundNormal,
                HeadingYaw = HeadingYaw,
                CurrentSteer = CurrentSteer,
                IsCrouching = IsCrouching,
                IsBraking = IsBraking,
                CrashRecoveryTicks = CrashRecoveryTicks,
                TotalScore = TotalScore,
                TrickScoreTotal = TrickScoreTotal,
                GateScoreTotal = GateScoreTotal,
                TimeBonusScore = TimeBonusScore,
                LastLostScore = LastLostScore,
                LandedTrickCount = LandedTrickCount,
                CrashCount = CrashCount,
                PassedGateCount = PassedGateCount,
                LastFailureReason = LastFailureReason,
                GroundedTrickRejectionCount = GroundedTrickRejectionCount,
                _wasOnKicker = _wasOnKicker,
            };
            copy._lastEvents.AddRange(_lastEvents);
            return copy;
        }

        private void StepGrounded(in RiderCommand command)
        {
            // 接地中は空中トリック入力を拒否し、TrickState を一切変更しない。
            if (command.HasAirTrickRequest)
            {
                GroundedTrickRejectionCount++;
                var rejectedKind = command.IndyGrabHeld
                    ? TrickKind.IndyGrab
                    : command.MethodGrabHeld ? TrickKind.MethodGrab : TrickKind.Backflip;
                _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.TrickRejectedGrounded, rejectedKind));
            }

            var normal = Surface.SampleNormal(Position.X, Position.Z);
            GroundNormal = normal;
            var onKickerNow = Surface.IsOnKicker(Position.X, Position.Z);

            // 1. 斜面法線から推進力（重力の斜面接線射影）を近似して加算
            var slopeForce = SlopeSurface.ComputeSlopeGravityForce(normal, Rules.GravityPerTick);
            var vel = Velocity + slopeForce;

            // 2. カービング入力でボードの進行方向 HeadingYaw を更新
            if (command.Steer != 0)
            {
                HeadingYaw = IntMath.Clamp(
                    HeadingYaw + (command.Steer * Rules.GroundTurnRate),
                    -Rules.MaxHeadingAngle,
                    Rules.MaxHeadingAngle);
            }

            // 3. ボードの前方方向を斜面に射影して正規化（Q14）
            var horizForward = Vec3i.HorizontalForwardQ14(HeadingYaw);
            var slopeForward = ProjectOntoSlopeQ14(horizForward, normal);

            // 4. 速度の法線成分を除去して斜面接線速度にする
            var tangentVel = RemoveNormalComponent(vel, normal);

            // 5. エッジグリップにより横滑りを抑え、速度を進行方向へ整合させる（アーケード近似モデル：横滑り速度の一部を前方速度へ移す）
            const long q = Vec3i.NormalOne;
            var forwardSpeed = IntMath.RoundDiv(Vec3i.Dot(tangentVel, slopeForward), q);
            if (forwardSpeed < 0)
            {
                forwardSpeed = 0;
            }

            var forwardVec = new Vec3i(
                IntMath.RoundDiv((long)forwardSpeed * slopeForward.X, q),
                IntMath.RoundDiv((long)forwardSpeed * slopeForward.Y, q),
                IntMath.RoundDiv((long)forwardSpeed * slopeForward.Z, q));
            var lateralVec = tangentVel - forwardVec;

            var lateralMag = lateralVec.Length;
            var gripRemoved = IntMath.RoundDiv((long)lateralMag * Rules.EdgeGripPermille, 1000);
            var carvedForwardBoost = IntMath.RoundDiv((long)gripRemoved * Rules.CarveTransferPermille, 1000);
            var remainPermille = 1000 - Rules.EdgeGripPermille;

            var newForwardSpeed = forwardSpeed + carvedForwardBoost;
            var newForwardVec = new Vec3i(
                IntMath.RoundDiv((long)newForwardSpeed * slopeForward.X, q),
                IntMath.RoundDiv((long)newForwardSpeed * slopeForward.Y, q),
                IntMath.RoundDiv((long)newForwardSpeed * slopeForward.Z, q));
            var newLateralVec = new Vec3i(
                IntMath.RoundDiv((long)lateralVec.X * remainPermille, 1000),
                IntMath.RoundDiv((long)lateralVec.Y * remainPermille, 1000),
                IntMath.RoundDiv((long)lateralVec.Z * remainPermille, 1000));

            vel = newForwardVec + newLateralVec;

            // 6. 抵抗（通常 / クラウチ / ブレーキ）と速度上限
            var dragPermille = command.Brake
                ? Rules.BrakeDragPermille
                : command.Crouch ? Rules.CrouchDragPermille : Rules.NormalDragPermille;
            var keepPermille = 1000 - dragPermille;
            vel = new Vec3i(
                IntMath.RoundDiv((long)vel.X * keepPermille, 1000),
                IntMath.RoundDiv((long)vel.Y * keepPermille, 1000),
                IntMath.RoundDiv((long)vel.Z * keepPermille, 1000));

            var maxSpeed = command.Crouch && !command.Brake ? Rules.MaxCrouchSpeed : Rules.MaxNormalSpeed;
            var speed = vel.Length;
            if (speed > maxSpeed && speed > 0)
            {
                vel = new Vec3i(
                    IntMath.RoundDiv((long)vel.X * maxSpeed, speed),
                    IntMath.RoundDiv((long)vel.Y * maxSpeed, speed),
                    IntMath.RoundDiv((long)vel.Z * maxSpeed, speed));
            }

            // 7. ジャンプ入力の処理（離陸）
            if (command.JumpPressed)
            {
                var impulse = Rules.JumpImpulse + (Surface.IsNearKickerLip(Position.X, Position.Z) ? Rules.KickerJumpBoost : 0);
                // 斜面法線と鉛直上の合成方向へジャンプ
                var jumpDir = Vec3i.NormalizeQ14(normal.X, normal.Y + Vec3i.NormalOne, normal.Z, Vec3i.UpNormal);
                vel = new Vec3i(
                    vel.X + IntMath.RoundDiv((long)jumpDir.X * impulse, q),
                    vel.Y + IntMath.RoundDiv((long)jumpDir.Y * impulse, q),
                    vel.Z + IntMath.RoundDiv((long)jumpDir.Z * impulse, q));

                Velocity = vel;
                var nextPos = ClampCourseX(Position + Velocity);
                Position = nextPos;
                EnterAirborne();
                _wasOnKicker = false;
                _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.Jumped, value: impulse));
                return;
            }

            // 8. 位置更新とコース幅クランプ・キッカー自然離陸判定
            Velocity = vel;
            var rawNext = Position + Velocity;
            var clampedNext = ClampCourseX(rawNext);
            if (clampedNext.X != rawNext.X)
            {
                // 雪壁に当たったときは横速度を中央向きに少し減衰反転
                Velocity = new Vec3i(-Velocity.X / 4, Velocity.Y, Velocity.Z);
                HeadingYaw /= 2;
            }

            var nextSurfaceY = Surface.SampleHeight(clampedNext.X, clampedNext.Z);
            var nextOnKicker = Surface.IsOnKicker(clampedNext.X, clampedNext.Z);

            // キッカーリップを抜けて地形が急落した場合は自然に空中へ飛び出す
            if (_wasOnKicker && !nextOnKicker && clampedNext.Y > nextSurfaceY + AirborneDropThreshold)
            {
                // リップから自然な上向き浮力を確保
                if (Velocity.Y < Rules.JumpImpulse / 2)
                {
                    Velocity = new Vec3i(Velocity.X, Rules.JumpImpulse / 2, Velocity.Z);
                }

                Position = clampedNext;
                EnterAirborne();
                _wasOnKicker = false;
                _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.KickerLaunch));
                return;
            }

            // 通常の接地追従
            Position = new Vec3i(clampedNext.X, nextSurfaceY, clampedNext.Z);
            GroundNormal = Surface.SampleNormal(Position.X, Position.Z);
            _wasOnKicker = nextOnKicker;
        }

        private void StepAirborne(in RiderCommand command)
        {
            // 1. 空中姿勢とトリック更新
            Trick.StepAirborne(command, Rules, (trickKind, addedScore) =>
                _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.TrickPerformed, trickKind, value: addedScore)));

            // 2. 重力適用と位置更新（移動区間を 4 サブステップで評価し、上昇中のキッカー・バンク接触も含め雪面への潜り込みを防ぐ）
            var startPos = Position;
            Velocity = new Vec3i(Velocity.X, Velocity.Y - Rules.GravityPerTick, Velocity.Z);
            var rawNext = startPos + Velocity;
            var clampedNext = ClampCourseX(rawNext);
            if (clampedNext.X != rawNext.X)
            {
                Velocity = new Vec3i(-Velocity.X / 4, Velocity.Y, Velocity.Z);
            }

            // 3. 雪面との相対接触判定（d(t) = y(t) - h(x(t), z(t)) <= 0）
            var hitContact = false;
            var contactX = clampedNext.X;
            var contactZ = clampedNext.Z;
            var contactSurfaceY = Surface.SampleHeight(contactX, contactZ);

            if (Trick.AirTicks >= 2)
            {
                const int subSteps = 4;
                for (var s = 1; s <= subSteps; s++)
                {
                    var sx = startPos.X + IntMath.RoundDiv((long)(clampedNext.X - startPos.X) * s, subSteps);
                    var sy = startPos.Y + IntMath.RoundDiv((long)(clampedNext.Y - startPos.Y) * s, subSteps);
                    var sz = startPos.Z + IntMath.RoundDiv((long)(clampedNext.Z - startPos.Z) * s, subSteps);
                    var surfY = Surface.SampleHeight(sx, sz);
                    if (sy <= surfY)
                    {
                        hitContact = true;
                        contactX = sx;
                        contactZ = sz;
                        contactSurfaceY = surfY;
                        break;
                    }
                }
            }
            else if (clampedNext.Y < contactSurfaceY)
            {
                // 離陸直後の 1 Tick 目でも雪面内部に潜らないよう押し出す
                clampedNext = new Vec3i(clampedNext.X, contactSurfaceY, clampedNext.Z);
            }

            if (hitContact)
            {
                Position = new Vec3i(contactX, contactSurfaceY, contactZ);
                GroundNormal = Surface.SampleNormal(Position.X, Position.Z);
                _wasOnKicker = Surface.IsOnKicker(Position.X, Position.Z);

                var failure = Trick.EvaluateLandingFailure(Rules);
                if (failure == LandingFailureReason.None)
                {
                    // 着地成功：保留得点を確定加算
                    var earned = Trick.PendingScore;
                    var tricksLanded = Trick.TrickCountInAir;
                    if (earned > 0)
                    {
                        TotalScore += earned;
                        TrickScoreTotal += earned;
                        LandedTrickCount += tricksLanded;
                    }

                    LastFailureReason = LandingFailureReason.None;
                    Trick.Reset();
                    State = RiderState.Grounded;

                    // 着地時の速度を斜面接線へ射影して滑走継続
                    Velocity = RemoveNormalComponent(Velocity, GroundNormal);
                    if (Velocity.HorizontalLength > Vec3i.Meter / 16)
                    {
                        var velYaw = Trig.Atan2(Velocity.X, Velocity.Z, HeadingYaw);
                        HeadingYaw = IntMath.Clamp(Vec3i.NormalizeSignedAngle(velYaw), -Rules.MaxHeadingAngle, Rules.MaxHeadingAngle);
                    }

                    _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.LandedClean, value: earned));
                }
                else
                {
                    // 着地失敗：保留得点は全額消滅し転倒状態へ
                    var lost = Trick.PendingScore;
                    LastLostScore = lost;
                    LastFailureReason = failure;
                    Trick.Reset();
                    TriggerCrash(failure, lost, RunEventKind.LandedCrash);
                }

                return;
            }

            Position = clampedNext;
        }

        private void StepCrashed()
        {
            // 転倒中は強い摩擦で減速し、斜面に沿って停止する
            var normal = Surface.SampleNormal(Position.X, Position.Z);
            GroundNormal = normal;
            Velocity = new Vec3i(
                IntMath.RoundDiv((long)Velocity.X * 860, 1000),
                0,
                IntMath.RoundDiv((long)Velocity.Z * 860, 1000));

            var next = ClampCourseX(Position + Velocity);
            var surfaceY = Surface.SampleHeight(next.X, next.Z);
            Position = new Vec3i(next.X, surfaceY, next.Z);

            CrashRecoveryTicks--;
            if (CrashRecoveryTicks <= 0)
            {
                // コース安全な姿勢で復帰
                State = RiderState.Grounded;
                HeadingYaw = 0;
                Velocity = new Vec3i(0, 0, Vec3i.Meter / 8);
                _wasOnKicker = Surface.IsOnKicker(Position.X, Position.Z);
                _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.Recovered));
            }
        }

        private void EnterAirborne()
        {
            State = RiderState.Airborne;
            Trick.Reset();
        }

        private void TriggerCrash(LandingFailureReason reason, int lostScore, RunEventKind eventKind)
        {
            CrashCount++;
            State = RiderState.Crashed;
            CrashRecoveryTicks = Rules.CrashRecoveryTicks;
            LastFailureReason = reason;
            Velocity = new Vec3i(Velocity.X / 4, 0, Velocity.Z / 4);
            _lastEvents.Add(new RunEvent(ElapsedTicks, eventKind, failureReason: reason, value: lostScore));
        }

        private void CheckGates(Vec3i prevPos, Vec3i currPos)
        {
            var dz = currPos.Z - prevPos.Z;
            if (dz <= 0)
            {
                return;
            }

            var gates = Rules.Gates;
            for (var i = 0; i < gates.Count; i++)
            {
                if (_gatePassed[i])
                {
                    continue;
                }

                var gate = gates[i];
                if (prevPos.Z < gate.Z && currPos.Z >= gate.Z)
                {
                    // 旗門 Z 座標を横切った瞬間の X 座標を整数交差乗算で厳密判定する
                    long dx = currPos.X - prevPos.X;
                    long tz = gate.Z - prevPos.Z;
                    long crossXNum = ((long)prevPos.X * dz) + (dx * tz);
                    long centerNum = (long)gate.CenterX * dz;
                    long halfWidthNum = (long)gate.HalfWidth * dz;
                    if (Math.Abs(crossXNum - centerNum) <= halfWidthNum)
                    {
                        _gatePassed[i] = true;
                        PassedGateCount++;
                        GateScoreTotal += Rules.GateBonusScore;
                        TotalScore += Rules.GateBonusScore;
                        _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.GatePassed, value: Rules.GateBonusScore));
                    }
                }
            }
        }

        private void CheckObstacles(Vec3i prevPos, Vec3i currPos)
        {
            var startXZ = new Vec2i(prevPos.X, prevPos.Z);
            var endXZ = new Vec2i(currPos.X, currPos.Z);
            var obstacles = Rules.Obstacles;
            for (var i = 0; i < obstacles.Count; i++)
            {
                if (_obstacleTriggered[i])
                {
                    continue;
                }

                var obs = obstacles[i];
                var obsXZ = new Vec2i(obs.CenterX, obs.Z);
                var hitDist = obs.Radius + RiderCollisionRadius;
                if (Sweep.Touches(startXZ, endXZ, obsXZ, obsXZ, hitDist))
                {
                    _obstacleTriggered[i] = true;
                    LastLostScore = 0;
                    TriggerCrash(LandingFailureReason.ObstacleHit, 0, RunEventKind.ObstacleCrash);
                    return;
                }
            }
        }

        private void FinishCompleted()
        {
            // 未着地の空中トリックは確定せず破棄する（着地成功でのみ得点が確定する契約を維持）
            if (State == RiderState.Airborne)
            {
                Trick.Reset();
            }

            var remainingSec = RemainingTicks / SnowboardConfig.TicksPerSecond;
            TimeBonusScore = remainingSec * Rules.TimeBonusPerSecond;
            TotalScore += TimeBonusScore;
            State = RiderState.Finished;
            Outcome = RunOutcome.Completed;
            _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.RunCompleted, value: TotalScore));
        }

        private void FinishTimeExpired()
        {
            Trick.Reset();
            State = RiderState.Finished;
            Outcome = RunOutcome.TimeExpired;
            _lastEvents.Add(new RunEvent(ElapsedTicks, RunEventKind.TimeExpired, value: TotalScore));
        }

        private Vec3i ClampCourseX(Vec3i pos)
        {
            var limit = Rules.HalfWidth - RiderCollisionRadius;
            var clampedX = IntMath.Clamp(pos.X, -limit, limit);
            return clampedX == pos.X ? pos : new Vec3i(clampedX, pos.Y, pos.Z);
        }

        private static Vec3i ProjectOntoSlopeQ14(Vec3i dirQ14, Vec3i normalQ14)
        {
            const long q = Vec3i.NormalOne;
            var dot = IntMath.RoundDiv(Vec3i.Dot(dirQ14, normalQ14), q);
            var px = dirQ14.X - IntMath.RoundDiv((long)dot * normalQ14.X, q);
            var py = dirQ14.Y - IntMath.RoundDiv((long)dot * normalQ14.Y, q);
            var pz = dirQ14.Z - IntMath.RoundDiv((long)dot * normalQ14.Z, q);
            return Vec3i.NormalizeQ14(px, py, pz, dirQ14);
        }

        private static Vec3i RemoveNormalComponent(Vec3i vel, Vec3i normalQ14)
        {
            const long q = Vec3i.NormalOne;
            var vn = IntMath.RoundDiv(Vec3i.Dot(vel, normalQ14), q);
            return new Vec3i(
                vel.X - IntMath.RoundDiv((long)vn * normalQ14.X, q),
                vel.Y - IntMath.RoundDiv((long)vn * normalQ14.Y, q),
                vel.Z - IntMath.RoundDiv((long)vn * normalQ14.Z, q));
        }
    }
}
