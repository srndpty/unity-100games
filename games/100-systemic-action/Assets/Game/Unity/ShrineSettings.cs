using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定もここに置く。</summary>
    public sealed class ShrineSettings : ScriptableObject
    {
        [SerializeField] private ShrineConfig rules = new();
        [SerializeField, Range(0, 1)] private float volume = 0.15f;
        [SerializeField] private float moveForce = 75f;
        [SerializeField] private float handSpring = 120f;
        [SerializeField] private float climbForce = 95f;
        [SerializeField] private float contactDistance = 0.85f;

        public ShrineConfig Rules => rules.Copy();

        public float Volume => volume;

        public float MoveForce => moveForce;

        public float HandSpring => handSpring;
        public float ClimbForce => climbForce;
        public float ContactDistance => contactDistance;

        public FlowSettings Flow => new();

        public void Validate()
        {
            rules.Validate();
            Flow.Validate();
            if (!float.IsFinite(volume) || volume < 0 || volume > 1 ||
                !float.IsFinite(moveForce) || moveForce <= 0 ||
                !float.IsFinite(handSpring) || handSpring <= 0 ||
                !float.IsFinite(climbForce) || climbForce <= 0 ||
                !float.IsFinite(contactDistance) || contactDistance <= 0 ||
                contactDistance > rules.ReachDistance || rules.SectionCount != 3)
            {
                throw new InvalidOperationException("設定値が範囲外です。");
            }
        }
    }
}
