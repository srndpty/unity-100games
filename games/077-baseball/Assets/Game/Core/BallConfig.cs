using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 1 試合の規則の値。長さは mm、時間は Tick（1 秒 <see cref="TicksPerSecond"/> Tick）、角度は度、能力は 1〜10。全て整数。
    /// 検証（<see cref="Validate"/>）は積と和を long で数え、打球の速さ・走る速さが 1 Tick の上限に収まることも確かめる。
    /// カウント（4 ボール・3 ストライク・3 アウト）と 1 チーム 3 人は規則の定数で、設定にしない。
    /// </summary>
    [Serializable]
    public sealed class BallConfig
    {
        public const int TicksPerSecond = 60;

        public const int MaxInnings = 9;

        /// <summary>Tick で数える長さの上限（約 10 秒）。</summary>
        public const int MaxDuration = 600;

        /// <summary>1 Tick に動ける長さの上限（mm）。打球・送球・走者・カーソル。</summary>
        public const int MaxSpeed = 2000;

        public int Innings = 3;

        public int StraightTicks = 27;

        public int CurveTicks = 33;

        public int SlowTicks = 40;

        /// <summary>カーブの曲がり（mm、通過点に着く前に途中でずれる量の最大の 4 倍）。</summary>
        public int CurveBreak = 280;

        /// <summary>リリースのゲージが 0 から頂点まで上がる Tick（下がるのも同じ）。</summary>
        public int GaugeRiseTicks = 24;

        /// <summary>ゲージを押さずにこの Tick が過ぎたら、ずれ最大で自動で投げる。</summary>
        public int WindupLimitTicks = 150;

        /// <summary>ずれ最大（ゲージの底）のときのぶれの半径（mm）。</summary>
        public int MaxScatter = 200;

        /// <summary>時機のずれの窓（±Tick）。</summary>
        public int TimingWindow = 4;

        /// <summary>スイングを押してから当たるまでの Tick。</summary>
        public int SwingDelay = 2;

        /// <summary>ミートカーソルの半径（mm）＝ 基本 ＋ ミート × 1 あたり。</summary>
        public int CursorRadiusBase = 80;

        public int CursorRadiusPerMeet = 8;

        /// <summary>カーソルが 1 Tick に動く長さ（mm）。</summary>
        public int CursorSpeed = 22;

        public int ExitSpeedMin = 200;

        /// <summary>最もよい当たりの打球の速さ（mm/Tick）＝ 基本 ＋ パワー × 1 あたり。</summary>
        public int ExitSpeedBase = 420;

        public int ExitSpeedPerPower = 25;

        /// <summary>芯で当てたときの上下の角度（度）。</summary>
        public int LaunchBase = 12;

        /// <summary>カーソルの半径ぶん上下にずれたときに足す角度（度）。</summary>
        public int LaunchPerRadius = 42;

        /// <summary>時機が 1 Tick ずれるごとの左右の角度（度）。</summary>
        public int SprayPerTick = 11;

        /// <summary>打球の左右の角度のばらつき（±度）。</summary>
        public int SpraySpread = 3;

        /// <summary>重力（mm/Tick² の 1000 倍）。9.8 m/s² は 60 Tick/s で 2722。</summary>
        public int GravityMilli = 2722;

        /// <summary>地面を転がるときの減速（mm/Tick² の 1000 倍）。</summary>
        public int RollDecelMilli = 1200;

        /// <summary>フライ・ライナーが落ちた後に残る横の速さ（％）。</summary>
        public int BouncePercent = 50;

        public int FielderSpeed = 110;

        public int FielderReactTicks = 20;

        /// <summary>この高さ（mm）以下の球なら捕れる。</summary>
        public int CatchHeight = 2600;

        public int ThrowSpeed = 500;

        /// <summary>捕ってから投げるまで（返球も）。</summary>
        public int ThrowReleaseTicks = 30;

        /// <summary>走る速さ（mm/Tick）＝ 基本 ＋ 走力 × 1 あたり。</summary>
        public int RunSpeedBase = 110;

        public int RunSpeedPerSpeed = 5;

        /// <summary>打者が打ってから走り出すまで。</summary>
        public int BatterStartTicks = 12;

        /// <summary>次の塁を狙う余裕（球が先に着く Tick より、これだけ早く着けるときだけ進む）。</summary>
        public int ExtraBaseMargin = 20;

        public int PitchResultTicks = 50;

        public int FoulShowTicks = 50;

        public int PlateResultTicks = 80;

        public int ChangeTicks = 100;

        public BallConfig Copy() => (BallConfig)MemberwiseClone();

        public int CursorRadius(int meet) => CursorRadiusBase + (CursorRadiusPerMeet * meet);

        public int ExitSpeedMax(int power) => ExitSpeedBase + (ExitSpeedPerPower * power);

        public int RunSpeed(int speed) => RunSpeedBase + (RunSpeedPerSpeed * speed);

        public int FlightTicks(PitchKind kind) => kind switch
        {
            PitchKind.Straight => StraightTicks,
            PitchKind.Curve => CurveTicks,
            PitchKind.Slow => SlowTicks,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        /// <summary>範囲外なら理由付きの例外。能力の最大（10）で速さの上限を超えないことも確かめる。</summary>
        public void Validate()
        {
            Require(Innings, 1, MaxInnings, nameof(Innings));
            Require(StraightTicks, 6, 120, nameof(StraightTicks));
            Require(CurveTicks, 6, 120, nameof(CurveTicks));
            Require(SlowTicks, 6, 120, nameof(SlowTicks));
            Require(CurveBreak, -2000, 2000, nameof(CurveBreak));
            Require(GaugeRiseTicks, 1, 120, nameof(GaugeRiseTicks));
            Require(WindupLimitTicks, 1, MaxDuration, nameof(WindupLimitTicks));
            Require(MaxScatter, 0, 1000, nameof(MaxScatter));
            Require(TimingWindow, 0, 30, nameof(TimingWindow));
            Require(SwingDelay, 0, 30, nameof(SwingDelay));
            Require(CursorRadiusBase, 1, 1000, nameof(CursorRadiusBase));
            Require(CursorRadiusPerMeet, 0, 100, nameof(CursorRadiusPerMeet));
            Require(CursorSpeed, 1, MaxSpeed, nameof(CursorSpeed));
            Require(ExitSpeedMin, 1, MaxSpeed, nameof(ExitSpeedMin));
            Require(ExitSpeedBase, ExitSpeedMin, MaxSpeed, nameof(ExitSpeedBase));
            Require(ExitSpeedPerPower, 0, MaxSpeed, nameof(ExitSpeedPerPower));
            Require((long)ExitSpeedBase + (ExitSpeedPerPower * (long)BatterData.MaxAbility), ExitSpeedMin, MaxSpeed, "ExitSpeedBase + ExitSpeedPerPower × 10");
            Require(LaunchBase, -80, 80, nameof(LaunchBase));
            Require(LaunchPerRadius, 0, 80, nameof(LaunchPerRadius));
            Require(SprayPerTick, 0, 90, nameof(SprayPerTick));
            Require(SpraySpread, 0, 45, nameof(SpraySpread));
            Require(GravityMilli, 1, 100_000, nameof(GravityMilli));
            Require(RollDecelMilli, 1, 100_000, nameof(RollDecelMilli));
            Require(BouncePercent, 0, 100, nameof(BouncePercent));
            Require(FielderSpeed, 1, MaxSpeed, nameof(FielderSpeed));
            Require(FielderReactTicks, 0, MaxDuration, nameof(FielderReactTicks));
            Require(CatchHeight, 0, 10_000, nameof(CatchHeight));
            Require(ThrowSpeed, 1, MaxSpeed, nameof(ThrowSpeed));
            Require(ThrowReleaseTicks, 0, MaxDuration, nameof(ThrowReleaseTicks));
            Require(RunSpeedBase, 1, MaxSpeed, nameof(RunSpeedBase));
            Require(RunSpeedPerSpeed, 0, MaxSpeed, nameof(RunSpeedPerSpeed));
            Require((long)RunSpeedBase + (RunSpeedPerSpeed * (long)BatterData.MaxAbility), 1, MaxSpeed, "RunSpeedBase + RunSpeedPerSpeed × 10");
            Require(BatterStartTicks, 0, MaxDuration, nameof(BatterStartTicks));
            Require(ExtraBaseMargin, 0, MaxDuration, nameof(ExtraBaseMargin));
            Require(PitchResultTicks, 0, MaxDuration, nameof(PitchResultTicks));
            Require(FoulShowTicks, 0, MaxDuration, nameof(FoulShowTicks));
            Require(PlateResultTicks, 0, MaxDuration, nameof(PlateResultTicks));
            Require(ChangeTicks, 0, MaxDuration, nameof(ChangeTicks));
        }

        /// <summary>全ての値を混ぜる（試合の指紋）。</summary>
        internal void MixInto(ref StateHash hash)
        {
            foreach (var v in new long[]
            {
                Innings, StraightTicks, CurveTicks, SlowTicks, CurveBreak, GaugeRiseTicks, WindupLimitTicks, MaxScatter,
                TimingWindow, SwingDelay, CursorRadiusBase, CursorRadiusPerMeet, CursorSpeed, ExitSpeedMin, ExitSpeedBase, ExitSpeedPerPower,
                LaunchBase, LaunchPerRadius, SprayPerTick, SpraySpread, GravityMilli, RollDecelMilli, BouncePercent,
                FielderSpeed, FielderReactTicks, CatchHeight, ThrowSpeed, ThrowReleaseTicks, RunSpeedBase, RunSpeedPerSpeed,
                BatterStartTicks, ExtraBaseMargin, PitchResultTicks, FoulShowTicks, PlateResultTicks, ChangeTicks,
            })
            {
                hash.Mix(v);
            }
        }

        private static void Require(long value, long min, long max, string name)
        {
            if (value < min || value > max) { throw new ArgumentException($"{name} は {min}〜{max}（{value}）。"); }
        }
    }
}
