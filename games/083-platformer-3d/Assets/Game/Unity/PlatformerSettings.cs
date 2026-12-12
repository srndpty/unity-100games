using System;
using UnityEngine;

namespace Game.Unity
{
    public sealed class PlatformerSettings : ScriptableObject
    {
        [SerializeField] private float speed = 5f;
        [SerializeField] private float jumpSpeed = 6.4f;
        [SerializeField] private float gravity = 19f;
        [SerializeField] private float slope = 45f;
        [SerializeField] private float step = 0.3f;
        [SerializeField] private float orbitDistance = 5f;
        [SerializeField] private float orbitSensitivity = 0.17f;

        public float Speed => speed;
        public float JumpSpeed => jumpSpeed;
        public float Gravity => gravity;
        public float Slope => slope;
        public float Step => step;
        public float OrbitDistance => orbitDistance;
        public float OrbitSensitivity => orbitSensitivity;

        public void Validate()
        {
            RequireRange(speed, 3f, 8f, nameof(speed));
            RequireRange(jumpSpeed, 6f, 8f, nameof(jumpSpeed));
            RequireRange(gravity, 16f, 20f, nameof(gravity));
            RequireRange(slope, 35f, 50f, nameof(slope));
            RequireRange(step, 0.25f, 0.35f, nameof(step));
            RequireRange(orbitDistance, 3f, 7f, nameof(orbitDistance));
            RequireRange(orbitSensitivity, 0.03f, 1f, nameof(orbitSensitivity));
        }

        private static void RequireRange(float value, float minimum, float maximum, string field)
        {
            if (!(value >= minimum && value <= maximum))
            {
                throw new ArgumentOutOfRangeException(field);
            }
        }
    }
}
