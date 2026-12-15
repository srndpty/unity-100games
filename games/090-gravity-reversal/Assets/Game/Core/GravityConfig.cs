using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 規則の設定。速度は 1 Tick あたりの移動量、加速度は 1 Tick あたりの速度の変化で、どちらも 1 マスを
    /// <see cref="Units.Tile"/> 等分した整数。向きはローカル（重力から見た右・上）。時間は Tick 数で持つ
    /// （浮動小数点を使わないので Mono と .NET で同じ結果になる）。
    /// </summary>
    [Serializable]
    public sealed class GravityConfig
    {
        /// <summary>1 Tick の移動量の上限。1 マス未満に抑える。</summary>
        public const int MaxSpeed = Units.Tile - 1;

        public const int MaxGraceTicks = 30;
        public const int MaxWaitTicks = 60 * 5;

        /// <summary>姿勢の補正で押し出せる距離の上限（4 px）。</summary>
        public const int MaxPostureNudge = 4 * Units.Pixel;

        public int MoveSpeed = 28;
        public int GroundAccel = 6;
        public int AirAccel = 4;
        public int GroundDecel = 8;
        public int AirDecel = 3;

        /// <summary>重力の向きへの 1 Tick の加速。</summary>
        public int Fall = 4;

        public int MaxFallSpeed = 96;

        /// <summary>跳んだ瞬間の、重力と反対向きの速さ。</summary>
        public int JumpSpeed = 72;

        /// <summary>上昇中にジャンプキーを離したとき、上向きの速さをこの値まで切る（可変ジャンプ）。</summary>
        public int JumpCutSpeed = 24;

        /// <summary>足場を離れてから何 Tick の間、地上のジャンプができるか。</summary>
        public int CoyoteTicks = 6;

        /// <summary>ジャンプキーを押した Tick の後、何 Tick の間ジャンプを待つか。</summary>
        public int JumpBufferTicks = 6;

        /// <summary>
        /// 重力を切り替えたとき、回した体の箱が固体と重なったら押し出す距離の上限（単位）。
        /// 既定の 2 px は、縦長の体（10 × 14 px）を回したときに片側へはみ出す幅で、壁際で切り替えても押し出せる。
        /// </summary>
        public int PostureNudge = 2 * Units.Pixel;

        /// <summary>重力を切り替えてからカメラが回り終えるまでの Tick 数（演出。物理は止めない）。</summary>
        public int TurnTicks = 15;

        /// <summary>倒れてから部屋の始めに戻るまでの Tick 数。</summary>
        public int RespawnTicks = 40;

        public void Validate()
        {
            Require(MoveSpeed, 1, MaxSpeed, nameof(MoveSpeed));
            Require(GroundAccel, 1, MaxSpeed, nameof(GroundAccel));
            Require(AirAccel, 1, MaxSpeed, nameof(AirAccel));
            Require(GroundDecel, 1, MaxSpeed, nameof(GroundDecel));
            Require(AirDecel, 1, MaxSpeed, nameof(AirDecel));
            Require(Fall, 1, MaxSpeed, nameof(Fall));
            Require(MaxFallSpeed, Fall, MaxSpeed, nameof(MaxFallSpeed));
            Require(JumpSpeed, Fall, MaxSpeed, nameof(JumpSpeed));
            Require(JumpCutSpeed, 0, JumpSpeed - 1, nameof(JumpCutSpeed));
            Require(CoyoteTicks, 0, MaxGraceTicks, nameof(CoyoteTicks));
            Require(JumpBufferTicks, 0, MaxGraceTicks, nameof(JumpBufferTicks));
            Require(PostureNudge, 0, MaxPostureNudge, nameof(PostureNudge));
            Require(TurnTicks, 1, MaxWaitTicks, nameof(TurnTicks));
            Require(RespawnTicks, 1, MaxWaitTicks, nameof(RespawnTicks));
        }

        /// <summary>進行中の部屋が設定の書き換えの影響を受けないよう複製する。</summary>
        public GravityConfig Copy() => (GravityConfig)MemberwiseClone();

        /// <summary>規則を決める全ての値の指紋。</summary>
        public uint Fingerprint()
        {
            var hash = StateHash.Start();
            MixInto(ref hash);
            return hash.Value;
        }

        /// <summary>規則を決める値を混ぜる（状態のハッシュにも混ぜる。設定が違えば以後の動きも違う）。</summary>
        public void MixInto(ref StateHash hash)
        {
            hash.Mix(MoveSpeed);
            hash.Mix(GroundAccel);
            hash.Mix(AirAccel);
            hash.Mix(GroundDecel);
            hash.Mix(AirDecel);
            hash.Mix(Fall);
            hash.Mix(MaxFallSpeed);
            hash.Mix(JumpSpeed);
            hash.Mix(JumpCutSpeed);
            hash.Mix(CoyoteTicks);
            hash.Mix(JumpBufferTicks);
            hash.Mix(PostureNudge);
            hash.Mix(TurnTicks);
            hash.Mix(RespawnTicks);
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
