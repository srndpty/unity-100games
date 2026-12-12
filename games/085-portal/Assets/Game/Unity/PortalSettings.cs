using System;
using UnityEngine;

namespace Game.Unity
{
    public sealed class PortalSettings : ScriptableObject
    {
        [SerializeField] private float walkSpeed = 4.6f;
        [SerializeField] private float jumpSpeed = 5.2f;
        [SerializeField] private float gravity = 18;
        [SerializeField] private float mouseSensitivity = 0.13f;
        [SerializeField] private Vector2 aperture = new(0.95f, 1.15f);
        [SerializeField] private int textureWidth = 640;
        [SerializeField, Range(0, 1)] private float volume = 0.18f;

        public float WalkSpeed => walkSpeed;
        public float JumpSpeed => jumpSpeed;
        public float Gravity => gravity;
        public float MouseSensitivity => mouseSensitivity;
        public Vector2 Aperture => aperture;
        public int TextureWidth => textureWidth;
        public float Volume => volume;

        public void Validate()
        {
            // The five authored chambers and their solution are verified at these physics settings.
            if (walkSpeed != 4.6f || jumpSpeed != 5.2f || gravity != 18 ||
                !float.IsFinite(mouseSensitivity) || mouseSensitivity <= 0 ||
                aperture.x != 0.95f || aperture.y != 1.15f ||
                textureWidth < 128 || textureWidth > 1280 ||
                !float.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new InvalidOperationException("ポータルパズルの設定が範囲外です。");
            }
        }
    }
}
