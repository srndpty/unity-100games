using System;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>キッカー（ジャンプ台）の配置定義。</summary>
    public readonly struct KickerSpec : IEquatable<KickerSpec>
    {
        public KickerSpec(int centerX, int halfWidth, int startZ, int lipZ, int height)
        {
            CenterX = centerX;
            HalfWidth = halfWidth;
            StartZ = startZ;
            LipZ = lipZ;
            Height = height;
        }

        public int CenterX { get; }

        public int HalfWidth { get; }

        public int StartZ { get; }

        public int LipZ { get; }

        public int Height { get; }

        public static bool operator ==(KickerSpec left, KickerSpec right) => left.Equals(right);

        public static bool operator !=(KickerSpec left, KickerSpec right) => !left.Equals(right);

        public bool Equals(KickerSpec other) =>
            CenterX == other.CenterX && HalfWidth == other.HalfWidth
            && StartZ == other.StartZ && LipZ == other.LipZ && Height == other.Height;

        public override bool Equals(object? obj) => obj is KickerSpec other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(CenterX, HalfWidth, StartZ, LipZ, Height);

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(CenterX);
            hash.Mix(HalfWidth);
            hash.Mix(StartZ);
            hash.Mix(LipZ);
            hash.Mix(Height);
        }
    }

    /// <summary>スラローム旗門（ボーナスゲート）の配置定義。</summary>
    public readonly struct GateSpec : IEquatable<GateSpec>
    {
        public GateSpec(int centerX, int halfWidth, int z)
        {
            CenterX = centerX;
            HalfWidth = halfWidth;
            Z = z;
        }

        public int CenterX { get; }

        public int HalfWidth { get; }

        public int Z { get; }

        public static bool operator ==(GateSpec left, GateSpec right) => left.Equals(right);

        public static bool operator !=(GateSpec left, GateSpec right) => !left.Equals(right);

        public bool Equals(GateSpec other) =>
            CenterX == other.CenterX && HalfWidth == other.HalfWidth && Z == other.Z;

        public override bool Equals(object? obj) => obj is GateSpec other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(CenterX, HalfWidth, Z);

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(CenterX);
            hash.Mix(HalfWidth);
            hash.Mix(Z);
        }
    }

    /// <summary>コース上の障害岩の配置定義。</summary>
    public readonly struct ObstacleSpec : IEquatable<ObstacleSpec>
    {
        public ObstacleSpec(int centerX, int z, int radius)
        {
            CenterX = centerX;
            Z = z;
            Radius = radius;
        }

        public int CenterX { get; }

        public int Z { get; }

        public int Radius { get; }

        public static bool operator ==(ObstacleSpec left, ObstacleSpec right) => left.Equals(right);

        public static bool operator !=(ObstacleSpec left, ObstacleSpec right) => !left.Equals(right);

        public bool Equals(ObstacleSpec other) =>
            CenterX == other.CenterX && Z == other.Z && Radius == other.Radius;

        public override bool Equals(object? obj) => obj is ObstacleSpec other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(CenterX, Z, Radius);

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(CenterX);
            hash.Mix(Z);
            hash.Mix(Radius);
        }
    }

    /// <summary>
    /// スノーボードの設定値（Unity シリアライズのため公開フィールド）。
    /// 実行時は <see cref="BuildRules"/> で検証済みの不変 <see cref="SnowboardRules"/> を構築して使用する。
    /// </summary>
    [Serializable]
    public sealed class SnowboardConfig
    {
        /// <summary>固定更新レート（Tick/秒）。</summary>
        public const int TicksPerSecond = 60;

        /// <summary>コース全長（メートル）。</summary>
        public int CourseLengthMeters = 480;

        /// <summary>コース半幅（メートル）。</summary>
        public int HalfWidthMeters = 14;

        /// <summary>バンク開始位置（中央からの距離・メートル）。</summary>
        public int FlatHalfWidthMeters = 10;

        /// <summary>制限時間（Tick、既定 90 秒 = 5400 Tick）。</summary>
        public int TimeLimitTicks = 5400;

        /// <summary>重力加速度（単位/Tick^2、1m=4096、60Hz で 20 ≒ 17.6 m/s^2）。</summary>
        public int GravityPerTick = 20;

        /// <summary>通常滑走時の速度上限（単位/Tick、1536 ≒ 22.5 m/s = 81 km/h）。</summary>
        public int MaxNormalSpeed = 1536;

        /// <summary>クラウチ（前傾）時の速度上限（単位/Tick、1880 ≒ 27.5 m/s = 99 km/h）。</summary>
        public int MaxCrouchSpeed = 1880;

        /// <summary>通常滑走時の空気・雪面抵抗（千分率、毎 Tick 残る割合を 1000 - Drag で計算）。</summary>
        public int NormalDragPermille = 2;

        /// <summary>クラウチ時の抵抗（千分率）。</summary>
        public int CrouchDragPermille = 1;

        /// <summary>ブレーキ時の抵抗（千分率）。</summary>
        public int BrakeDragPermille = 28;

        /// <summary>カービング時のエッジグリップ率（千分率、横滑りのうち取り除く割合）。</summary>
        public int EdgeGripPermille = 880;

        /// <summary>エッジグリップで取り除いた横滑りエネルギーのうち前方へ変換する割合（千分率）。</summary>
        public int CarveTransferPermille = 720;

        /// <summary>接地カービングの旋回速度（整数角度/Tick、1° ≒ 182）。</summary>
        public int GroundTurnRate = 210;

        /// <summary>接地時の最大進行角（整数角度、既定 ±68° ≒ 12379）。</summary>
        public int MaxHeadingAngle = 12379;

        /// <summary>平地・通常斜面からのジャンプ初速（単位/Tick、640 ≒ 9.4 m/s）。</summary>
        public int JumpImpulse = 640;

        /// <summary>キッカー上でのジャンプ追加ブースト（単位/Tick）。</summary>
        public int KickerJumpBoost = 220;

        /// <summary>空中スピン速度（整数角度/Tick、1280 で 360° ≒ 51 Tick）。</summary>
        public int AirSpinRate = 1280;

        /// <summary>空中バックフリップ速度（整数角度/Tick、1365 で 360° ≒ 48 Tick）。</summary>
        public int AirFlipRate = 1365;

        /// <summary>着地成功とみなす Pitch 許容誤差（整数角度、35° ≒ 6372）。</summary>
        public int MaxLandingPitchError = 6372;

        /// <summary>着地成功とみなす Yaw 許容誤差（整数角度、45° = 8192）。</summary>
        public int MaxLandingYawError = 8192;

        /// <summary>転倒後の復帰硬直時間（Tick、既定 1.5 秒 = 90 Tick）。</summary>
        public int CrashRecoveryTicks = 90;

        /// <summary>Indy Grab の基礎点。</summary>
        public int IndyGrabBaseScore = 300;

        /// <summary>Indy Grab の成立必要ホールド時間（Tick）。</summary>
        public int IndyGrabMinHoldTicks = 8;

        /// <summary>Indy Grab を離してから着地可能になるまでの復帰時間（Tick）。</summary>
        public int IndyGrabRecoveryTicks = 8;

        /// <summary>Method Grab の基礎点。</summary>
        public int MethodGrabBaseScore = 500;

        /// <summary>Method Grab の成立必要ホールド時間（Tick）。</summary>
        public int MethodGrabMinHoldTicks = 12;

        /// <summary>Method Grab を離してから着地可能になるまでの復帰時間（Tick）。</summary>
        public int MethodGrabRecoveryTicks = 12;

        /// <summary>Spin 360 の 1 回転あたり基礎点。</summary>
        public int Spin360Score = 400;

        /// <summary>Backflip の 1 回転あたり基礎点。</summary>
        public int BackflipScore = 600;

        /// <summary>スラローム旗門通過ボーナス点。</summary>
        public int GateBonusScore = 250;

        /// <summary>残り時間 1 秒あたりの完走タイムボーナス点。</summary>
        public int TimeBonusPerSecond = 20;

        /// <summary>星 2 評価のスコア閾値。</summary>
        public int Star2ScoreThreshold = 2500;

        /// <summary>星 3 評価のスコア閾値（転倒 0 が追加条件）。</summary>
        public int Star3ScoreThreshold = 5000;

        public SnowboardConfig Clone() => (SnowboardConfig)MemberwiseClone();

        public SnowboardRules BuildRules()
        {
            Validate();
            return new SnowboardRules(this);
        }

        public void Validate()
        {
            RequireRange(CourseLengthMeters, 440, 520, nameof(CourseLengthMeters));
            RequireRange(HalfWidthMeters, 12, 16, nameof(HalfWidthMeters));
            RequireRange(FlatHalfWidthMeters, 8, HalfWidthMeters - 2, nameof(FlatHalfWidthMeters));
            RequireRange(TimeLimitTicks, TicksPerSecond * 15, TicksPerSecond * 600, nameof(TimeLimitTicks));

            RequireRange(GravityPerTick, 4, 64, nameof(GravityPerTick));
            RequireRange(MaxNormalSpeed, 400, 4096, nameof(MaxNormalSpeed));
            RequireRange(MaxCrouchSpeed, MaxNormalSpeed, 5000, nameof(MaxCrouchSpeed));
            RequireRange(NormalDragPermille, 1, 100, nameof(NormalDragPermille));
            RequireRange(CrouchDragPermille, 0, NormalDragPermille, nameof(CrouchDragPermille));
            RequireRange(BrakeDragPermille, NormalDragPermille + 1, 400, nameof(BrakeDragPermille));
            RequireRange(EdgeGripPermille, 200, 1000, nameof(EdgeGripPermille));
            RequireRange(CarveTransferPermille, 0, 1000, nameof(CarveTransferPermille));
            RequireRange(GroundTurnRate, 40, 1000, nameof(GroundTurnRate));
            RequireRange(MaxHeadingAngle, 4000, 15000, nameof(MaxHeadingAngle));

            RequireRange(JumpImpulse, 150, 2000, nameof(JumpImpulse));
            RequireRange(KickerJumpBoost, 0, 1000, nameof(KickerJumpBoost));
            RequireRange(AirSpinRate, 300, 4000, nameof(AirSpinRate));
            RequireRange(AirFlipRate, 300, 4000, nameof(AirFlipRate));
            RequireRange(MaxLandingPitchError, 1800, 14000, nameof(MaxLandingPitchError));
            RequireRange(MaxLandingYawError, 1800, 14000, nameof(MaxLandingYawError));
            RequireRange(CrashRecoveryTicks, 15, 300, nameof(CrashRecoveryTicks));

            RequireRange(IndyGrabBaseScore, 50, 10000, nameof(IndyGrabBaseScore));
            RequireRange(IndyGrabMinHoldTicks, 2, 60, nameof(IndyGrabMinHoldTicks));
            RequireRange(IndyGrabRecoveryTicks, 1, 40, nameof(IndyGrabRecoveryTicks));
            RequireRange(MethodGrabBaseScore, IndyGrabBaseScore, 15000, nameof(MethodGrabBaseScore));
            RequireRange(MethodGrabMinHoldTicks, 2, 60, nameof(MethodGrabMinHoldTicks));
            RequireRange(MethodGrabRecoveryTicks, 1, 40, nameof(MethodGrabRecoveryTicks));
            RequireRange(Spin360Score, 50, 10000, nameof(Spin360Score));
            RequireRange(BackflipScore, 50, 15000, nameof(BackflipScore));
            RequireRange(GateBonusScore, 0, 5000, nameof(GateBonusScore));
            RequireRange(TimeBonusPerSecond, 0, 500, nameof(TimeBonusPerSecond));
            RequireRange(Star2ScoreThreshold, 100, 100000, nameof(Star2ScoreThreshold));
            RequireRange(Star3ScoreThreshold, Star2ScoreThreshold + 1, 200000, nameof(Star3ScoreThreshold));
        }

        private static void RequireRange(int value, int min, int max, string name)
        {
            if (value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(name, value, $"{name} は {min}〜{max} の範囲にしてください。");
            }
        }
    }

    /// <summary>検証済みの不変ルール定義。</summary>
    public sealed class SnowboardRules
    {
        public SnowboardRules(SnowboardConfig source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            source.Validate();

            CourseLength = source.CourseLengthMeters * Vec3i.Meter;
            HalfWidth = source.HalfWidthMeters * Vec3i.Meter;
            FlatHalfWidth = source.FlatHalfWidthMeters * Vec3i.Meter;
            TimeLimitTicks = source.TimeLimitTicks;

            GravityPerTick = source.GravityPerTick;
            MaxNormalSpeed = source.MaxNormalSpeed;
            MaxCrouchSpeed = source.MaxCrouchSpeed;
            NormalDragPermille = source.NormalDragPermille;
            CrouchDragPermille = source.CrouchDragPermille;
            BrakeDragPermille = source.BrakeDragPermille;
            EdgeGripPermille = source.EdgeGripPermille;
            CarveTransferPermille = source.CarveTransferPermille;
            GroundTurnRate = source.GroundTurnRate;
            MaxHeadingAngle = source.MaxHeadingAngle;

            JumpImpulse = source.JumpImpulse;
            KickerJumpBoost = source.KickerJumpBoost;
            AirSpinRate = source.AirSpinRate;
            AirFlipRate = source.AirFlipRate;
            MaxLandingPitchError = source.MaxLandingPitchError;
            MaxLandingYawError = source.MaxLandingYawError;
            CrashRecoveryTicks = source.CrashRecoveryTicks;

            IndyGrabBaseScore = source.IndyGrabBaseScore;
            IndyGrabMinHoldTicks = source.IndyGrabMinHoldTicks;
            IndyGrabRecoveryTicks = source.IndyGrabRecoveryTicks;
            MethodGrabBaseScore = source.MethodGrabBaseScore;
            MethodGrabMinHoldTicks = source.MethodGrabMinHoldTicks;
            MethodGrabRecoveryTicks = source.MethodGrabRecoveryTicks;
            Spin360Score = source.Spin360Score;
            BackflipScore = source.BackflipScore;
            GateBonusScore = source.GateBonusScore;
            TimeBonusPerSecond = source.TimeBonusPerSecond;
            Star2ScoreThreshold = source.Star2ScoreThreshold;
            Star3ScoreThreshold = source.Star3ScoreThreshold;

            Kickers = Array.AsReadOnly(BuildDefaultKickers());
            Gates = Array.AsReadOnly(BuildDefaultGates());
            Obstacles = Array.AsReadOnly(BuildDefaultObstacles());
            Fingerprint = ComputeFingerprint();
        }

        public int CourseLength { get; }

        public int HalfWidth { get; }

        public int FlatHalfWidth { get; }

        public int TimeLimitTicks { get; }

        public int GravityPerTick { get; }

        public int MaxNormalSpeed { get; }

        public int MaxCrouchSpeed { get; }

        public int NormalDragPermille { get; }

        public int CrouchDragPermille { get; }

        public int BrakeDragPermille { get; }

        public int EdgeGripPermille { get; }

        public int CarveTransferPermille { get; }

        public int GroundTurnRate { get; }

        public int MaxHeadingAngle { get; }

        public int JumpImpulse { get; }

        public int KickerJumpBoost { get; }

        public int AirSpinRate { get; }

        public int AirFlipRate { get; }

        public int MaxLandingPitchError { get; }

        public int MaxLandingYawError { get; }

        public int CrashRecoveryTicks { get; }

        public int IndyGrabBaseScore { get; }

        public int IndyGrabMinHoldTicks { get; }

        public int IndyGrabRecoveryTicks { get; }

        public int MethodGrabBaseScore { get; }

        public int MethodGrabMinHoldTicks { get; }

        public int MethodGrabRecoveryTicks { get; }

        public int Spin360Score { get; }

        public int BackflipScore { get; }

        public int GateBonusScore { get; }

        public int TimeBonusPerSecond { get; }

        public int Star2ScoreThreshold { get; }

        public int Star3ScoreThreshold { get; }

        public IReadOnlyList<KickerSpec> Kickers { get; }

        public IReadOnlyList<GateSpec> Gates { get; }

        public IReadOnlyList<ObstacleSpec> Obstacles { get; }

        public uint Fingerprint { get; }

        private static KickerSpec[] BuildDefaultKickers()
        {
            const int m = Vec3i.Meter;
            return new[]
            {
                new KickerSpec(0, (int)(3.5f * m), 70 * m, 82 * m, (int)(2.4f * m)),
                new KickerSpec((int)(-3.5f * m), (int)(3.5f * m), 140 * m, 152 * m, (int)(2.8f * m)),
                new KickerSpec(3 * m, 4 * m, 215 * m, 230 * m, (int)(3.5f * m)),
                new KickerSpec(0, 4 * m, 295 * m, 310 * m, (int)(3.6f * m)),
                new KickerSpec(-2 * m, (int)(3.5f * m), 380 * m, 393 * m, 3 * m),
            };
        }

        private static GateSpec[] BuildDefaultGates()
        {
            const int m = Vec3i.Meter;
            return new[]
            {
                new GateSpec(0, 4 * m, 45 * m),
                new GateSpec((int)(3.5f * m), (int)(3.5f * m), 115 * m),
                new GateSpec((int)(-3.5f * m), (int)(3.5f * m), 185 * m),
                new GateSpec((int)(3.5f * m), (int)(3.5f * m), 265 * m),
                new GateSpec(-3 * m, (int)(3.5f * m), 345 * m),
                new GateSpec(0, 4 * m, 435 * m),
            };
        }

        private static ObstacleSpec[] BuildDefaultObstacles()
        {
            const int m = Vec3i.Meter;
            return new[]
            {
                new ObstacleSpec((int)(4.5f * m), 130 * m, (int)(1.3f * m)),
                new ObstacleSpec(-4 * m, 250 * m, (int)(1.3f * m)),
                new ObstacleSpec(4 * m, 360 * m, (int)(1.3f * m)),
            };
        }

        private uint ComputeFingerprint()
        {
            var hash = StateHash.Start();
            hash.Mix(CourseLength);
            hash.Mix(HalfWidth);
            hash.Mix(FlatHalfWidth);
            hash.Mix(TimeLimitTicks);
            hash.Mix(GravityPerTick);
            hash.Mix(MaxNormalSpeed);
            hash.Mix(MaxCrouchSpeed);
            hash.Mix(NormalDragPermille);
            hash.Mix(CrouchDragPermille);
            hash.Mix(BrakeDragPermille);
            hash.Mix(EdgeGripPermille);
            hash.Mix(CarveTransferPermille);
            hash.Mix(GroundTurnRate);
            hash.Mix(MaxHeadingAngle);
            hash.Mix(JumpImpulse);
            hash.Mix(KickerJumpBoost);
            hash.Mix(AirSpinRate);
            hash.Mix(AirFlipRate);
            hash.Mix(MaxLandingPitchError);
            hash.Mix(MaxLandingYawError);
            hash.Mix(CrashRecoveryTicks);
            hash.Mix(IndyGrabBaseScore);
            hash.Mix(IndyGrabMinHoldTicks);
            hash.Mix(IndyGrabRecoveryTicks);
            hash.Mix(MethodGrabBaseScore);
            hash.Mix(MethodGrabMinHoldTicks);
            hash.Mix(MethodGrabRecoveryTicks);
            hash.Mix(Spin360Score);
            hash.Mix(BackflipScore);
            hash.Mix(GateBonusScore);
            hash.Mix(TimeBonusPerSecond);
            hash.Mix(Star2ScoreThreshold);
            hash.Mix(Star3ScoreThreshold);

            for (var i = 0; i < Kickers.Count; i++)
            {
                Kickers[i].MixInto(ref hash);
            }

            for (var i = 0; i < Gates.Count; i++)
            {
                Gates[i].MixInto(ref hash);
            }

            for (var i = 0; i < Obstacles.Count; i++)
            {
                Obstacles[i].MixInto(ref hash);
            }

            return hash.Value;
        }
    }
}
