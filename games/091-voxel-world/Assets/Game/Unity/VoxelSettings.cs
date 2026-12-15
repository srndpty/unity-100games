using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）と画面遷移（App）の設定もここに置き、ビルド前に操縦役で確かめる。</summary>
    public sealed class VoxelSettings : ScriptableObject
    {
        [SerializeField] private VoxelConfig rules = new();
        [SerializeField, Tooltip("マウス 1 ピクセルあたりの角度単位（65536 で 1 回転）")]
        private int mouseSensitivity = 32;
        [SerializeField] private bool invertY;
        [SerializeField] private float fieldOfView = 75;
        [SerializeField, Range(0, 1)] private float volume = 0.2f;
        [SerializeField, Tooltip("最初に作る世界のシード")] private int firstSeed = 2026;

        /// <summary>規則の値の複製。</summary>
        public VoxelConfig Rules => rules.Copy();

        public int FirstSeed => firstSeed;

        public float FieldOfView => fieldOfView;

        public float Volume => volume;

        public FlowSettings Flow => new()
        {
            MouseSensitivity = mouseSensitivity,
            InvertY = invertY,
        };

        public void Validate()
        {
            rules.Validate();
            var flowError = Flow.Validate();
            if (flowError != null)
            {
                throw new InvalidOperationException("画面遷移の設定が不正です：" + flowError);
            }

            if (!float.IsFinite(fieldOfView) || fieldOfView < 50 || fieldOfView > 100)
            {
                throw new InvalidOperationException("視野角は 50〜100 度にしてください。");
            }

            if (!float.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new InvalidOperationException("音量は 0〜1 にしてください。");
            }
        }

        internal void SetRules(VoxelConfig value) => rules = value.Copy();
    }
}
