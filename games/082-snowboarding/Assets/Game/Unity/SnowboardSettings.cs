#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 082 スノーボード（SLOPE LINE）の調整用設定アセット。
    /// Inspector から速度・重力・ジャンプ力・トリック得点・音量を調整できる。
    /// </summary>
    [CreateAssetMenu(fileName = "SnowboardSettings", menuName = "Game/Snowboard Settings")]
    public sealed class SnowboardSettings : ScriptableObject
    {
        public SnowboardConfig Config = new();

        [Range(0f, 1f)]
        public float MasterVolume = 0.35f;

        [Range(0, 60)] public int GuardTicks = 15;

        public bool CanRetryWithSpace(double finishedAt, double pressedAt) =>
            pressedAt >= finishedAt + ((double)GuardTicks / SnowboardConfig.TicksPerSecond);

        public void Validate()
        {
            if (Config == null)
            {
                throw new System.InvalidOperationException("SnowboardConfig が未設定です。");
            }

            Config.Validate();
            if (GuardTicks < 0 || GuardTicks > 60) { throw new System.ArgumentOutOfRangeException(nameof(GuardTicks)); }

            if (!float.IsFinite(MasterVolume) || MasterVolume < 0f || MasterVolume > 1f)
            {
                throw new System.ArgumentOutOfRangeException(nameof(MasterVolume), MasterVolume, "音量は 0〜1 の有限値にしてください。");
            }
        }
    }
}
