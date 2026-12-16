using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定もここに置き、ビルド前に操縦役で確かめる。</summary>
    public sealed class EchoSettings : ScriptableObject
    {
        [SerializeField] private EchoConfig rules = new();
        [SerializeField, Tooltip("マウス 1 ピクセルあたりの角度単位（65536 で 1 回転）")]
        private int mouseSensitivity = 32;
        [SerializeField, Range(0, 1)] private float volume = 0.5f;
        [SerializeField, Tooltip("最初に作る迷路のシード")] private int firstSeed = 2026;
        [SerializeField, Tooltip("視界の届く距離（m）。小さいほど暗い")] private float viewDistance = 3.5f;

        public EchoConfig Rules => rules.Copy();

        public int FirstSeed => firstSeed;

        public float Volume => volume;

        public int MouseSensitivity => mouseSensitivity;

        public float ViewDistance => viewDistance;

        public FlowSettings Flow => new();

        public void Validate()
        {
            rules.Validate();
            Flow.Validate();
            if (mouseSensitivity is < 1 or > 512)
            {
                throw new InvalidOperationException("マウス感度が範囲外です。");
            }

            if (!float.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new InvalidOperationException("音量は 0〜1 にしてください。");
            }

            if (!float.IsFinite(viewDistance) || viewDistance < 1 || viewDistance > 30)
            {
                throw new InvalidOperationException("視界の距離は 1〜30m にしてください。");
            }
        }

        internal void SetRules(EchoConfig value) => rules = value.Copy();
    }
}
