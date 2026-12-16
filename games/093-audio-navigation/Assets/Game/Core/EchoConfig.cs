using System;
using TileMotion;

namespace Game.Core
{
    /// <summary>規則の数値。設定アセットから差し替えられるよう公開フィールドで持つ。</summary>
    [Serializable]
    public sealed class EchoConfig
    {
        /// <summary>問の数。</summary>
        public int StageCount = 5;

        /// <summary>歩く速さ（固定小数点/秒。4096 = 1m）。</summary>
        public int WalkSpeed = 12288;

        /// <summary>ゆっくり歩く速さ。</summary>
        public int SlowSpeed = 6144;

        /// <summary>体の半径（固定小数点）。</summary>
        public int BodyRadius = 1434;

        /// <summary>遮蔽 1 枚あたりの音量倍率（千分率）。</summary>
        public int OcclusionGainPermille = 550;

        /// <summary>遮蔽なしのローパス上限（Hz）。</summary>
        public int OpenCutoffHz = 12000;

        /// <summary>遮蔽 1 枚ごとのカットオフ倍率（千分率）。</summary>
        public int OcclusionCutoffPermille = 450;

        /// <summary>反響ピンの再使用待ち（Tick）。</summary>
        public int PingCooldownTicks = 45;

        public EchoConfig Copy() => (EchoConfig)MemberwiseClone();

        public void Validate()
        {
            Check(StageCount is >= 1 and <= 20, nameof(StageCount));
            Check(WalkSpeed is >= 1024 and <= 65536, nameof(WalkSpeed));
            Check(SlowSpeed >= 512 && SlowSpeed <= WalkSpeed, nameof(SlowSpeed));
            Check(BodyRadius is >= 256 and <= 4096, nameof(BodyRadius));
            Check(OcclusionGainPermille is >= 1 and <= 1000, nameof(OcclusionGainPermille));
            Check(OpenCutoffHz is >= 1000 and <= 20000, nameof(OpenCutoffHz));
            Check(OcclusionCutoffPermille is >= 1 and <= 1000, nameof(OcclusionCutoffPermille));
            Check(PingCooldownTicks is >= 0 and <= 600, nameof(PingCooldownTicks));
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(StageCount);
            hash.Mix(WalkSpeed);
            hash.Mix(SlowSpeed);
            hash.Mix(BodyRadius);
            hash.Mix(OcclusionGainPermille);
            hash.Mix(OpenCutoffHz);
            hash.Mix(OcclusionCutoffPermille);
            hash.Mix(PingCooldownTicks);
        }

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }
}
