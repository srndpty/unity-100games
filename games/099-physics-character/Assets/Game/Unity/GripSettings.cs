using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定もここに置く。</summary>
    public sealed class GripSettings : ScriptableObject
    {
        [SerializeField] private GripConfig rules = new();
        [SerializeField, Range(0, 1)] private float volume = 0.5f;
        [SerializeField] private float moveForce = 40f;
        [SerializeField] private float handSpring = 120f;

        public GripConfig Rules => rules.Copy();

        public float Volume => volume;

        public float MoveForce => moveForce;

        public float HandSpring => handSpring;

        public FlowSettings Flow => new();

        public void Validate()
        {
            rules.Validate();
            Flow.Validate();
            if (!float.IsFinite(volume) || volume < 0 || volume > 1 ||
                !float.IsFinite(moveForce) || moveForce <= 0 ||
                !float.IsFinite(handSpring) || handSpring <= 0)
            {
                throw new InvalidOperationException("設定値が範囲外です。");
            }
        }
    }
}
