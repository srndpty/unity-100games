using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    public sealed class PhotographySettings : ScriptableObject
    {
        [Min(1)] public int courseSeconds = 60;
        [Min(0.1f)] public float speed = 1.2f;
        [Min(0.01f)] public float mouseSensitivity = 0.16f;
        public float[] fieldsOfView = { 60, 40, 25 };
        public float[] idealDistances = { 10, 12, 10, 12, 10 };
        public float nearDistance = 3;
        public float farDistance = 35;
        [Min(1)] public int activityPeriodTicks = 180;
        [Range(0, 1)] public float shutterVolume = 0.15f;

        public void Validate()
        {
            var end = speed * courseSeconds;
            if (courseSeconds < 40 || courseSeconds > 120 || !(end >= 68 && end <= 85)
                || !(mouseSensitivity >= 0.01f && mouseSensitivity <= 1f) || activityPeriodTicks < 12
                || !(shutterVolume >= 0 && shutterVolume <= 1)
                || fieldsOfView == null || fieldsOfView.Length != 3
                || !(fieldsOfView[0] <= 100 && fieldsOfView[0] > fieldsOfView[1]
                     && fieldsOfView[1] > fieldsOfView[2] && fieldsOfView[2] >= 10)
                || idealDistances == null || idealDistances.Length != PhotoAlbum.SpeciesCount)
            {
                throw new InvalidOperationException("コースまたは撮影設定が不正です。");
            }

            foreach (var ideal in idealDistances)
            {
                if (!PhotoScoring.ValidDistances(nearDistance, ideal, farDistance))
                {
                    throw new InvalidOperationException("採点距離が不正です。");
                }
            }
        }
    }
}
