using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定もここに置く。</summary>
    public sealed class ContraptionSettings : ScriptableObject
    {
        [SerializeField] private ContraptionConfig rules = new();
        [SerializeField, Range(0, 1)] private float volume = 0.5f;

        public ContraptionConfig Rules => rules.Copy();

        public float Volume => volume;

        public FlowSettings Flow => new();

        public void Validate()
        {
            rules.Validate();
            Flow.Validate();
            if (!float.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new InvalidOperationException("音量は 0〜1 にしてください。");
            }
        }

        internal void SetRules(ContraptionConfig value) => rules = value.Copy();
    }
}
