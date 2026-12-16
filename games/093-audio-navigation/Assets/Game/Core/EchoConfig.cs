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

        /// <summary>
        /// 反響ピンの再使用待ち（Tick）。前の返り（最も遅い 680ms ＋ 音の長さ 250ms）が鳴り終わるまで
        /// 次を鳴らせないよう、<see cref="MinPingCooldownTicks"/> 以上にする（返りの音が攻略の手掛かりなので打ち切らない）。
        /// </summary>
        public int PingCooldownTicks = 60;

        /// <summary>
        /// 遮蔽と距離で減った後の音量の下限（千分率）。壁越しでも鐘が手掛かりとして残るようにする
        /// （0.55 倍を 8 枚重ねると整数演算で 0 になっていた）。
        /// </summary>
        public int MinGainPermille = 60;

        /// <summary>カットオフの下限（Hz）。鐘の基音 660Hz が残るように、それより少し上に置く。</summary>
        public int MinCutoffHz = 800;

        /// <summary>
        /// 体の半径の上限。操縦役はセルの中心から 512 単位以内で曲がるので、
        /// 幅 1 セル（8192）の通路で曲がれるよう、半径 + 512 がセルの半分（4096）を超えないようにする。
        /// </summary>
        public const int MaxBodyRadius = 3584;

        /// <summary>最も遅い返りが鳴り終わるまでの Tick（60 Tick/秒で切り上げ）。</summary>
        public static int MinPingCooldownTicks => ((Acoustics.LongestEchoMs * 60) + 999) / 1000;

        public EchoConfig Copy() => (EchoConfig)MemberwiseClone();

        public void Validate()
        {
            Check(StageCount is >= 1 and <= 20, nameof(StageCount));
            Check(WalkSpeed is >= 1024 and <= 65536, nameof(WalkSpeed));
            Check(SlowSpeed >= 512 && SlowSpeed <= WalkSpeed, nameof(SlowSpeed));
            Check(BodyRadius >= 256 && BodyRadius <= MaxBodyRadius, nameof(BodyRadius));
            Check(OcclusionGainPermille is >= 1 and <= 1000, nameof(OcclusionGainPermille));
            Check(OpenCutoffHz is >= 1000 and <= 20000, nameof(OpenCutoffHz));
            Check(OcclusionCutoffPermille is >= 1 and <= 1000, nameof(OcclusionCutoffPermille));
            Check(PingCooldownTicks >= MinPingCooldownTicks && PingCooldownTicks <= 600, nameof(PingCooldownTicks));
            Check(MinGainPermille is >= 0 and <= 1000, nameof(MinGainPermille));
            Check(MinCutoffHz >= 200 && MinCutoffHz <= OpenCutoffHz, nameof(MinCutoffHz));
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
            hash.Mix(MinGainPermille);
            hash.Mix(MinCutoffHz);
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
