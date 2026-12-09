#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>回路設計パズルの設定アセット。</summary>
    [CreateAssetMenu(fileName = "CircuitSettings", menuName = "Game/Circuit Settings")]
    public sealed class CircuitSettings : ScriptableObject
    {
        public int StepLimit = MachineSpec.DefaultStepLimit;
        public int MaxInstructions = MachineSpec.DefaultMaxInstructions;
        public int MaxSourceLength = MachineSpec.DefaultMaxSourceLength;
        public int PlaybackStepsPerSecond = 8;
        [Range(0f, 1f)]
        public float SoundVolume = 0.25f;

        public void ResetToDefault()
        {
            StepLimit = MachineSpec.DefaultStepLimit;
            MaxInstructions = MachineSpec.DefaultMaxInstructions;
            MaxSourceLength = MachineSpec.DefaultMaxSourceLength;
            PlaybackStepsPerSecond = 8;
            SoundVolume = 0.25f;
        }

        public CircuitConfig ToConfig() => new()
        {
            StepLimit = StepLimit,
            MaxInstructions = MaxInstructions,
            MaxSourceLength = MaxSourceLength,
            PlaybackStepsPerSecond = PlaybackStepsPerSecond,
        };
    }
}
