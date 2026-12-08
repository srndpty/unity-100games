#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値（規則と時刻表・時計の速さ・音量）。規則は Core の <see cref="RailConfig"/>、時計は <see cref="ClockConfig"/> をそのまま持つ。</summary>
    [CreateAssetMenu(menuName = "Tansen/Settings", fileName = "TansenSettings")]
    public sealed class TansenSettings : ScriptableObject
    {
        [Header("規則と時刻表（Core の RailConfig）")]
        public RailConfig Rail = new();

        [Header("時計（App の Flow）")]
        public ClockConfig Clock = new();

        [Header("音")]
        [Tooltip("効果音の音量（0〜1、控えめが既定）")]
        public float Volume = 0.05f;

        public RailConfig ToRailConfig() => Rail.Copy();

        public ClockConfig ToClockConfig() => Clock.Copy();

        /// <summary>試合と同じ規則で検証し、範囲の外なら理由付きで例外にする。</summary>
        public void Validate()
        {
            var errors = new List<string>();
            if (Rail == null) { errors.Add("Rail がありません"); }
            else
            {
                try
                {
                    Rail.Validate(StandardLayout.Create());
                }
                catch (ArgumentException e)
                {
                    errors.Add(e.Message);
                }
            }

            if (Clock == null) { errors.Add("Clock がありません"); }
            else
            {
                try
                {
                    Clock.Validate();
                }
                catch (ArgumentException e)
                {
                    errors.Add(e.Message);
                }
            }

            if (!float.IsFinite(Volume) || Volume < 0f || Volume > 1f) { errors.Add($"Volume は 0〜1（{Volume}）"); }
            if (errors.Count > 0) { throw new InvalidOperationException(string.Join("\n", errors)); }
        }
    }
}
