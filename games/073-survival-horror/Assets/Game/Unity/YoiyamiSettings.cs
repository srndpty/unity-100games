using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。ルールの数値（<see cref="Rules"/>）と、描画・音の値。洋館の地図は Core の <see cref="Mansion.Manor"/> にある。</summary>
    [CreateAssetMenu(menuName = "Yoiyami/Settings", fileName = "YoiyamiSettings")]
    public sealed class YoiyamiSettings : ScriptableObject
    {
        [Tooltip("ルールの数値（速さ・視程・弾・体力・敵・制限時間）")]
        public HorrorConfig Rules = new();

        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.5f;

        [Tooltip("懐中電灯の扇を描く光線の数")]
        public int LightRays = 64;

        [Tooltip("周りの円を描く光線の数")]
        public int AmbientRays = 48;

        [Tooltip("聞こえた音の印を出しておく Tick（60Hz）")]
        public int HeardShowTicks = 45;

        [Tooltip("射線を出しておく Tick")]
        public int ShotShowTicks = 6;

        [Tooltip("短い知らせ（拒否・拾った）を出しておく Tick")]
        public int ToastTicks = 120;

        [Tooltip("カメラの高さ（マス）")]
        public float CameraHeight = 15f;

        [Tooltip("カメラをプレイヤーの手前へ引く距離（マス）")]
        public float CameraBack = 5.5f;

        [Tooltip("カメラの画角（度）")]
        public float FieldOfView = 50f;

        public void Validate()
        {
            if (Rules == null) { throw new InvalidOperationException("Rules がありません。"); }
            Rules.Validate();
            Require(Volume, 0f, 1f, nameof(Volume));
            Require(LightRays, 2, 512, nameof(LightRays));
            Require(AmbientRays, 3, 512, nameof(AmbientRays));
            Require(HeardShowTicks, 1, 600, nameof(HeardShowTicks));
            Require(ShotShowTicks, 1, 120, nameof(ShotShowTicks));
            Require(ToastTicks, 1, 1200, nameof(ToastTicks));
            Require(CameraHeight, 2f, 40f, nameof(CameraHeight));
            Require(CameraBack, 0f, 40f, nameof(CameraBack));
            Require(FieldOfView, 10f, 100f, nameof(FieldOfView));
        }

        private static void Require(int value, int min, int max, string name)
        {
            if (value < min || value > max) { throw new InvalidOperationException($"{name} は {min}〜{max} にしてください: {value}"); }
        }

        private static void Require(float value, float min, float max, string name)
        {
            if (!float.IsFinite(value) || value < min || value > max) { throw new InvalidOperationException($"{name} は {min}〜{max} にしてください: {value}"); }
        }
    }
}
