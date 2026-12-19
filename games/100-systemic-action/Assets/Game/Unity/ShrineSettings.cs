using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定もここに置く。</summary>
    public sealed class ShrineSettings : ScriptableObject
    {
        [SerializeField] private SystemicConfig rules = new();
        [SerializeField, Range(0, 1)] private float volume = 0.15f;
        [SerializeField] private float moveForce = 55f;
        [SerializeField] private float jumpSpeed = 3.2f;

        public SystemicConfig Rules => rules.Copy();

        public float Volume => volume;

        public float MoveForce => moveForce;
        public float JumpSpeed => jumpSpeed;


        public FlowSettings Flow => new();

        public void Validate()
        {
            rules.Validate();
            Flow.Validate();
            if (!float.IsFinite(volume) || volume < 0 || volume > 1 ||
                !float.IsFinite(moveForce) || moveForce <= 0 || moveForce > 100f ||
                !float.IsFinite(jumpSpeed) || jumpSpeed <= 0 || jumpSpeed > 5f)
            {
                throw new InvalidOperationException("設定値が範囲外です。");
            }
        }
    }
}
