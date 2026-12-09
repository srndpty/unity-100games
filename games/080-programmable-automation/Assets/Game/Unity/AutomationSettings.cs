#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>Inspector から調整できる作品設定アセット。</summary>
    [CreateAssetMenu(fileName = "AutomationSettings", menuName = "Game/Automation Settings")]
    public sealed class AutomationSettings : ScriptableObject
    {
        public AutomationConfig Config = AutomationConfig.CreateDefault();

        [Range(1f, 12f)]
        public float BaseStepsPerSecond = 3.5f;

        [Range(0f, 1f)]
        public float SoundVolume = 0.25f;

        public AutomationConfig ToConfig()
        {
            var src = Config ?? AutomationConfig.CreateDefault();
            return new AutomationConfig
            {
                MaxCycles = src.MaxCycles,
                MaxInstructionsPerBot = src.MaxInstructionsPerBot,
                MaxSourceLength = src.MaxSourceLength,
            };
        }

        public void ResetToDefault()
        {
            Config = AutomationConfig.CreateDefault();
            BaseStepsPerSecond = 3.5f;
            SoundVolume = 0.25f;
        }
    }
}
