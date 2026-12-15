using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定もここに置き、ビルド前に操縦役で確かめる。</summary>
    public sealed class SandSettings : ScriptableObject
    {
        [SerializeField] private SandConfig rules = new();
        [SerializeField, Range(0, 1)] private float volume = 0.2f;
        [SerializeField, Tooltip("最初に作る世界のシード")] private int firstSeed = 2026;

        public SandConfig Rules => rules.Copy();

        public int FirstSeed => firstSeed;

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

        internal void SetRules(SandConfig value) => rules = value.Copy();
    }
}
