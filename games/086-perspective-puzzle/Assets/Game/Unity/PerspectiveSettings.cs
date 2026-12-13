using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則の値（Core の設定）もここに置き、ビルド前に操縦役の完走で確かめる。</summary>
    public sealed class PerspectiveSettings : ScriptableObject
    {
        [SerializeField] private PerspectiveConfig rules = new();
        [SerializeField, Tooltip("マウス 1 ピクセルあたりの度")] private float mouseSensitivity = 0.09f;
        [SerializeField] private float fieldOfView = 70;
        [SerializeField, Range(0, 1)] private float volume = 0.15f;

        /// <summary>規則の値の複製。</summary>
        public PerspectiveConfig Rules => rules.Clone();

        public float MouseSensitivity => mouseSensitivity;

        public float FieldOfView => fieldOfView;

        public float Volume => volume;

        public void Validate()
        {
            var errors = rules.Validate();
            if (errors.Count > 0)
            {
                throw new InvalidOperationException("規則の設定が不正です：" + string.Join(" / ", errors));
            }

            if (!float.IsFinite(mouseSensitivity) || mouseSensitivity < 0.01f || mouseSensitivity > 1)
            {
                throw new InvalidOperationException("マウス感度は 0.01〜1 にしてください。");
            }

            if (!float.IsFinite(fieldOfView) || fieldOfView < 50 || fieldOfView > 90)
            {
                throw new InvalidOperationException("視野角は 50〜90 度にしてください。");
            }

            if (!float.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new InvalidOperationException("音量は 0〜1 にしてください。");
            }
        }

        internal void SetRules(PerspectiveConfig value) => rules = value.Clone();
    }
}
