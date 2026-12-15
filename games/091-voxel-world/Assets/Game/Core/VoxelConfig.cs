using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 規則の設定。長さは 1 ブロック = <see cref="UnitsPerBlock"/> 単位の整数、速度は 1 Tick あたりの移動量、
    /// 加速度は 1 Tick あたりの速度の変化。時間は Tick 数で持つ（浮動小数点を使わないので Mono と .NET で
    /// 同じ結果になる）。Tick は 60 Hz。
    /// </summary>
    [Serializable]
    public sealed class VoxelConfig
    {
        /// <summary>1 ブロック（1 m）あたりの整数単位。</summary>
        public const int UnitsPerBlock = 4096;

        /// <summary>1 Tick の移動量の上限。1 ブロック未満に抑え、壁をすり抜けないようにする。</summary>
        public const int MaxSpeed = UnitsPerBlock - 1;

        public const int MaxGraceTicks = 30;
        public const int MaxRepeatTicks = 60;
        public const int MaxReachUnits = 16 * UnitsPerBlock;
        public const int MaxPlaceGoal = 10000;

        /// <summary>歩く速さ（約 4.3 m/s）。</summary>
        public int WalkSpeed = 294;

        public int GroundAccel = 60;
        public int AirAccel = 18;
        public int GroundDecel = 70;
        public int AirDecel = 6;

        /// <summary>落下の加速（約 28 m/s²）。</summary>
        public int Gravity = 32;

        public int MaxFallSpeed = 2400;

        /// <summary>跳んだ瞬間の上向きの速さ。1 ブロックと少しを跳び越えられる。</summary>
        public int JumpSpeed = 620;

        /// <summary>上昇中にジャンプキーを離したとき、上向きの速さをこの値まで切る（可変ジャンプ）。</summary>
        public int JumpCutSpeed = 220;

        /// <summary>足場を離れてから何 Tick の間、地上のジャンプができるか。</summary>
        public int CoyoteTicks = 6;

        /// <summary>ジャンプキーを押した Tick の後、何 Tick の間ジャンプを待つか。</summary>
        public int JumpBufferTicks = 6;

        /// <summary>採掘・設置の届く距離（6 m）。</summary>
        public int ReachUnits = 6 * UnitsPerBlock;

        /// <summary>採掘・設置のキーを押し続けたときの繰り返し間隔。</summary>
        public int EditRepeatTicks = 10;

        /// <summary>目標の 1 つ「ブロックを置く」の個数。</summary>
        public int PlaceGoalCount = 20;

        public void Validate()
        {
            Require(WalkSpeed, 1, MaxSpeed, nameof(WalkSpeed));
            Require(GroundAccel, 1, MaxSpeed, nameof(GroundAccel));
            Require(AirAccel, 1, MaxSpeed, nameof(AirAccel));
            Require(GroundDecel, 1, MaxSpeed, nameof(GroundDecel));
            Require(AirDecel, 1, MaxSpeed, nameof(AirDecel));
            Require(Gravity, 1, MaxSpeed, nameof(Gravity));
            Require(MaxFallSpeed, Gravity, MaxSpeed, nameof(MaxFallSpeed));
            Require(JumpSpeed, Gravity, MaxSpeed, nameof(JumpSpeed));
            Require(JumpCutSpeed, 0, JumpSpeed - 1, nameof(JumpCutSpeed));
            Require(CoyoteTicks, 0, MaxGraceTicks, nameof(CoyoteTicks));
            Require(JumpBufferTicks, 0, MaxGraceTicks, nameof(JumpBufferTicks));
            Require(ReachUnits, UnitsPerBlock, MaxReachUnits, nameof(ReachUnits));
            Require(EditRepeatTicks, 1, MaxRepeatTicks, nameof(EditRepeatTicks));
            Require(PlaceGoalCount, 1, MaxPlaceGoal, nameof(PlaceGoalCount));
        }

        /// <summary>進行中の世界が設定の書き換えの影響を受けないよう複製する。</summary>
        public VoxelConfig Copy() => (VoxelConfig)MemberwiseClone();

        /// <summary>規則を決める全ての値の指紋（セーブの照合に使う）。</summary>
        public uint Fingerprint()
        {
            var hash = StateHash.Start();
            MixInto(ref hash);
            return hash.Value;
        }

        /// <summary>規則を決める値を混ぜる（状態のハッシュにも混ぜる。設定が違えば以後の動きも違う）。</summary>
        public void MixInto(ref StateHash hash)
        {
            hash.Mix(WalkSpeed);
            hash.Mix(GroundAccel);
            hash.Mix(AirAccel);
            hash.Mix(GroundDecel);
            hash.Mix(AirDecel);
            hash.Mix(Gravity);
            hash.Mix(MaxFallSpeed);
            hash.Mix(JumpSpeed);
            hash.Mix(JumpCutSpeed);
            hash.Mix(CoyoteTicks);
            hash.Mix(JumpBufferTicks);
            hash.Mix(ReachUnits);
            hash.Mix(EditRepeatTicks);
            hash.Mix(PlaceGoalCount);
        }

        private static void Require(int value, int min, int max, string name)
        {
            if (value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(name, value, $"{min}〜{max} の範囲で指定してください。");
            }
        }
    }
}
