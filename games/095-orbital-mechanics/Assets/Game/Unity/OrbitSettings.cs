using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定もここに置く。</summary>
    public sealed class OrbitSettings : ScriptableObject
    {
        [SerializeField] private OrbitConfig rules = new();
        [SerializeField, Range(0, 1)] private float volume = 0.5f;

        [SerializeField, Range(1, 30)] private int lapSeconds = 4;

        public OrbitConfig Rules => rules.Copy();

        public float Volume => volume;

        public FlowSettings Flow => new() { LapTicks = lapSeconds * 60 };

        public void Validate()
        {
            rules.Validate();
            Flow.Validate();
            if (!float.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new InvalidOperationException("音量は 0〜1 にしてください。");
            }
        }

        internal void SetRules(OrbitConfig value) => rules = value.Copy();
    }
}
