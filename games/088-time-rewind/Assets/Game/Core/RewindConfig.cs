using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 規則の設定。速度は 1 Tick あたりの移動量、加速度は 1 Tick あたりの速度の変化で、
    /// どちらも 1 マスを <see cref="Units.Tile"/> 等分した整数。時間は Tick 数で持つ
    /// （浮動小数点を使わないので Mono と .NET で同じ結果になる）。
    /// </summary>
    [Serializable]
    public sealed class RewindConfig
    {
        /// <summary>1 Tick の移動量の上限。1 マス未満に抑える（途中のマスを飛ばさない前提を保つ）。</summary>
        public const int MaxSpeed = Units.Tile - 1;

        public const int MaxGraceTicks = 30;
        public const int MaxTimerTicks = 60 * 60;

        /// <summary>履歴の容量の上限（10 分）。1 Tick ごとに 1 つ写しを持つので、メモリをこの範囲に抑える。</summary>
        public const int MaxHistoryCapacity = 60 * 60 * 10;

        public const int MaxRewindSpeed = 4;

        public int MoveSpeed = 32;
        public int GroundAccel = 6;
        public int AirAccel = 4;
        public int GroundDecel = 8;
        public int AirDecel = 3;
        public int Gravity = 4;
        public int MaxFallSpeed = 96;

        /// <summary>跳んだ瞬間の上向きの速さ。</summary>
        public int JumpSpeed = 80;

        /// <summary>上昇中にジャンプキーを離したとき、上向きの速さをこの値まで切る（可変ジャンプ）。</summary>
        public int JumpCutSpeed = 24;

        /// <summary>足場を離れてから何 Tick の間、地上のジャンプができるか。</summary>
        public int CoyoteTicks = 6;

        /// <summary>ジャンプキーを押した Tick の後、何 Tick の間ジャンプを待つか。</summary>
        public int JumpBufferTicks = 6;

        /// <summary>崩れる床に乗ってから消えるまでの Tick 数。</summary>
        public int CrumbleTicks = 30;

        /// <summary>時限スイッチを押してから時限扉が閉じ始めるまでの Tick 数。</summary>
        public int DoorOpenTicks = 180;

        /// <summary>履歴に持つ写しの数（今の時点を含む）。戻れるのは最大で容量 − 1 Tick 前まで。</summary>
        public int HistoryCapacity = 60 * 60;

        /// <summary>巻き戻しの 1 Tick で戻る世界の Tick 数。</summary>
        public int RewindSpeed = 1;

        public void Validate()
        {
            Require(MoveSpeed, 1, MaxSpeed, nameof(MoveSpeed));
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
            Require(CrumbleTicks, 1, MaxTimerTicks, nameof(CrumbleTicks));
            Require(DoorOpenTicks, 1, MaxTimerTicks, nameof(DoorOpenTicks));
            Require(HistoryCapacity, 1, MaxHistoryCapacity, nameof(HistoryCapacity));
            Require(RewindSpeed, 1, MaxRewindSpeed, nameof(RewindSpeed));
        }

        /// <summary>進行中の問題が設定の書き換えの影響を受けないよう複製する。</summary>
        public RewindConfig Copy() => (RewindConfig)MemberwiseClone();

        /// <summary>規則を決める全ての値の指紋（ログが同じ設定のものかを確かめる）。</summary>
        public uint Fingerprint()
        {
            var hash = StateHash.Start();
            MixInto(ref hash);
            return hash.Value;
        }

        /// <summary>規則を決める値の指紋（状態のハッシュに混ぜる。設定が違えば以後の動きも違う）。</summary>
        public void MixInto(ref StateHash hash)
        {
            hash.Mix(MoveSpeed);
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
            hash.Mix(CrumbleTicks);
            hash.Mix(DoorOpenTicks);
            hash.Mix(HistoryCapacity);
            hash.Mix(RewindSpeed);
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
