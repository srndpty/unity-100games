using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>Inspector から調整可能なゲーム設定アセット。</summary>
    [CreateAssetMenu(menuName = "Game/Tactical Settings", fileName = "TacticalSettings")]
    public sealed class TacticalSettings : ScriptableObject
    {
        public TacticalConfig Config = TacticalConfig.CreateDefault();

        [Range(2f, 80f)]
        public float MouseSensitivity = 32f;

        [Range(0f, 1f)]
        public float MasterVolume = 0.35f;

        public void Validate()
        {
            if (Config == null)
            {
                throw new InvalidOperationException("TacticalSettings.Config が null です。");
            }

            if (!float.IsFinite(MouseSensitivity) || MouseSensitivity <= 0f || MouseSensitivity > 100f)
            {
                throw new ArgumentOutOfRangeException(nameof(MouseSensitivity), "MouseSensitivity は 0 より大きく 100 以下の有限値にしてください。");
            }

            if (!float.IsFinite(MasterVolume) || MasterVolume < 0f || MasterVolume > 1f)
            {
                throw new ArgumentOutOfRangeException(nameof(MasterVolume), "MasterVolume は 0〜1 の有限値にしてください。");
            }

            Config.Validate();
        }
    }
}
